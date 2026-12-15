using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

// Following the written adventure: scene changes, planned rewards, conclusion, the next adventure of the campaign.
public sealed partial class GameEngine
{
    /// <summary>Player inputs since the current adventure scene started (or the adventure, for its first scene).</summary>
    private int AdventureSceneInputs()
    {
        int from = Session.Log.FindLastIndex(e => e is AdventureSceneStarted or AdventureStarted) + 1;
        return Session.Log.Skip(from).Count(e => e is PlayerActed);
    }

    /// <summary>
    /// Ends the current story scene (and the chapter if the GM ended it too), moves the adventure to <paramref name="next"/>
    /// and has the GM present it with its notes.
    /// </summary>
    /// <param name="applied">What the leaving answer applied (money, items, XP…): the new scene's transcript does not show it,
    /// so the GM is told, lest it grant the same rewards again.</param>
    private async Task NextAdventureSceneAsync(TurnOutputs outputs, AdventureScene next, GmAction? end, int followUp, CancellationToken cancellationToken,
        IReadOnlyList<string>? applied = null)
    {
        var progress = Session.Adventure!;
        var current = Adventure!.FindScene(progress.SceneId)!;
        // Planned rewards are asked by the MissedRewards net instead.
        if (_options.CheckSceneRewards && current.Rewards is not null && current.PlannedRewards.Count == 0 && !current.IsFinal)
            await ApplyMissingRewardsAsync(outputs, current, cancellationToken);
        // A detour into a scene written for the game keeps the scene left open: its rewards wait for the way back.
        if (!next.Id.StartsWith(AdventureActions.GeneratedScenePrefix, StringComparison.Ordinal))
            ForgoRewards();
        await EndSceneAsync(outputs, end?.GetText("title") ?? current.Title[Language], end?.Type == WorldActions.EndChapter, cancellationToken, WorldActions.DurationOf(end));

        progress.SceneId = next.Id;
        progress.FightDistance = null;
        progress.FightSurprise = null;
        if (!progress.Visited.Contains(next.Id))
            progress.Visited.Add(next.Id);
        Log(new AdventureSceneStarted(next.Id, next.Title));
        FurnishScene(atCurrentPlace: false);
        outputs.Add(new GameOutput(GameOutputKind.Note, LocalizedText.Create(l => l.Pick($"Aventure : « {next.Title[l]} »", $"Adventure: \"{next.Title[l]}\""))));

        var start = AdventureActions.SceneStart(next, Language, applied ?? []);
        if (Session.Remaining.Count > 0)
            start += GmPrompts.StillWanted(Language, Session.Remaining);
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, start));
        if (followUp >= _options.MaxFollowUps)
            return;
        // Medium quality: the scene's text may say it starts later (« le matin », after a siege at night): the answer says when.
        _opening = Medium ? Opening.Scene : Opening.None;
        try
        {
            await GmStepAsync(outputs, followUp + 1, cancellationToken);
        }
        finally
        {
            _opening = Opening.None;
        }
    }

    /// <summary>
    /// Before leaving an adventure scene with planned rewards: a short call where the GM applies the rewards earned there and
    /// still missing (rule-system actions only, applied when valid; its narration is not shown).
    /// </summary>
    private async Task ApplyMissingRewardsAsync(TurnOutputs outputs, AdventureScene scene, CancellationToken cancellationToken)
    {
        var rewards = _actions.Where(a => !WorldActions.Types.Contains(a.Type) && !_plannedTypes.Contains(a.Type) && !a.Declared && !PlannedOnly(a.Type)).ToList();
        if (rewards.Count == 0)
            return;
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, AdventureActions.RewardsCheck(scene, Language, GainedInScene())));
        var messages = BuildMessages("", await BudgetAsync(cancellationToken));
        for (int attempt = 1; attempt <= _options.MaxCorrections + 1; attempt++)
        {
            var request = new LlmRequest(messages)
            {
                JsonSchema = GmResponse.ActionsSchema(rewards),
                Temperature = _options.GmTemperature,
                MaxTokens = _options.GmMaxTokens,
                StableSystemPrefix = GmPrompts.StablePrefixLength(messages[0].Content, Language),
            };
            var content = await CompleteGmAsync(request, cancellationToken);
            Observer?.NarrationDiscarded();
            List<string> errors;
            if (GmResponse.TryParse(content, out var parsed, out var parseError))
            {
                // Small models grant again what the list says was given: an action identical to one of the scene's is dropped.
                var given = Scene.Transcript.Where(e => e.Role == TranscriptRole.GameMaster)
                    .SelectMany(e => GmResponse.TryParse(e.Content, out var answer, out _) ? answer.Actions : [])
                    .Select(SameAction).ToHashSet(StringComparer.Ordinal);
                var actions = parsed.Actions.Where(a => rewards.Any(r => r.Type == a.Type) && !given.Contains(SameAction(a)) && RepeatedReward(a) is null).ToList();
                errors = ValidateAll(actions);
                if (errors.Count == 0)
                {
                    var notes = new List<string>();
                    foreach (var action in actions)
                        if (Character.Apply(action) is GmActionApplied applied && applied.Note != LocalizedText.Empty)
                        {
                            outputs.Add(new GameOutput(GameOutputKind.Note, applied.Note));
                            notes.Add((applied.GmReport ?? applied.Note)[Language]);
                            Log(new ActionApplied(action.Type, applied.Note) { Action = action });
                        }
                    Sync();
                    Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.GameMaster, (parsed with { Narration = "", Actions = actions }).ToJson()));
                    if (notes.Count > 0)
                        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, GmPrompts.Results(Language, notes)));
                    return;
                }
            }
            else
                errors = [Language.Pick("format invalide (", "invalid format (") + parseError + ")"];
            Log(new GmAnswerRejected(attempt, errors, content));
            messages = [.. messages, LlmMessage.Assistant(content), LlmMessage.User(GmPrompts.Correction(Language, errors))];
        }
    }

    /// <summary>The current scene's planned rewards still to give are forgone (the character leaves the scene without them).</summary>
    private void ForgoRewards()
    {
        if (Adventure is null || Session.Adventure is not { } progress)
            return;
        var left = AdventureActions.AvailableRewards(Adventure, progress).ToList();
        if (left.Count == 0)
            return;
        progress.Used.AddRange(left.Select(r => r.Key));
        Log(new RewardsForgone(progress.SceneId, [.. left.Select(r => r.Reward.Label)]));
    }

    /// <summary>
    /// The GM concluded the adventure ("scene" field): the adventure is complete, the GM applies the earned rewards and
    /// narrates an epilogue, then the chapter ends.
    /// </summary>
    /// <param name="rewardsGiven">The concluding answer already applied rule-system actions (rewards): only an epilogue is asked,
    /// without actions, so that they are not granted twice.</param>
    private async Task ConcludeAdventureAsync(TurnOutputs outputs, int followUp, bool rewardsGiven, CancellationToken cancellationToken)
    {
        var final = Adventure!.FindScene(Session.Adventure!.SceneId)!;
        CompleteAdventureIfFinal(outputs);
        var scene = Scene;
        // The final scene's planned rewards still to give are offered in this last step only (the adventure is completed).
        var planned = AdventureActions.RewardChoices(Adventure, Session.Adventure, Language, concluding: true) ?? [];
        if (rewardsGiven && planned.Count == 0)
            await NarrateOnlyAsync(outputs, AdventureActions.Epilogue(Language), GmTurnKind.Ending, cancellationToken);
        else
        {
            scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, AdventureActions.Ending(final, Language, GainedInScene(), planned)));
            _concluding = true;
            try
            {
                if (followUp < _options.MaxFollowUps)
                {
                    _nextKind = GmTurnKind.Ending;
                    await GmStepAsync(outputs, followUp + 1, cancellationToken);
                }
            }
            finally
            {
                _concluding = false;
            }
        }
        ForgoRewards();
        // Unless the GM already ended it (or a fight started), the chapter of the adventure ends here.
        if (Scene == scene && !scene.IsEnded && Encounter is null && Session.PendingRolls.Count == 0)
            await EndSceneAsync(outputs, Adventure.Title[Language], endChapter: true, cancellationToken);
    }

    /// <summary>
    /// Player inputs in the final scene past which the engine concludes the adventure itself: Claude Haiku stayed in it for
    /// 70 to 85 inputs (questions to every NPC, a new wolf invented around the mill, the search for Toby started again) in
    /// spite of the reminder from <see cref="AdventureActions.FinalSceneNudge"/> on; the campaign then goes on.
    /// </summary>
    public const int FinalSceneLimit = 3 * AdventureActions.FinalSceneNudge;

    /// <summary>After a player input: the final scene has lasted <see cref="FinalSceneLimit"/> inputs, the engine concludes the adventure.</summary>
    private async Task ConcludeLongFinalSceneAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (Adventure is null || Session.Adventure is not { Completed: false } progress || !Adventure.FindScene(progress.SceneId)!.IsFinal
            || !AwaitsPlayer || AdventureSceneInputs() < FinalSceneLimit)
            return;
        var note = LocalizedText.Create(l => l.Pick("La dernière scène s'achève : l'aventure se conclut.", "The last scene draws to a close: the adventure concludes."));
        outputs.Add(new GameOutput(GameOutputKind.Note, note));
        Log(new ActionApplied(FinalSceneType, note));
        await ConcludeAdventureAsync(outputs, followUp: 0, rewardsGiven: false, cancellationToken);
    }

    /// <summary>Type of the <see cref="ActionApplied"/> event logging an adventure concluded by the engine (<see cref="FinalSceneLimit"/>).</summary>
    public const string FinalSceneType = "final_scene";

    /// <summary>The GM ended a story scene during the adventure's final scene: the adventure is complete.</summary>
    private void CompleteAdventureIfFinal(TurnOutputs outputs)
    {
        if (Adventure is null || Session.Adventure is not { Completed: false } progress || !Adventure.FindScene(progress.SceneId)!.IsFinal)
            return;
        progress.Completed = true;
        if (!Session.CompletedAdventures.Contains(progress.AdventureId))
            Session.CompletedAdventures.Add(progress.AdventureId);
        Log(new AdventureCompleted(progress.AdventureId));
        var title = Adventure.Title;
        outputs.Add(new GameOutput(GameOutputKind.Note, LocalizedText.Create(l => l.Pick($"Aventure terminée : « {title[l]} »", $"Adventure completed: \"{title[l]}\""))));
    }

    /// <summary>Type of the <see cref="ActionApplied"/> event logging the recovery between two adventures.</summary>
    public const string DowntimeType = "downtime";

    /// <summary>
    /// In a campaign, once the current adventure is completed and the player is free to act: its chapter ends (if the GM did
    /// not end it), then the next adventure of the campaign starts in a new chapter — its quest is added and the GM presents
    /// its first scene. Without a next adventure the game goes on as free play in the world.
    /// </summary>
    private async Task ContinueCampaignAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (OpenWorld is not null)
        {
            await ContinueOpenWorldAsync(outputs, cancellationToken);
            return;
        }
        if (Session.Adventure is not { Completed: true } progress || !AwaitsPlayer
            || Session.Setting?.NextAdventure(progress.AdventureId, Session.CompletedAdventures) is not { } next)
            return;

        await EndChapterAsync(outputs, Adventure?.Title[Language], cancellationToken);
        LeaveAdventureCompanions(outputs);
        BeginAdventure(outputs, next);
        var opening = AdventureActions.NextOpening(next, Language);
        // Days pass between two adventures: the character recovers as the rules allow.
        PassTime(GameTime.MinutesPerDay, inScene: false);
        if (PartyRules.Downtime() is { } recovered && recovered[Language].Length > 0)
        {
            Sync();
            outputs.Add(new GameOutput(GameOutputKind.Note, recovered));
            Log(new ActionApplied(DowntimeType, recovered));
            opening += "\n" + Language.Pick($"Entre les deux aventures, le personnage a récupéré : {recovered[Language]}", $"Between the two adventures, the character recovered: {recovered[Language]}");
        }
        Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, opening));
        await OpeningStepAsync(outputs, Opening.NextAdventure, cancellationToken);
    }

    /// <summary>
    /// <paramref name="next"/> becomes the adventure the game follows, from its first scene: its quest is added, what the character
    /// knows of it enters the glossary, its first scene is furnished. The GM presents it afterwards.
    /// </summary>
    private void BeginAdventure(TurnOutputs outputs, Adventure next)
    {
        Session.Adventure = AdventureProgress.Start(next);
        Adventure = next.Bind(Session.Setting?.Resolve());
        _plannedTypes = PlannedTypes(next);
        GameSession.AddQuest(Session.World, next, Language);
        GameSession.AddKnown(Session.World, Adventure, Language);
        FurnishScene(atCurrentPlace: false);
        Session.Remaining.Clear();
        Session.Suggestions.Clear();
        Log(new AdventureStarted(next.Id, next.Title));
        outputs.Add(new GameOutput(GameOutputKind.Note, LocalizedText.Create(l => l.Pick($"Nouvelle aventure : « {next.Title[l]} »", $"New adventure: \"{next.Title[l]}\""))));
    }

    /// <summary>
    /// The adventure is over: its own NPCs who followed the character (a rescued boy…) stay where they are, the world's NPCs may
    /// go on with the character. Without it, they followed the character into the next adventures.
    /// </summary>
    private void LeaveAdventureCompanions(TurnOutputs outputs)
    {
        if (Adventure is null)
            return;
        var own = Adventure.Npcs.Where(n => !n.FromWorld).ToList();
        foreach (var npc in Session.World.Npcs.Where(n => n.Following && n.SourceId is null && !n.Companion
            && own.Any(o => World.WorldState.SameName(o.Name[Language], n.Name))))
        {
            npc.Following = false;
            npc.LocationId = Session.World.CurrentLocationId ?? npc.LocationId;
            var where = Session.World.CurrentLocation?.Name;
            var note = new LocalizedText($"{npc.Name} quitte le personnage" + (where is null ? "" : $" (reste à : {where})"),
                $"{npc.Name} leaves the character" + (where is null ? "" : $" (stays at: {where})"));
            outputs.Add(new GameOutput(GameOutputKind.Note, note));
            Log(new ActionApplied(WorldActions.NpcFollow, note));
        }
    }

    /// <summary>
    /// After the character moved during an adventure scene with its own light: the place reached takes it, once per scene
    /// (the GM may change it afterwards with update_location).
    /// </summary>
    private void LightScenePlace()
    {
        if (Adventure is null || Session.Adventure is not { Completed: false } progress || progress.LitScene == progress.SceneId
            || Adventure.FindScene(progress.SceneId)?.Light is not { } light || Session.World.CurrentLocation is not { } place)
            return;
        place.Light = light;
        progress.LitScene = progress.SceneId;
    }

    /// <summary>
    /// Puts the current adventure scene's items (<see cref="AdventureScene.Items"/>) in its place, once per scene: its world
    /// place when it has one, else (<paramref name="atCurrentPlace"/>) the place the character reached or is at in the scene.
    /// </summary>
    private void FurnishScene(bool atCurrentPlace)
    {
        if (Adventure is null || Session.Adventure is not { Completed: false } progress || progress.Furnished.Contains(progress.SceneId)
            || Adventure.FindScene(progress.SceneId) is not { Items.Count: > 0 } scene)
            return;
        var place = scene.Place is { } id ? Session.World.LocationById(id) : null;
        if (place is null && atCurrentPlace)
            place = Session.World.CurrentLocation;
        if (place is null)
            return;
        var checkOnly = scene.Checks.SelectMany(c => c.Reveals ?? []).ToHashSet(StringComparer.Ordinal);
        place.Furnish(scene.Items, Language, checkOnly, id => Adventure.FindNpc(id)?.Name[Language] ?? Session.World.Npcs.FirstOrDefault(n => n.SourceId == id)?.Name);
        progress.Furnished.Add(scene.Id);
    }

    /// <summary>Makes hidden items found; the text for the GM (<paramref name="format"/> with the items for {0}), logged.</summary>
    private string Reveal(IReadOnlyList<(Location Place, PlacedItem Item)> found, string format)
    {
        foreach (var (place, item) in found)
            place.Items[place.Items.IndexOf(item)] = item with { Hidden = false, CheckOnly = false };
        Log(new ItemsFound(FoundNote(found)));
        return GmPrompts.EngineTag(Language) + " " + string.Format(format, string.Join(", ", found.Select(f => GmPrompts.PlacedItemLabel(f.Item))));
    }

    private static LocalizedText FoundNote(IReadOnlyList<(Location Place, PlacedItem Item)> found)
    {
        var names = string.Join(", ", found.Select(f => GmPrompts.PlacedItemLabel(f.Item)));
        return new($"Découverte : {names}", $"Found: {names}");
    }
}
