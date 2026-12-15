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
    /// <summary>
    /// Turns an option of the game on or off (no GM call). Logged and shown when it changes; the same value again changes nothing.
    /// Returns what the player sees (empty when nothing changed).
    /// </summary>
    /// <exception cref="LocalizedException">Unknown option.</exception>
    public LocalizedText SetOption(string id, bool enabled)
    {
        var option = GameOptions.Find(id);
        if (option.Get(Session.Options) == enabled)
            return LocalizedText.Empty;
        option.Set(Session.Options, enabled);
        var note = LocalizedText.Create(l => l.Pick(
            $"Option « {option.Name[l]} » {(enabled ? "activée" : "désactivée")}.",
            $"Option \"{option.Name[l]}\" {(enabled ? "on" : "off")}."));
        Log(new OptionChanged(option.Id, enabled, note));
        return note;
    }

    /// <summary>The chaos factor follows the scenes only while a tool that reads it is on.</summary>
    private bool UsesChaos => Session.Options.Oracle || Session.Options.RandomEvents;

    /// <summary>
    /// Answers an oracle question of the player's input with the game's dice: the answer (and, with random events, an event on a
    /// double within the chaos factor) is shown, logged, recorded as a fact of the world and given to the GM as the truth to narrate.
    /// </summary>
    private void AnswerOracle(OracleQuestion question, TurnOutputs outputs)
    {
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
