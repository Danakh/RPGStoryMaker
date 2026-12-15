using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// The game's options (<see cref="GameOptions"/>) and the solo play tools they turn on: the oracle (<see cref="Oracle"/>) answers
/// the player's closed questions, random events surprise the GM. All off by default.
/// </summary>
public sealed partial class GameEngine
{
    /// <summary>The chaos factor follows the scenes only while a tool that reads it is on.</summary>
    private bool UsesChaos => Session.Options.Oracle || Session.Options.RandomEvents;

    /// <summary>
    /// Answers an oracle question of the player's input with the game's dice: the answer (and, with random events, an event on a
    /// double within the chaos factor) is shown, logged, recorded as a fact of the world and given to the GM as the truth to narrate.
    /// </summary>
    private async Task AnswerOracleAsync(OracleQuestion question, TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (Session.Options.GmLikelihood && !question.Stated)
            question = await JudgeLikelihoodAsync(question, outputs, cancellationToken);
        int roll = _random.NextInt(1, 100);
        var answer = Oracle.Answer(question.Likelihood, roll);
        var drawn = Session.Options.RandomEvents && Oracle.TriggersEvent(roll, Session.Story.Chaos) ? Oracle.DrawEvent(_random) : null;
        Session.Random = _random.GetState();

        var note = Oracle.Note(question.Likelihood, roll, answer);
        outputs.Add(new GameOutput(GameOutputKind.Roll, note));
        var eventNote = drawn is null ? null : Oracle.EventNote(drawn);
        if (eventNote is not null)
            outputs.Add(new GameOutput(GameOutputKind.Note, eventNote));
        Log(new OracleAnswered(question.Question, question.Likelihood, roll, answer, note) { RandomEvent = eventNote });

        var fact = Oracle.Fact(Language, question.Question, answer);
        if (!Session.World.Facts.Any(f => WorldState.SameName(f.Text, fact)))
            Session.World.Facts.Add(new Fact(fact, [], Session.Story.CurrentChapter.Number));
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, Oracle.Instruction(Language, question, answer, drawn)));
    }

    /// <summary>
    /// A new scene starts (<see cref="GameOptions.RandomEvents"/> on): a d10 within half the chaos factor draws a random event,
    /// shown to the player and given to the GM in the new scene's transcript.
    /// </summary>
    private void DrawSceneEvent(TurnOutputs outputs)
    {
        if (!Session.Options.RandomEvents)
            return;
        bool triggers = Oracle.TriggersSceneEvent(_random.NextInt(1, 10), Session.Story.Chaos);
        var drawn = triggers ? Oracle.DrawEvent(_random) : null;
        Session.Random = _random.GetState();
        if (drawn is null)
            return;
        var note = Oracle.EventNote(drawn);
        outputs.Add(new GameOutput(GameOutputKind.Note, note));
        Log(new RandomEventDrawn(note));
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, Oracle.SceneEventInstruction(Language, drawn)));
    }

    /// <summary>
    /// Moves the chaos factor at the end of a scene (<see cref="Oracle.AdjustChaos"/>) from the rolls resolved since the
    /// previous scene ended, while the oracle or random events are on. No die is rolled.
    /// </summary>
    private void AdjustChaos()
    {
        if (!UsesChaos)
            return;
        int successes = 0, failures = 0;
        for (int index = Session.Log.Count - 1; index >= 0 && Session.Log[index] is not (SceneEnded or ChapterEnded); index--)
            if (Session.Log[index] is RollResolved { Success: { } success })
            {
                if (success) successes++; else failures++;
            }
        Session.Story.Chaos = Oracle.AdjustChaos(Session.Story.Chaos, successes, failures);
    }
}

public sealed partial class GameEngine
{
    /// <summary>The schema of the GM's likelihood: one field, among the likelihoods' labels in the game's language.</summary>
    private LlmJsonSchema LikelihoodSchema => new("oracle_likelihood", System.Text.Json.JsonSerializer.SerializeToElement(new System.Text.Json.Nodes.JsonObject
    {
        ["type"] = "object",
        ["properties"] = new System.Text.Json.Nodes.JsonObject
        {
            ["likelihood"] = new System.Text.Json.Nodes.JsonObject
            {
                ["type"] = "string",
                ["enum"] = new System.Text.Json.Nodes.JsonArray([.. Enum.GetValues<OracleLikelihood>().Select(k => (System.Text.Json.Nodes.JsonNode?)Oracle.Label(k)[Language])]),
            },
        },
        ["required"] = new System.Text.Json.Nodes.JsonArray("likelihood"),
        ["additionalProperties"] = false,
    }));

    /// <summary>
    /// The likelihood of a question asked without one, judged by the GM model (<see cref="GameOptions.GmLikelihood"/>): a short
    /// call with the whole game in view, answering one field. An answer it cannot read, or a failed call, leaves it uncertain.
    /// </summary>
    private async Task<OracleQuestion> JudgeLikelihoodAsync(OracleQuestion question, TurnOutputs outputs, CancellationToken cancellationToken)
    {
        var messages = BuildMessages(Language.Pick(
            $"{GmPrompts.EngineTag(Language)} Le joueur pose une question fermée à l'oracle : « {question.Question} ». Ne raconte rien : estime seulement, d'après le monde, l'histoire et le bon sens, la probabilité que la réponse soit oui. Réponds le seul champ « likelihood ».",
            $"{GmPrompts.EngineTag(Language)} The player asks the oracle a closed question: \"{question.Question}\". Narrate nothing: only judge, from the world, the story and common sense, how likely the answer is yes. Answer the single field \"likelihood\"."),
            await BudgetAsync(cancellationToken));
        var likelihood = OracleLikelihood.Uncertain;
        try
        {
            var content = (await _models.For(ModelRole.GameMaster).CompleteAsync(new LlmRequest(messages)
            {
                JsonSchema = LikelihoodSchema,
                Temperature = 0,
                MaxTokens = 50,
            }, cancellationToken)).Content;
            int start = content.IndexOf('{'), end = content.LastIndexOf('}');
            using var answer = System.Text.Json.JsonDocument.Parse(start >= 0 && end > start ? content[start..(end + 1)] : content);
            var label = answer.RootElement.GetProperty("likelihood").GetString() ?? "";
            likelihood = Enum.GetValues<OracleLikelihood>().FirstOrDefault(k => WorldState.SameName(Oracle.Label(k)[Language], label)
                || WorldState.SameName(Oracle.Label(k).English, label), OracleLikelihood.Uncertain);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException or LlmException)
        {
            outputs.Add(new GameOutput(GameOutputKind.Warning, new LocalizedText(
                "Le MJ n'a pas estimé la probabilité : question incertaine.", "The GM did not judge the likelihood: an uncertain question.")));
        }
        outputs.Add(new GameOutput(GameOutputKind.Note, LocalizedText.Create(l => l.Pick(
            $"Le MJ estime la réponse {Oracle.Label(likelihood)[l]}.", $"The GM judges the answer {Oracle.Label(likelihood)[l]}."))));
        return question with { Likelihood = likelihood, Stated = true };
    }
}
