using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// Following the written adventure: scene changes, planned rewards, conclusion, the next adventure of the campaign, and what the
/// current scene puts in the world (its light, its items, its NPCs).
/// </summary>
internal sealed class AdventureDirector(GameEngine engine) : EnginePart(engine)
{
    /// <summary>The engine asks the GM for the rewards of the adventure it is concluding: the final scene's planned rewards are offered.</summary>
    public bool Concluding { get; private set; }

    private (Adventure? Of, IReadOnlySet<string> Types) _plannedTypes = (null, new HashSet<string>());

    /// <summary>Action types the adventure uses for its planned checks and fights (e.g. request_check, start_combat).</summary>
    public IReadOnlySet<string> PlannedTypes
    {
        get
        {
            if (!ReferenceEquals(_plannedTypes.Of, Adventure))
                _plannedTypes = (Adventure, TypesOf(Adventure));
            return _plannedTypes.Types;
        }
    }

    private IReadOnlySet<string> TypesOf(Adventure? adventure) => adventure is null ? new HashSet<string>() : adventure.Scenes
        .SelectMany(s => s.Checks.Select(c => c.Roll is { } roll && roll.TryGetProperty("type", out var type) ? type.GetString() : null)
            .Concat(s.Encounters.SelectMany(e => e.Foes).Select(f => Rules.FoeAction(f, Language, AdventureActions.NpcName(adventure, f, Language))?.Type)))
        .OfType<string>()
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>Player inputs since the current adventure scene started (or the adventure, for its first scene).</summary>
    public int AdventureSceneInputs() => Session.Log.SinceAdventureScene().Count(e => e is PlayerActed);

    /// <summary>The way from the current scene to <paramref name="next"/> is open: always, without tasks (<see cref="AdventureTasks"/>).</summary>
    public bool IsOpen(AdventureScene next) => Adventure is not { Tasks.Count: > 0 } || AdventureTasks.OpenExits(Adventure, Session.Adventure!).Any(e => e.Scene == next.Id);

    /// <summary>
    /// Ends the current story scene (and the chapter if the GM ended it too), moves the adventure to <paramref name="next"/>
    /// and has the GM present it with its notes.
    /// </summary>
    /// <param name="applied">What the leaving answer applied (money, items, XP…): the new scene's transcript does not show it,
    /// so the GM is told, lest it grant the same rewards again.</param>
    /// <param name="arrival">The leaving answer when it already told the arrival at the scene's place: the player acts next. Asked
    /// to present the scene all the same, the GM moved the character on without them (into the lair they had stopped in front of).</param>
    public async Task NextAdventureSceneAsync(TurnOutputs outputs, AdventureScene next, GmAction? end, int followUp, CancellationToken cancellationToken,
        IReadOnlyList<string>? applied = null, GmResponse? arrival = null)
    {
        var progress = Session.Adventure!;
        var current = Adventure!.FindScene(progress.SceneId)!;
        // What was just told, before the scene ends with its transcript.
        var (input, told) = (Scene.Transcript.LastOrDefault(e => e.Role == TranscriptRole.Player)?.Content,
            string.Join("\n\n", Reader.AnswersSincePlayerInput().AsEnumerable().Reverse().Select(a => a.Narration).Where(n => n.Length > 0)));
        bool back = progress.Visited.Contains(next.Id);
        // Planned rewards are asked by the MissedRewards net instead.
        if (Options.CheckSceneRewards && current.Rewards is not null && current.PlannedRewards.Count == 0 && !current.IsFinal)
            await ApplyMissingRewardsAsync(outputs, current, cancellationToken);
        // A detour into a scene written for the game keeps the scene left open: its rewards wait for the way back.
        if (!next.Id.StartsWith(AdventureActions.GeneratedScenePrefix, StringComparison.Ordinal))
            ForgoRewards();
        await Keeper.EndSceneAsync(outputs, end?.GetText("title") ?? current.Title[Language], end?.Type == WorldActions.EndChapter, cancellationToken, WorldActions.DurationOf(end));

        progress.SceneId = next.Id;
        progress.FightDistance = null;
        progress.FightSurprise = null;
        if (!progress.Visited.Contains(next.Id))
            progress.Visited.Add(next.Id);
        Log(new AdventureSceneStarted(next.Id, next.Title));
        FurnishScene(atCurrentPlace: false);
        outputs.Note(LocalizedText.Create(l => l.Pick($"Aventure : « {next.Title[l]} »", $"Adventure: \"{next.Title[l]}\"")));

        FollowFrom(next, outputs);

        if (arrival is not null && Arrive(outputs, next, arrival))
        {
            TellGm(AdventureActions.SceneReached(next, Language, arrival.Narration, applied ?? []));
            return;
        }

        var met = next.Npcs.Select(Adventure.FindNpc).OfType<AdventureNpc>()
            .Select(n => Session.World.Npcs.FirstOrDefault(w => n.FromWorld && w.SourceId == n.Id || WorldState.SameName(w.Name, n.Name[Language])))
            .OfType<Npc>().Where(n => n.Met && n.Status == NpcStatus.Alive).Select(n => n.Name).ToList();
        var start = AdventureActions.SceneStart(next, Language, applied ?? [], input, told, back, met);
        if (Session.Remaining.Count > 0)
            start += GmPrompts.StillWanted(Language, Session.Remaining);
        TellGm(start);
        // Neither the climax nor a scene written for the game shares the stage with an event.
        if (!next.IsFinal && !next.Id.StartsWith(AdventureActions.GeneratedScenePrefix, StringComparison.Ordinal))
            Events.Reach(Events.AdventureMoment, outputs);
        if (followUp >= Options.MaxFollowUps)
            return;
        // Medium quality: the scene's text may say it starts later (« le matin », after a siege at night): the answer says when.
        await Applier.GmStepAsync(outputs, new GmCall(Opening: Medium ? Opening.Scene : Opening.None, FollowUp: followUp + 1), cancellationToken);
    }

    /// <summary>
    /// Puts the character in the scene's own place, with the move of the answer that told the arrival (held back until the scene
    /// changed); a place of the world was reached already. False when the move is refused: the GM presents the scene.
    /// </summary>
    private bool Arrive(TurnOutputs outputs, AdventureScene next, GmResponse arrival)
    {
        if (next.Location is not { } own)
            return true;
        var told = arrival.Actions.First(a => a.Type == WorldActions.ChangeLocation && a.GetText("location") is { } name && WorldState.SameName(name, own.Name[Language]));
        var move = told.GetText("description") is null && WorldActions.Destination(told, Session.World) is null
            ? GmAction.Create(WorldActions.ChangeLocation, new { location = own.Name[Language], description = own.Description[Language] })
            : told;
        if (Catalog.Apply(move) is not GmActionApplied applied)
            return false;
        outputs.Note(applied.Note);
        Log(new ActionApplied(move.Type, applied.Note) { Action = move });
        if (Perceive() is { } notice && notice != LocalizedText.Empty)
            outputs.Note(notice);
        return true;
    }

    /// <summary>
    /// Before leaving an adventure scene with planned rewards: a short call where the GM applies the rewards earned there and
    /// still missing (rule-system actions only, applied when valid; its narration is not shown).
    /// </summary>
    private async Task ApplyMissingRewardsAsync(TurnOutputs outputs, AdventureScene scene, CancellationToken cancellationToken)
    {
        var rewards = Catalog.Actions.Where(a => !WorldActions.Types.Contains(a.Type) && !PlannedTypes.Contains(a.Type) && !a.Declared && !Catalog.PlannedOnly(a.Type)).ToList();
        if (rewards.Count == 0)
            return;
        TellGm(AdventureActions.RewardsCheck(scene, Language, GainedInScene()));
        var messages = Dialogue.BuildMessages("", await Dialogue.BudgetAsync(cancellationToken));
        for (int attempt = 1; attempt <= Options.MaxCorrections + 1; attempt++)
        {
            var request = new LlmRequest(messages)
            {
                JsonSchema = GmResponse.ActionsSchema(rewards),
                Temperature = Options.GmTemperature,
                MaxTokens = Options.GmMaxTokens,
                StableSystemPrefix = GmPrompts.StablePrefixLength(messages[0].Content, Language),
            };
            var content = await Dialogue.CompleteGmAsync(request, cancellationToken);
            Observer?.NarrationDiscarded();
            List<string> errors;
            if (GmResponse.TryParse(content, out var parsed, out var parseError))
            {
                // Small models grant again what the list says was given: an action identical to one of the scene's is dropped.
                var given = Scene.Transcript.Where(e => e.Role == TranscriptRole.GameMaster)
                    .SelectMany(e => GmResponse.TryParse(e.Content, out var answer, out _) ? answer.Actions : [])
                    .Select(Likeness.KeyOf).ToHashSet(StringComparer.Ordinal);
                var actions = parsed.Actions.Where(a => rewards.Any(r => r.Type == a.Type) && !given.Contains(Likeness.KeyOf(a)) && Nets.RepeatedReward(a) is null).ToList();
                errors = Catalog.Validate(actions);
                if (errors.Count == 0)
                {
                    var notes = new List<string>();
                    foreach (var action in actions)
                        if (Character.Apply(action) is GmActionApplied applied && applied.Note != LocalizedText.Empty)
                        {
                            outputs.Note(applied.Note);
                            notes.Add((applied.GmReport ?? applied.Note)[Language]);
                            Log(new ActionApplied(action.Type, applied.Note) { Action = action });
                        }
                    Sync();
                    Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.GameMaster, (parsed with { Narration = "", Actions = actions }).ToJson()));
                    if (notes.Count > 0)
                        TellGm(GmPrompts.Results(Language, notes));
                    return;
                }
            }
            else
                errors = [Language.Pick("format invalide (", "invalid format (") + parseError + ")"];
            Log(new GmAnswerRejected(attempt, errors, content));
            messages = [.. messages, LlmMessage.Assistant(content), LlmMessage.User(GmPrompts.Correction(Language, errors))];
        }
    }

    /// <summary>
    /// What the rule system granted or took (XP, money, items…) since the current adventure scene started, and whether a fight
    /// took place there: shown to the GM with the scene's planned rewards when the character leaves it.
    /// </summary>
    private IReadOnlyList<string> GainedInScene()
    {
        var events = Session.Log.SinceAdventureScene();
        var gained = events.OfType<ActionApplied>().Where(a => !WorldActions.Types.Contains(a.Type))
            .Select(a => a.Note[Language].Replace('\n', ' ').TrimEnd('.')).ToList();
        if (events.OfType<EncounterEnded>().Any())
            gained.Add(Language.Pick("un combat (ses PX sont donnés par le moteur)", "a fight (its XP are granted by the engine)"));
        return gained;
    }

    /// <summary>The current scene's planned rewards still to give are forgone (the character leaves the scene without them).</summary>
    private void ForgoRewards()
    {
        if (Adventure is null || Session.Adventure is not { } progress)
            return;
        // A scene whose task is still to do is left for a while only: what it holds waits for the character.
        if (AdventureTasks.OpenTask(Adventure, progress, Adventure.FindScene(progress.SceneId)!) is not null)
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
    public async Task ConcludeAdventureAsync(TurnOutputs outputs, int followUp, bool rewardsGiven, CancellationToken cancellationToken)
    {
        var final = Adventure!.FindScene(Session.Adventure!.SceneId)!;
        EndIfFinal(outputs);
        var scene = Scene;
        CloseRewardsPaidByHand();
        // The final scene's planned rewards still to give are offered in this last step only (the adventure is completed).
        var planned = AdventureActions.RewardChoices(Adventure, Session.Adventure, Language, concluding: true) ?? [];
        if (rewardsGiven && planned.Count == 0)
            await Dialogue.NarrateOnlyAsync(outputs, AdventureActions.Epilogue(Language), GmTurnKind.Ending, cancellationToken);
        else
        {
            TellGm(AdventureActions.Ending(final, Language, GainedInScene(), planned, AdventureActions.OnlyOne(Adventure, Session.Adventure, Language)));
            Concluding = true;
            try
            {
                if (followUp < Options.MaxFollowUps)
                    await Applier.GmStepAsync(outputs, new GmCall(GmTurnKind.Ending, FollowUp: followUp + 1), cancellationToken);
            }
            finally
            {
                Concluding = false;
            }
        }
        ForgoRewards();
        SettleAdventure(outputs);
        // Unless the GM already ended it (or a fight started), the chapter of the adventure ends here.
        if (Scene == scene && !scene.IsEnded && Encounter is null && Session.PendingRolls.Count == 0)
            await Keeper.EndSceneAsync(outputs, Adventure.Title[Language], endChapter: true, cancellationToken);
    }

    /// <summary>
    /// The answer that brought the adventure to its end paid a final reward itself (give_money instead of "rewards", kept when sent
    /// back): it counts as given, or the conclusion would pay it a second time (Haiku, 2026-12-24). The ways of one choice, which often
    /// grant the same thing, go together. Only what this turn paid: an earlier payment may have been an advance.
    /// </summary>
    private void CloseRewardsPaidByHand()
    {
        var progress = Session.Adventure!;
        var granted = AdventureActions.GivenRewards(Adventure!, progress).SelectMany(r => r.Grants).Select(AsAction).ToList();
        var paid = Session.Log.SinceInput().OfType<ActionApplied>().Select(a => a.Action).OfType<GmAction>()
            .Where(a => !granted.Any(g => Likeness.SamePayment(a, g))).ToList();
        foreach (var (reward, key) in AdventureActions.AvailableRewards(Adventure!, progress).ToList())
            // With an advance taken off, the GM may pay what is left or, wrongly, the whole sum: the reward is given either way.
            if (Paid(reward.Grants) || reward.Promised is { } promised && Paid(promised))
            {
                progress.Used.Add(key);
                // The other ways of the choice go with it.
                progress.Used.AddRange(AdventureActions.AvailableRewards(Adventure!, progress)
                    .Where(r => reward.Choice is not null && r.Reward.Choice == reward.Choice).Select(r => r.Key).ToList());
            }

        bool Paid(IReadOnlyList<System.Text.Json.JsonElement> grants) => grants.Count > 0 && grants.Select(AsAction).All(g => paid.Any(a => Likeness.SamePayment(a, g)));

        static GmAction AsAction(System.Text.Json.JsonElement grant) => new(grant.GetProperty("type").GetString()!, grant);
    }

    /// <summary>After a player input: the final scene has lasted <see cref="AdventureActions.FinalSceneLimit"/> inputs, the engine concludes the adventure.</summary>
    public async Task ConcludeLongFinalSceneAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        if (Adventure is null || Session.Adventure is not { Completed: false } progress || !Adventure.FindScene(progress.SceneId)!.IsFinal
            || !AwaitsPlayer || AdventureSceneInputs() < AdventureActions.FinalSceneLimit)
            return;
        var note = LocalizedText.Create(l => l.Pick("La dernière scène s'achève : l'aventure se conclut.", "The last scene draws to a close: the adventure concludes."));
        outputs.Note(note);
        Log(new ActionApplied(EngineActions.FinalScene, note));
        await ConcludeAdventureAsync(outputs, followUp: 0, rewardsGiven: false, cancellationToken);
    }

    /// <summary>The GM ended a story scene during the adventure's final scene: the adventure is complete.</summary>
    public void CompleteAdventureIfFinal(TurnOutputs outputs)
    {
        if (EndIfFinal(outputs))
            SettleAdventure(outputs);
    }

    /// <summary>The adventure is over in its final scene, well unless that scene is a failure. True when it just ended.</summary>
    private bool EndIfFinal(TurnOutputs outputs)
    {
        if (Adventure is null || Session.Adventure is not { Completed: false } progress || !Adventure.FindScene(progress.SceneId)!.IsFinal)
            return false;
        progress.Completed = true;
        if (EndedBadly())
            return true;
        if (!Session.CompletedAdventures.Contains(progress.AdventureId))
            Session.CompletedAdventures.Add(progress.AdventureId);
        Log(new AdventureCompleted(progress.AdventureId));
        var title = Adventure.Title;
        outputs.Note(LocalizedText.Create(l => l.Pick($"Aventure terminée : « {title[l]} »", $"Adventure completed: \"{title[l]}\"")));
        return true;
    }

    /// <summary>The final scene is a failure, or the GM closed the adventure's quest as failed. Never a floor of a dungeon: it would be delved again and again.</summary>
    private bool EndedBadly() => Town.OpenWorld?.Floors.Contains(Adventure!.Id) != true
        && (Adventure!.FindScene(Session.Adventure!.SceneId)!.Fails || QuestOf(Adventure) is { Status: QuestStatus.Failed });

    /// <summary>The adventure's quest in the journal.</summary>
    private Quest? QuestOf(Adventure adventure) =>
        adventure.Quest is { } written ? Session.World.Quests.FirstOrDefault(q => WorldState.SameName(q.Title, written.Title[Language])) : null;

    /// <summary>
    /// The adventure just ended, its last words told: what it changes in the world. The GM may have closed its quest as failed only while
    /// concluding: it counts.
    /// </summary>
    private void SettleAdventure(TurnOutputs outputs)
    {
        var progress = Session.Adventure!;
        if (EndedBadly())
        {
            Session.CompletedAdventures.Remove(progress.AdventureId);
            progress.Failure = AdventureFailure.Story;
            FailQuest(outputs, Adventure!, AdventureFailure.Story);
            return;
        }
        // Left to the GM, the quest stayed in progress in the journal of a goal reached (Qwen4, 2026-12-30). A dungeon's floor is delved again.
        if (QuestOf(Adventure!) is { Status: QuestStatus.Active } done && Town.OpenWorld?.Floors.Contains(Adventure!.Id) != true)
        {
            done.Status = QuestStatus.Completed;
            var note = new LocalizedText($"Quête « {done.Title} » : accomplie", $"Quest \"{done.Title}\": completed");
            outputs.Note(note);
            Log(new ActionApplied(WorldActions.UpdateQuest, note));
        }
        Forces.QuestOver(progress.AdventureId, success: true, outputs);
        Events.QuestOver(progress.AdventureId, failed: false);
    }

    /// <summary>
    /// The adventure <paramref name="quest"/> is failed, under way or not begun yet: it is not offered again, its quest is closed, and the
    /// world changes as the campaign says (<see cref="QuestRule.OnFailure"/>), unless it could be refused freely.
    /// </summary>
    public void FailQuest(TurnOutputs outputs, Adventure quest, AdventureFailure why, bool free = false)
    {
        if (!Session.FailedAdventures.Contains(quest.Id))
            Session.FailedAdventures.Add(quest.Id);
        if (QuestOf(quest) is { } entry)
            entry.Status = QuestStatus.Failed;
        var note = AdventureActions.Failed(quest, why);
        Log(new AdventureFailed(quest.Id, why, note));
        outputs.Note(note);
        TellGm(GmPrompts.EngineTag(Language) + " " + note[Language]);
        if (!free)
            Forces.QuestOver(quest.Id, success: false, outputs);
        Events.QuestOver(quest.Id, failed: true);
    }

    /// <summary>The adventure being followed ends here, failed. What comes next is <see cref="ContinueCampaignAsync"/>'s.</summary>
    public void FailAdventure(TurnOutputs outputs, AdventureFailure why)
    {
        var progress = Session.Adventure!;
        progress.Completed = true;
        progress.Failure = why;
        progress.PendingScene = null;
        FailQuest(outputs, Adventure!, why);
    }

    /// <summary>The adventure being followed may be given up: a quest of an open world, not a floor of its dungeon.</summary>
    public bool MayGiveUp => Town.OpenWorld is { } open && Session.Adventure is { Completed: false } progress && !open.Floors.Contains(progress.AdventureId);

    /// <summary>
    /// The GM may say in its "scene" field that the player gives the quest up. Not in the final scene, where leaving is how a story ends.
    /// </summary>
    public bool GmMayGiveUp => MayGiveUp && Adventure?.FindScene(Session.Adventure!.SceneId) is { IsFinal: false };

    /// <summary>The GM's latest answer had the player give the quest up: it is failed once the turn leaves them free.</summary>
    private bool _givenUp;

    /// <summary>
    /// What the GM's answer says of it. Without this way out, Claude Haiku had a party that went home for good walk up galleries made up
    /// one after the other, the quest still going on.
    /// </summary>
    public void TakeGiveUp(GmResponse response) => _givenUp = GmMayGiveUp && AdventureActions.IsGivenUp(response.Scene);

    private void GiveUpIfSaid(TurnOutputs outputs)
    {
        if (!_givenUp || !AwaitsPlayer)
            return;
        _givenUp = false;
        if (MayGiveUp)
            FailAdventure(outputs, AdventureFailure.Abandoned);
    }

    /// <summary>The deadline of the adventure being followed went by before its final scene, and the player is free to act: it is failed.</summary>
    private void CheckDeadline(TurnOutputs outputs)
    {
        if (Adventure is not null && AwaitsPlayer && Session.Adventure is { Completed: false, Deadline: { } deadline } progress && Session.Story.Time > deadline
            && !Adventure.FindScene(progress.SceneId)!.IsFinal)
            FailAdventure(outputs, AdventureFailure.Expired);
    }

    /// <summary>The adventure being followed begins: how long it may take, shown to the player and kept in the journal.</summary>
    public void SetDeadline(TurnOutputs outputs)
    {
        if (Adventure is null || Session.Adventure is not { Completed: false, Deadline: null } progress
            || (Events.DueOf(progress.AdventureId) ?? (Session.Setting?.Campaign?.RuleOf(progress.AdventureId)?.Days is { } days
                ? GameTime.EndOfDay(Session.Story.Time, days) : null)) is not { } deadline)
            return;
        progress.Deadline = deadline;
        var note = AdventureActions.Deadline(deadline);
        QuestOf(Adventure)?.Notes.Add(note[Language]);
        outputs.Note(note);
        Log(new ActionApplied(EngineActions.Deadline, note));
    }

    /// <summary>What the GM is reminded of an adventure that must be done in time; null without a deadline or in its final scene.</summary>
    public string? DeadlineReminder() => Adventure is not null && Session.Adventure is { Completed: false, Deadline: { } deadline } progress
        && !Adventure.FindScene(progress.SceneId)!.IsFinal ? AdventureActions.DeadlineReminder(deadline, Session.Story.Time, Language) : null;

    /// <summary>
    /// In a campaign, once the current adventure is completed and the player is free to act: its chapter ends (if the GM did
    /// not end it), then the next adventure of the campaign starts in a new chapter — its quest is added and the GM presents
    /// its first scene. Without a next adventure the game goes on as free play in the world.
    /// </summary>
    public async Task ContinueCampaignAsync(TurnOutputs outputs, CancellationToken cancellationToken)
    {
        GiveUpIfSaid(outputs);
        CheckDeadline(outputs);
        if (Town.OpenWorld is not null)
        {
            await Town.ContinueOpenWorldAsync(outputs, cancellationToken);
            return;
        }
        if (await Quests.ContinueAsync(outputs, cancellationToken))
            return;
        if (Session.Adventure is not { Completed: true } progress || !AwaitsPlayer
            || Session.Setting?.NextAdventure(progress.AdventureId, Session.CompletedAdventures) is not { } next)
            return;

        await Keeper.EndChapterAsync(outputs, Adventure?.Title[Language], cancellationToken);
        LeaveAdventureCompanions(outputs);
        var (previous, failed) = (Adventure, progress.Failure);
        BeginAdventure(outputs, next);
        var opening = (failed is { } why ? AdventureActions.Failed(previous!, why)[Language] + "\n" : "") + AdventureActions.NextOpening(next, Language);
        // Days pass between two adventures: the character recovers as the rules allow.
        Clock.PassTime(GameTime.MinutesPerDay, inScene: false);
        if (PartyRules.Downtime() is { } recovered && recovered[Language].Length > 0)
        {
            Sync();
            outputs.Note(recovered);
            Log(new ActionApplied(EngineActions.Downtime, recovered));
            opening += "\n" + Language.Pick($"Entre les deux aventures, le personnage a récupéré : {recovered[Language]}", $"Between the two adventures, the character recovered: {recovered[Language]}");
        }
        TellGm(opening);
        await Applier.GmStepAsync(outputs, new GmCall(Opening: Opening.NextAdventure), cancellationToken);
    }

    /// <summary>
    /// <paramref name="next"/> becomes the adventure the game follows, from its first scene: its quest is added, what the character
    /// knows of it enters the glossary, its first scene is furnished. The GM presents it afterwards.
    /// </summary>
    public void BeginAdventure(TurnOutputs outputs, Adventure next)
    {
        Session.Adventure = AdventureProgress.Start(next, Session.World.Party.Select(n => n.Id));
        var followed = Engine.Adventure = Engine.SettleReward(next.Bind(Engine.SettingOf(next)));
        GameSession.AddQuest(Session.World, next, Language);
        Quests.NoteAgreed(next);
        GameSession.AddKnown(Session.World, followed, Language);
        FurnishScene(atCurrentPlace: false);
        Session.Remaining.Clear();
        Session.Suggestions.Clear();
        Log(new AdventureStarted(next.Id, next.Title));
        outputs.Note(LocalizedText.Create(l => l.Pick($"Nouvelle aventure : « {next.Title[l]} »", $"New adventure: \"{next.Title[l]}\"")));
        SetDeadline(outputs);
        Events.QuestBegins(next.Id, outputs);
    }

    /// <summary>
    /// The adventure is over: its own NPCs who followed the character (a rescued boy…) stay where they are, the world's NPCs may
    /// go on with the character. Without it, they followed the character into the next adventures.
    /// </summary>
    /// <param name="home">
    /// The character goes back to an open world's town, days pass: the world's NPCs the adventure brought along (a scholar
    /// escorted, a porter carried back) go home too; not those who went along before it.
    /// </param>
    public void LeaveAdventureCompanions(TurnOutputs outputs, bool home = false)
    {
        if (Adventure is null)
            return;
        var before = Session.Adventure?.Accompanied ?? [];
        foreach (var npc in Session.World.Npcs.Where(n => n.Following && !n.Companion
            && Adventure.Npcs.Any(o => o.FromWorld ? home && n.SourceId == o.Id && !before.Contains(n.Id)
                : (n.SourceId is null || n.SourceId == o.Id) && WorldState.SameName(o.Name[Language], n.Name))))
        {
            npc.Following = false;
            var place = Session.World.LocationById(npc.SourceId is { } source ? Session.Setting?.Resolve()?.FindNpc(source)?.Location : null)
                // Whoever came along goes back to town with the character: a finale given up left three people on a labyrinth's stair.
                ?? (home ? Session.World.LocationById(Town.HubId) : null) ?? Session.World.CurrentLocation;
            npc.LocationId = place?.Id ?? npc.LocationId;
            var where = place?.Name;
            var note = new LocalizedText($"{npc.Name} quitte le personnage" + (where is null ? "" : $" (reste à : {where})"),
                $"{npc.Name} leaves the character" + (where is null ? "" : $" (stays at: {where})"));
            outputs.Note(note);
            Log(new ActionApplied(WorldActions.NpcFollow, note));
        }
    }

    /// <summary>
    /// The NPCs the scene has go along with the character (<see cref="AdventureScene.Follows"/>). Left to the GM, the carter of an
    /// escort was forgotten on the way in three games out of four, and whoever paid at the end asked where they were.
    /// </summary>
    private void FollowFrom(AdventureScene scene, TurnOutputs outputs)
    {
        foreach (var written in scene.Follows.Select(Adventure!.FindNpc).OfType<AdventureNpc>())
        {
            // Added to the world when the GM did not introduce them.
            if (AdventureActions.NpcState(Adventure, Session.World, written.Name[Language])
                is not { Status: NpcStatus.Alive, Following: false, Attitude: not NpcAttitude.Hostile } npc)
                continue;
            npc.Following = true;
            var note = LocalizedText.Create(l => l.Pick($"{npc.Name} accompagne le personnage", $"{npc.Name} goes along with the character"));
            outputs.Note(note);
            Log(new ActionApplied(WorldActions.NpcFollow, note));
        }
        Engine.RefreshParty();
    }

    /// <summary>The NPCs the current adventure scene lists (<see cref="AdventureScene.Npcs"/>); empty outside adventures.</summary>
    public IReadOnlyList<AdventureNpc> CurrentSceneNpcs() =>
        Adventure is { } adventure && Session.Adventure is { } progress && adventure.FindScene(progress.SceneId) is { } scene
            ? [.. scene.Npcs.Select(adventure.FindNpc).OfType<AdventureNpc>()]
            : [];

    /// <summary>A world NPC that is an NPC of the current adventure scene: the scene places them with the character.</summary>
    public bool InCurrentScene(Npc npc) => npc.SourceId is { } source && CurrentSceneNpcs().Any(n => n.Id == source);

    /// <summary>
    /// After the character moved during an adventure scene with its own light: the place reached takes it, once per scene
    /// (the GM may change it afterwards with update_location).
    /// </summary>
    public void LightScenePlace()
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
    public void FurnishScene(bool atCurrentPlace)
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
    public string Reveal(IReadOnlyList<(Location Place, PlacedItem Item)> found, string format)
    {
        foreach (var (place, item) in found)
            place.Items[place.Items.IndexOf(item)] = item with { Hidden = false, CheckOnly = false };
        Log(new ItemsFound(FoundNote(found)));
        return GmPrompts.EngineTag(Language) + " " + string.Format(format, string.Join(", ", found.Select(f => GmPrompts.PlacedItemLabel(f.Item))));
    }

    public static LocalizedText FoundNote(IReadOnlyList<(Location Place, PlacedItem Item)> found)
    {
        var names = string.Join(", ", found.Select(f => GmPrompts.PlacedItemLabel(f.Item)));
        return new($"Découverte : {names}", $"Found: {names}");
    }
}
