using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>
/// A game master without a model, for tests, demos and the evaluation bench's own tests: it walks any written adventure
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
        // A narration only: a decisive moment of a fight, or the epilogue once the adventure is over (written for the final scene).
        if (schema.Name == GmResponse.NarrationSchema.Name)
            return new JsonObject { ["narration"] = (session.Adventure is { Completed: true } progressDone && engine.Adventure?.FindScene(progressDone.SceneId)?.Script?.Epilogue is { } epilogue
                ? epilogue[l] : l.Pick("L'instant est décisif.", "A decisive moment.")) }.ToJsonString(WriteOptions);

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

        if (engine.Adventure is not { } adventure || session.Adventure is not { Completed: false } progress)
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
            // Narrations written for this game master in the scene, when the adventure has them (the demo's).
            var script = scene.Script;
            int step = transcript.Count(e => e.Role == TranscriptRole.Player) - 1;
            LocalizedText? scripted = answersPlayer && script is not null && step >= 0 && step < script.Steps.Count ? script.Steps[step] : null;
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
                narration = scripted?[l] ?? narration;
            }
            else if (answersPlayer && fights.Count > 0)
            {
                fight = fights[0];
                fights.RemoveAt(0);
                narration = l.Pick($"Le combat éclate : {fight}.", $"The fight breaks out: {fight}.");
                narration = scripted?[l] ?? narration;
            }
            else if (answersPlayer)
            {
                // Everything planned here is done: the rewards the engine can give at once, then the way out.
                foreach (var (reward, _) in AdventureActions.AvailableRewards(adventure, progress).Where(r => r.Reward.Item is null))
                    rewards.Add(reward.Label[l]);
                var exit = NextExit(adventure, progress, scene);
                title = exit?.Title[l] ?? AdventureActions.EndLabel[l];
                narration = exit is null
                    ? l.Pick($"« {scene.Title[l]} » : l'aventure touche à sa fin.", $"\"{scene.Title[l]}\": the adventure comes to its end.")
                    : l.Pick($"Vous quittez « {scene.Title[l]} ».", $"You leave \"{scene.Title[l]}\".");
                narration = scripted?[l] ?? narration;
            }
            else
            {
                narration = l.Pick($"« {scene.Title[l]} » : {scene.Goal[l]}", $"\"{scene.Title[l]}\": {scene.Goal[l]}");
                narration = (lastPlayer < 0 ? script?.Opening : Outcome(session, adventure, progress, scene))?[l] ?? narration;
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

    /// <summary>
    /// The scripted narration of what the last player input led to (<see cref="SceneScript"/>): the outcome of the planned check just
    /// rolled (the last one used, in the scene's order: this game master takes them in that order), or the planned fight just over.
    /// </summary>
    private static LocalizedText? Outcome(GameSession session, Adventure adventure, AdventureProgress progress, AdventureScene scene)
    {
        if (scene.Script is not { } script)
            return null;
        for (int i = session.Log.Count - 1; i >= 0 && session.Log[i] is not PlayerActed; i--)
        {
            switch (session.Log[i])
            {
                case RollResolved { Success: { } success }:
                    int check = LastUsed(scene.Checks.Count, index => AdventureProgress.CheckKey(scene.Id, index), progress);
                    return check >= 0 && check < script.Checks.Count ? (success ? script.Checks[check].Success : script.Checks[check].Failure) : null;
                case EncounterEnded:
                    int fight = LastUsed(scene.Encounters.Count, index => AdventureProgress.FightKey(scene.Id, index), progress);
                    return fight >= 0 && fight < script.Fights.Count ? script.Fights[fight] : null;
            }
        }
        return null;
    }

    private static int LastUsed(int count, Func<int, string> key, AdventureProgress progress) =>
        Enumerable.Range(0, count).LastOrDefault(index => progress.Used.Contains(key(index)), -1);

    /// <summary>The first exit of the scene leading to a scene not visited yet, else its first exit; null in the final scene.</summary>
    private static AdventureScene? NextExit(Adventure adventure, AdventureProgress progress, AdventureScene scene)
    {
        var exits = scene.Exits.Select(e => adventure.FindScene(e.Scene)!).ToList();
        return exits.FirstOrDefault(s => !progress.Visited.Contains(s.Id)) ?? exits.FirstOrDefault();
    }
}
