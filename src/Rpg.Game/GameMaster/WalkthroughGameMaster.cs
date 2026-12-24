using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>
/// A game master without a model, for tests, smoke runs and the evaluation bench's own tests: it walks any written adventure
/// through from the game's state. Each player input makes one step of the current scene — the next planned check, then the
/// next planned fight, then the planned rewards and the way out (the first exit not visited yet; the end in the final scene) —
/// whatever the input says; every other call (roll results, the end of a fight, a new scene) gets a short narration, with
/// the scene's place when it has one. Suggestions name the next step, so the automatic player follows it. Deterministic:
/// the same state gives the same answer (an answer sent back by a net comes back unchanged).
/// </summary>
/// <remarks>
/// It reads the engine it plays for (<see cref="Engine"/>, set once the engine exists, again after each reload); it never
/// changes the game. Not a judge of anything: its narrations are placeholders.
/// </remarks>
public sealed class WalkthroughGameMaster : ILlmProvider
{
    /// <summary>The engine this game master answers; set before the first call.</summary>
    public GameEngine? Engine { get; set; }

    /// <summary>Whether the planned fights are started (default); false: only checks, rewards and scene changes.</summary>
    public bool Fights { get; init; } = true;

    /// <summary>Name shown for this "model".</summary>
    public const string Name = "walkthrough";

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
        Task.FromResult(new LlmResponse(Answer(request), "stop", null));

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await Task.CompletedTask;
        yield return Answer(request);
    }

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<string>>([Name]);

    private static readonly JsonSerializerOptions WriteOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private string Answer(LlmRequest request)
    {
        var engine = Engine ?? throw new InvalidOperationException("The walkthrough game master has no engine to read.");
        var session = engine.Session;
        var l = session.Language;
        // Summaries and condensations: plain text.
        if (request.JsonSchema is not { } schema)
            return l.Pick($"Résumé (tour {session.Turn}) : l'histoire suit son cours.", $"Summary (turn {session.Turn}): the story goes on.");
        // A narration only: a decisive moment of a fight, or the epilogue once the adventure is over.
        if (schema.Name == GmResponse.NarrationSchema.Name)
            return new JsonObject { ["narration"] = l.Pick("L'instant est décisif.", "A decisive moment.") }.ToJsonString(WriteOptions);

        if (schema.Name == GmResponse.SuggestionsSchema.Name)
            return new JsonObject { ["suggestions"] = new JsonArray() }.ToJsonString(WriteOptions);

        var answer = new JsonObject();
        var actions = new JsonArray();
        var suggestions = new JsonArray();
        var rewards = new JsonArray();
        string narration;
        if (schema.Name != "gm_response")
        {
            // The forgotten rewards check: nothing to add.
            return new JsonObject { ["narration"] = "", ["actions"] = actions }.ToJsonString(WriteOptions);
        }

        if (engine.Events.Playing is { Step: var step } && session.Story.CurrentScene.Transcript is var played
            && played.FindLastIndex(e => e.Role == TranscriptRole.Player) is >= 0 and var asked && played.FindLastIndex(e => e.Role == TranscriptRole.GameMaster) < asked)
        {
            // A written event is under way: the player's input brings the outcome it is written for, and nothing else.
            var outcome = step.Outcomes[0].Label[l];
            if (engine.InTown)
                answer["scene"] = engine.TownSceneChoices[0];
            else if (engine.Adventure is { } followed && session.Adventure is { Completed: false } stands)
                answer["scene"] = followed.FindScene(stands.SceneId)!.Title[l];
            actions.Add(new JsonObject { ["type"] = EngineActions.EventOutcome, ["outcome"] = outcome });
            narration = l.Pick($"L'événement se dénoue : {outcome}.", $"The event comes out: {outcome}.");
        }
        else if (engine.InTown)
        {
            // In the town of an open world: the player's first input takes the first choice (the dungeon of their level, else a quest).
            var transcript = session.Story.CurrentScene.Transcript;
            int lastPlayer = transcript.FindLastIndex(e => e.Role == TranscriptRole.Player);
            bool answersPlayer = lastPlayer >= 0 && transcript.FindLastIndex(e => e.Role == TranscriptRole.GameMaster) < lastPlayer;
            var choices = engine.TownSceneChoices;
            answer["scene"] = answersPlayer && choices.Count > 1 ? choices[1] : choices[0];
            narration = answersPlayer && choices.Count > 1
                ? l.Pick($"Vous partez : {choices[1]}.", $"You set off: {choices[1]}.")
                : l.Pick("La ville vit sa vie.", "The town goes about its day.");
            if (choices.Count > 1)
                suggestions.Add(l.Pick($"Je pars : {choices[1]}.", $"I set off: {choices[1]}."));
        }
        else if (engine.QuestOffers is [var quest, ..])
        {
            // Free play: the player's first input takes the first quest offered.
            var transcript = session.Story.CurrentScene.Transcript;
            int lastPlayer = transcript.FindLastIndex(e => e.Role == TranscriptRole.Player);
            bool answersPlayer = lastPlayer >= 0 && transcript.FindLastIndex(e => e.Role == TranscriptRole.GameMaster) < lastPlayer;
            answer["scene"] = answersPlayer ? quest.Title[l] : QuestPrompts.FreeLabel[l];
            narration = answersPlayer ? l.Pick($"Vous acceptez : {quest.Title[l]}.", $"You accept: {quest.Title[l]}.") : l.Pick("La vie suit son cours.", "Life goes on.");
        }
        else if (engine.Adventure is not { } adventure || session.Adventure is not { Completed: false } progress)
        {
            narration = l.Pick("La vie reprend son cours.", "Life goes on.");
        }
        else
        {
            var scene = adventure.FindScene(progress.SceneId)!;
            var none = AdventureActions.NoCheck[l];
            string title = scene.Title[l], check = none, fight = none;
            var checks = AdventureActions.CheckChoices(adventure, progress, l)?.Skip(1).ToList() ?? [];
            var fights = Fights ? AdventureActions.FightChoices(adventure, progress, engine.Rules, l, session.World)?.Skip(1).ToList() ?? [] : [];
            var transcript = session.Story.CurrentScene.Transcript;
            int lastPlayer = transcript.FindLastIndex(e => e.Role == TranscriptRole.Player);
            bool answersPlayer = lastPlayer >= 0 && transcript.FindLastIndex(e => e.Role == TranscriptRole.GameMaster) < lastPlayer;
            if (answersPlayer && DecisionFor(engine, transcript[lastPlayer].Content) is var (field, value))
            {
                // What the player asks is a decision of the rule system (a rest): this input does that and nothing else.
                answer[field] = value;
                narration = l.Pick($"Vous prenez le temps qu'il faut : {value}.", $"You take the time it needs: {value}.");
            }
            else if (answersPlayer && checks.Count > 0)
            {
                check = checks[0];
                checks.RemoveAt(0);
                narration = l.Pick($"Vous tentez : {check}.", $"You attempt: {check}.");
            }
            else if (answersPlayer && fights.Count > 0)
            {
                fight = fights[0];
                fights.RemoveAt(0);
                narration = l.Pick($"Le combat éclate : {fight}.", $"The fight breaks out: {fight}.");
            }
            else if (answersPlayer)
            {
                // Everything planned here is done: the rewards the engine can give at once, then the way out.
                foreach (var (reward, _) in AdventureActions.AvailableRewards(adventure, progress).Where(r => r.Reward.Item is null)
                    .DistinctBy(r => r.Reward.Choice ?? r.Key))
                    rewards.Add(reward.Label[l]);
                var exit = NextExit(adventure, progress, scene);
                title = exit?.Title[l] ?? AdventureActions.EndLabel[l];
                narration = exit is null
                    ? l.Pick($"« {scene.Title[l]} » : l'aventure touche à sa fin.", $"\"{scene.Title[l]}\": the adventure comes to its end.")
                    : l.Pick($"Vous quittez « {scene.Title[l]} ».", $"You leave \"{scene.Title[l]}\".");
            }
            else
            {
                narration = l.Pick($"« {scene.Title[l]} » : {scene.Goal[l]}", $"\"{scene.Title[l]}\": {scene.Goal[l]}");
                // Presenting a scene with a place of its own: the character is there.
                if (lastPlayer < 0 && scene.Location is { } place && !World.WorldState.SameName(session.World.CurrentLocation?.Name ?? "", place.Name[l]))
                    actions.Add(new JsonObject { ["type"] = WorldActions.ChangeLocation, ["location"] = place.Name[l], ["description"] = place.Description[l] });
            }
            // What the player could do next: the step this game master will take on their next input.
            if (check == none && fight == none && title == scene.Title[l])
                suggestions.Add(checks.Count > 0 ? l.Pick($"Je tente : {checks[0]}.", $"I attempt: {checks[0]}.")
                    : fights.Count > 0 ? l.Pick($"J'affronte : {fights[0]}.", $"I face: {fights[0]}.")
                    : NextExit(adventure, progress, scene) is { } way ? l.Pick($"Je me mets en route : {way.Title[l]}.", $"I set out: {way.Title[l]}.")
                    : l.Pick("Je conclus cette affaire.", "I bring this matter to a close."));
            answer["scene"] = title;
            answer["check"] = check;
            answer["fight"] = fight;
        }
        answer["narration"] = narration;
        answer["actions"] = actions;
        answer["rewards"] = rewards;
        answer["remaining"] = new JsonArray();
        answer["suggestions"] = suggestions;
        return answer.ToJsonString(WriteOptions);
    }

    /// <summary>
    /// The decision field of the rule system (<see cref="Rules.IGameRules.Decisions"/>) the player's input asks for, if any:
    /// the rule system hears an intent the answer would forget (<see cref="Rules.IPartyRules.MissedIntent"/>) and a
    /// decision's action answers it. Among several (a short or a long rest), the value sharing the most words with the input.
    /// </summary>
    private static (string Field, string Value)? DecisionFor(GameEngine engine, string input)
    {
        if (engine.PartyRules.MissedIntent(input, [], []) is null)
            return null;
        var words = World.WorldState.NameWords(input).ToHashSet(StringComparer.Ordinal);
        var best = engine.Rules.Decisions(engine.Session.Language)
            .SelectMany(d => d.Choices.Where(c => c.Action is not null).Select(c => (d.Name, c.Value, Action: c.Action!)))
            .Where(c => engine.PartyRules.MissedIntent(input, [c.Action], []) is null)
            .Select((c, index) => (c.Name, c.Value, index, Common: World.WorldState.NameWords(c.Value).Count(words.Contains)))
            .OrderByDescending(c => c.Common).ThenBy(c => c.index)
            .FirstOrDefault();
        return best.Name is null ? null : (best.Name, best.Value);
    }

    /// <summary>The first exit of the scene leading to a scene not visited yet, else its first exit; null in the final scene.</summary>
    private static AdventureScene? NextExit(Adventure adventure, AdventureProgress progress, AdventureScene scene)
    {
        var exits = scene.Exits.Select(e => adventure.FindScene(e.Scene)!).ToList();
        return exits.FirstOrDefault(s => !progress.Visited.Contains(s.Id)) ?? exits.FirstOrDefault();
    }
}
