using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// What a valid answer of the GM does, step by step: the planned check or fight it names, its actions in order, its narration
/// kept or dropped, then the fight that starts or what comes next (the player's rolls, a follow-up, the next scene, the end of
/// a scene or of the adventure).
/// </summary>
internal sealed class AnswerApplier(GameEngine engine) : EnginePart(engine)
{
    /// <summary>
    /// An answer being applied. What its actions did is gathered here first: its narration comes before them, but is only kept
    /// when it asks for no roll and starts no fight, which is known once every action is done.
    /// </summary>
    private sealed class Answer(GmResponse response, AdventureActions.SceneChange? change, GameSession session)
    {
        /// <summary>The GM's answer, as the steps leave it.</summary>
        public GmResponse Response { get; set; } = response;

        /// <summary>What it says of the adventure's scene: it moves on, ends the adventure, or stays; null without an adventure.</summary>
        public AdventureActions.SceneChange? Change { get; } = change;

        // Where it goes in the log and the transcript, before what its actions add to them; the rolls that were waiting already.
        public int LogIndex { get; } = session.Log.Count;
        public int TranscriptIndex { get; } = session.Story.CurrentScene.Transcript.Count;
        public int PendingBefore { get; } = session.PendingRolls.Count;

        /// <summary>The planned check or fight it names, which the engine asks or starts itself.</summary>
        public List<GmAction> Planned { get; } = [];

        /// <summary>The fights it starts, once all of it is applied.</summary>
        public List<(GmAction Action, LocalizedText Description)> Fights { get; } = [];

        /// <summary>The end of the scene or of the chapter it asks for.</summary>
        public GmAction? End { get; set; }

        /// <summary>It closes the adventure's quest in its final scene: the adventure concludes, even when "scene" forgot it.</summary>
        public bool QuestClosed { get; set; }

        /// <summary>An action of it wants the GM to go on at once.</summary>
        public bool NeedsFollowUp { get; set; }

        /// <summary>What the player is told of what it did, after its narration.</summary>
        public TurnOutputs Outputs { get; } = new(null);

        /// <summary>What the GM is told of what it did.</summary>
        public List<string> Reports { get; } = [];

        /// <summary>What the rule system's actions changed (money, items, XP…), in words.</summary>
        public List<string> SystemNotes { get; } = [];

        /// <summary>Tells the player and the GM the same thing.</summary>
        public void Tell(LocalizedText text)
        {
            Outputs.Note(text);
            Reports.Add(text[session.Language]);
        }
    }

    /// <summary>Has the GM answer (what it answers is in the transcript already) and applies its answer, then what it leads to.</summary>
    /// <param name="forced">An answer the engine applies instead of asking the GM (<see cref="ForcedProgress.ForceProgressAsync"/>).</param>
    public async Task GmStepAsync(TurnOutputs outputs, GmCall call, CancellationToken cancellationToken, GmResponse? forced = null)
    {
        var warnings = new List<GameOutput>();
        var response = forced ?? await Dialogue.AskGmAsync(warnings, call, narrationOnly: false, cancellationToken);
        Keeper.ApplyOpening(response, call.Opening, outputs);
        Town.TakeTownPick(response);
        Director.TakeGiveUp(response);
        Quests.TakePick(response);
        response = Quests.KeepJournal(response);
        // "Out of the frame": a scene written for where the player goes (or none, and the character stays).
        response = await Detours.GenerateSceneIfAskedAsync(response, warnings, cancellationToken);
        // The conclusion waits for a choice the player was never given; the engine's own answers conclude when asked to.
        var held = forced is null ? Nets.HeldConclusion(response) : null;
        response = held?.Response ?? response;
        Inputs.Take(response);

        // The scene was validated by AskGmAsync; an invalid title kept by the fallback leaves the character in the current one.
        // One kept although its way out is still closed (its task not done) leaves the character there too.
        var answer = new Answer(response, Adventure is null ? null : AdventureActions.LockedScene(response, Adventure, Session.Adventure!) is null
            ? AdventureActions.Resolve(response.Scene, Adventure, Session.Adventure!) : new AdventureActions.SceneChange(null, false, null), Session);
        if (held is { } waiting)
            answer.Reports.Add(waiting.Report);
        TakePlanned(answer);
        // A fight the GM starts against the creature of a hostile NPC who is here: that foe is the NPC.
        answer.Response = answer.Response with { Actions = Fights.NameFoes(answer.Response.Actions) };
        ApplyActions(answer);
        bool startsFight = answer.Fights.Count > 0 && Encounter is null;
        Show(outputs, warnings, answer, startsFight);
        if (startsFight)
            await Fights.StartAsync(outputs, answer.Fights, cancellationToken);
        else
            await GoOnAsync(outputs, answer, call, cancellationToken);
    }

    /// <summary>
    /// A planned check or fight named by the GM: the engine requests the roll or starts the fight itself (unless the GM emitted
    /// an action of that kind). When the character moves to another scene, those of the current one no longer apply.
    /// </summary>
    private void TakePlanned(Answer answer)
    {
        if (Adventure is null || answer.Change is not { Next: null, End: false })
            return;
        var progress = Session.Adventure!;
        var response = answer.Response;
        // A planned check named along with a planned fight comes first: the fight breaks out only if the check fails.
        if (AdventureActions.PlannedRoll(response.Check, Adventure, progress, Catalog.Actions, Language, out var checkKey).Roll is { } roll)
        {
            // The GM's own roll of that kind gives way to the planned one (its DC, its planned outcome), and the check is
            // used either way: otherwise a failed check is simply asked again.
            answer.Response = response with { Actions = [.. response.Actions.Where(a => a.Type != roll.Type)] };
            answer.Planned.Add(roll);
            AdventureActions.UseCheck(Adventure, progress, checkKey!);
        }
        else if (AdventureActions.PlannedFight(response.Fight, Adventure, progress, Rules, Language, out var fightKey, Session.World).Actions is { } fight
            && response.Actions.All(a => fight.All(f => f.Type != a.Type)))
        {
            answer.Planned.AddRange(fight);
            progress.Used.Add(fightKey!);
            Fights.PlannedMap = Adventure.FindScene(progress.SceneId)!.Encounters.Where((_, i) => AdventureProgress.FightKey(progress.SceneId, i) == fightKey).First().Map;
        }
    }

    /// <summary>
    /// What the answer does, in order: its own actions, those of its decision fields, the planned rewards it names, the planned
    /// check or fight — without what must wait for the dice, what only planned rewards may grant, and a hire paid twice.
    /// </summary>
    private IReadOnlyList<GmAction> ActionsOf(Answer answer)
    {
        var response = answer.Response;
        var decided = Decided(response);
        // Before the dice: an answer that triggers a planned check or fight, or emits an action of a kind the adventure uses
        // for them (a roll, a fight), does not apply its other rule-system actions: models apply the outcome (rewards, items
        // spent) before the result. The GM is told to apply them once the result is known.
        bool beforeDice = answer.Planned.Count > 0 || response.Actions.Any(a => Director.PlannedTypes.Contains(a.Type));
        var deferred = beforeDice
            ? response.Actions.Where(a => !WorldActions.Types.Contains(a.Type) && !Director.PlannedTypes.Contains(a.Type) && Catalog.Find(a.Type) is not { Declared: true }).ToList()
            : [];
        if (deferred.Count > 0)
        {
            var types = string.Join(", ", deferred.Select(a => a.Type));
            answer.Reports.Add(Language.Pick(
                $"Actions non appliquées car données avant le résultat du jet ou du combat : {types}. Applique-les après, seulement si l'issue les justifie.",
                $"Actions not applied because given before the result of the roll or fight: {types}. Apply them afterwards, only if the outcome warrants them."));
            Log(new ActionRejected(types, new("Actions données avant le résultat : ignorées.", "Actions given before the result: ignored.")));
        }
        // Done already for the same message of the player, before the roll this answer narrates (a second spell slot spent).
        var before = Session.Log.SinceInput();
        var done = before.OfType<ActionApplied>().Select(e => e.Action).Concat(before.OfType<RollResolved>().Select(e => e.Action)).OfType<GmAction>().ToList();
        var again = response.Actions.Where(a => !deferred.Contains(a) && !Director.PlannedTypes.Contains(a.Type)
            && a.Type is not (WorldActions.EndScene or WorldActions.EndChapter or WorldActions.ChangeLocation) && done.Any(d => Likeness.SameDeed(a, d))).ToList();
        if (again.Count > 0)
        {
            var types = string.Join(", ", again.Select(a => a.Type).Distinct());
            Log(new ActionRejected(types, new("Déjà fait pour ce message du joueur : ignoré.", "Already done for this message of the player: ignored.")));
            response = response with { Actions = [.. response.Actions.Except(again)] };
        }
        // Actions only planned rewards may grant during this adventure (a fallback answer may still hold them).
        var forbidden = response.Actions.Where(a => Catalog.PlannedOnly(a.Type)).ToList();
        if (forbidden.Count > 0)
        {
            var types = string.Join(", ", forbidden.Select(a => a.Type).Distinct());
            Log(new ActionRejected(types, new("Hors des récompenses prévues de l'aventure : ignorées.", "Outside the adventure's planned rewards: ignored.")));
        }
        var rewards = TakeRewards(answer, beforeDice);
        return WithoutHirePayments(answer, [.. WithoutRewardsPaidAgain(answer, [.. response.Actions.Except(deferred).Except(forbidden)], rewards), .. decided, .. rewards.SelectMany(r => r.Grants), .. answer.Planned]);
    }

    /// <summary>
    /// The actions of the system's decision fields (e.g. a rest): applied unless the answer has one of that type, or an earlier
    /// answer to the same player input already gave that value (the GM repeats it when narrating the roll results).
    /// </summary>
    private List<GmAction> Decided(GmResponse response)
    {
        var earlier = Reader.AnswersSincePlayerInput();
        return Catalog.Decisions
            .Where(d => !earlier.Any(e => e.Decision(d.Name) is { } value && d.Find(value) is { Action: not null } choice
                && WorldState.SameName(choice.Value, response.Decision(d.Name) ?? "")))
            .Select(d => d.Find(response.Decision(d.Name))?.Action)
            .OfType<GmAction>()
            .Where(action => response.Actions.All(a => a.Type != action.Type) && !Trading.ServiceEffectTypes(response).Contains(action.Type))
            .ToList();
    }

    /// <summary>
    /// The planned rewards the GM named (current scene, before any scene change), now given: their actions come after the
    /// answer's own, so that an item put down by the answer counts. Named before the dice, they wait like the other rewards.
    /// </summary>
    private IReadOnlyList<AdventureActions.GrantedReward> TakeRewards(Answer answer, bool beforeDice)
    {
        if (Adventure is null)
            return [];
        var progress = Session.Adventure!;
        var rewards = AdventureActions.PlannedRewards(answer.Response.Rewards, Adventure, progress, Catalog.Actions, Language, Session.World, answer.Response.Actions,
            Director.Concluding).Rewards;
        if (beforeDice && rewards.Count > 0)
        {
            var labels = string.Join(", ", rewards.Select(r => Language.Pick($"« {r.Reward.Label[Language]} »", $"\"{r.Reward.Label[Language]}\"")));
            answer.Reports.Add(Language.Pick(
                $"Récompenses prévues non données car nommées avant le résultat du jet ou du combat : {labels}. Nomme-les dans « rewards » après, seulement si l'issue les justifie.",
                $"Planned rewards not given because named before the result of the roll or fight: {labels}. Name them in \"rewards\" afterwards, only if the outcome warrants them."));
            return [];
        }
        foreach (var reward in rewards)
        {
            var task = reward.Reward.Achieves ? AdventureTasks.OpenTask(Adventure, progress, Adventure.FindScene(progress.SceneId)!) : null;
            progress.Used.Add(reward.Key);
            progress.Rewarded.Add(reward.Key);
            if (task is not null)
                TellTaskDone(answer, task);
        }
        return rewards;
    }

    /// <summary>A task of the adventure is done: the player and the GM read what is left of it.</summary>
    private void TellTaskDone(Answer answer, AdventureTask task)
    {
        var (adventure, done) = (Adventure!, AdventureTasks.Done(Adventure!, Session.Adventure!));
        var left = adventure.Tasks.Where(t => AdventureTasks.StatusOf(adventure, t, done) == TaskState.Open).ToList();
        bool enough = AdventureTasks.Enough(adventure, done);
        var note = LocalizedText.Create(l => l.Pick($"Tâche accomplie : « {task.Title[l]} ».", $"Task done: \"{task.Title[l]}\".")
            + (left.Count == 0 ? "" : l.Pick($" {(enough ? "C'est assez ; encore possible" : "Reste")} : {string.Join(", ", left.Select(t => $"« {t.Title[l]} »"))}.", $" {(enough ? "That is enough; still possible" : "Left")}: {string.Join(", ", left.Select(t => $"\"{t.Title[l]}\""))}.")));
        answer.Tell(note);
        Log(new ActionApplied(EngineActions.TaskDone, note));
    }

    /// <summary>
    /// The same payment as a reward named in the same answer, written as an action too: it is the reward's, which the engine gives
    /// (Qwen4 35B A3B: "Departure covered" and give_money 5 GP). The net that asks about it speaks once per answer, and may have
    /// been spent on something else.
    /// </summary>
    private IReadOnlyList<GmAction> WithoutRewardsPaidAgain(Answer answer, IReadOnlyList<GmAction> actions, IReadOnlyList<AdventureActions.GrantedReward> rewards)
    {
        var kept = actions.ToList();
        foreach (var grant in rewards.SelectMany(r => r.Grants))
        {
            if (kept.Find(a => !WorldActions.Types.Contains(a.Type) && Likeness.SamePayment(a, grant) && SameKind(a, grant)) is not { } again)
                continue;
            kept.Remove(again);
            answer.Reports.Add(Language.Pick(
                $"{again.Type} non appliqué : c'est la récompense nommée dans « rewards », que le moteur donne lui-même.",
                $"{again.Type} not applied: it is the reward named in \"rewards\", which the engine gives itself."));
            Log(new ActionRejected(again.Type, new("Récompense prévue déjà donnée par cette réponse : ignorée.", "Planned reward already given by this answer: ignored.")));
        }
        return kept;

        // Not 5 silver for 5 gold: the same sum for the system, which reads the currency in either language ("po", the content writes
        // "gp": paid twice in French, 2026-12-30), else the texts both write are the same.
        bool SameKind(GmAction action, GmAction grant) => Rules.Trade?.MoneyGained(grant) is { } sum ? Rules.Trade.MoneyGained(action) == sum : grant.Arguments.EnumerateObject()
            .Where(p => p.Name != "reason" && p.Value.ValueKind == System.Text.Json.JsonValueKind.String)
            .All(p => action.GetText(p.Name) is not { } text || WorldState.SameName(text, p.Value.GetString()!));
    }

    /// <summary>A recruit's price paid by the GM in the answer that hires them: the engine takes it with recruit_companion.</summary>
    private IReadOnlyList<GmAction> WithoutHirePayments(Answer answer, IReadOnlyList<GmAction> actions)
    {
        if (Recruits.HirePayments(actions) is not { Count: > 0 } payments)
            return actions;
        var types = string.Join(", ", payments.Select(a => a.Type).Distinct());
        answer.Reports.Add(Language.Pick(
            $"{types} non appliqué : le moteur prend lui-même le prix de l'embauche avec recruit_companion.",
            $"{types} not applied: the engine takes the hire's price itself with recruit_companion."));
        Log(new ActionRejected(types, new("Prix de l'embauche, pris par le moteur avec recruit_companion : ignoré.", "The hire's price, taken by the engine with recruit_companion: ignored.")));
        return [.. actions.Where(a => !payments.Any(p => ReferenceEquals(p, a)))];
    }

    /// <summary>Does the answer's actions in order; the ends of scenes and the fights are kept for later (<see cref="Answer"/>).</summary>
    private void ApplyActions(Answer answer)
    {
        // A service bought (a night at the inn) brings its effect (the rest), given once the service is paid.
        var (actions, servicePaidBy) = Trading.WithServiceEffects(Trading.PaidOnce(ActionsOf(answer)));
        answer.QuestClosed = ClosesAdventureQuest(actions);
        var paidServices = new HashSet<GmAction>(ReferenceEqualityComparer.Instance);
        // Items the answer's actions gave the character (the rules' item action takes them from the place).
        var gained = new List<ItemCount>();
        foreach (var action in actions)
        {
            if (servicePaidBy.TryGetValue(action, out var purchase) && !paidServices.Contains(purchase))
                continue;
            // Taking an item the answer already gave (give_item then pick_up_item, both for "I pick up the sling"): already done.
            if (action.Type == WorldActions.PickUpItem && action.GetText("item") is { } taken && Session.World.CurrentLocation?.FindItem(taken) is null
                && gained.Any(g => Languages.All.Any(l => WorldState.SameName(g.Name[l], taken) || (g.Told is { } told && WorldState.SameName(told.Name[l], taken)))))
                continue;
            if (action.Type is WorldActions.EndScene or WorldActions.EndChapter)
            {
                // A chapter end wins over a scene end in the same answer.
                if (answer.End is null || action.Type == WorldActions.EndChapter)
                    answer.End = action;
                continue;
            }
            // Moving to a scene with a place of its own: the GM sets that place when presenting the scene; a place named in
            // the leaving answer would only duplicate it under another name.
            if (action.Type is WorldActions.ChangeLocation or WorldActions.Travel && answer.Change?.Next?.Location is not null)
                continue;

            if (Do(answer, action) is not GmActionApplied applied)
                continue;
            gained.AddRange(applied.ItemsGained);
            if (action.Type == EngineActions.BuyService)
                paidServices.Add(action);
        }
        if (Catalog.Bargains.Bind(answer.PendingBefore) is { } unasked)
        {
            answer.Outputs.Warn(unasked);
            answer.Reports.Add(unasked[Language]);
        }
        Sync();
    }

    /// <summary>
    /// Closing the adventure's quest in its final scene, once the player has acted there (not when presenting it), concludes
    /// the adventure, even when the "scene" field forgot it.
    /// </summary>
    public bool ClosesAdventureQuest(IReadOnlyList<GmAction> actions) =>
        Adventure?.Quest is { } quest && Session.Adventure is { Completed: false } progress && Adventure.FindScene(progress.SceneId)!.IsFinal
        && Scene.Transcript.Any(e => e.Role == TranscriptRole.Player) && actions.Any(a => WorldActions.ClosesQuest(a, quest.Title[Language]));

    /// <summary>Does one action and tells what it did; a roll it asks for waits for the player, a fight for the end of the answer.</summary>
    private GmActionResult Do(Answer answer, GmAction action)
    {
        var trip = Journeys.Plan(action);
        var result = Catalog.Apply(trip?.Move ?? action);
        if (result is GmActionApplied { ItemsGained.Count: > 0 } gained)
            WorldActions.ItemsGained(Session.World, gained.ItemsGained, Language);
        if (result is GmActionApplied { Summons: { } summoned })
            Engine.Summon(summoned);
        if (action.Type is WorldActions.ChangeLocation or WorldActions.Travel or WorldActions.UpdateLocation
            && Perceive() is { } notice && notice != LocalizedText.Empty)
            answer.Tell(notice);

        switch (result)
        {
            case GmActionApplied applied when applied.Note != LocalizedText.Empty:
                TellApplied(answer, action, applied);
                if (Quests.KeepAdvance(Quests.AdvanceOf(action)) is { } advance)
                    answer.Tell(advance);
                if (trip is not null)
                    Make(answer, trip);
                break;
            case GmRollRequired roll:
                Session.PendingRolls.Add(new PendingRoll(action, roll.Description));
                Log(new RollRequested(action.Type, roll.Description));
                break;
            case GmEncounterRequired required:
                answer.Fights.Add((action, required.Description));
                break;
            case GmActionRejected rejected:
                answer.Outputs.Warn(rejected.Reason);
                answer.Reports.Add(Language.Pick($"Action {action.Type} refusée : ", $"Action {action.Type} rejected: ") + rejected.Reason[Language]);
                Log(new ActionRejected(action.Type, rejected.Reason));
                break;
        }
        return result;
    }

    /// <summary>An action that changed something: told, logged, and the time it took goes by.</summary>
    private void TellApplied(Answer answer, GmAction action, GmActionApplied applied)
    {
        answer.Outputs.Note(applied.Note);
        answer.Reports.Add((applied.GmReport ?? applied.Note)[Language]);
        answer.NeedsFollowUp |= applied.NeedsFollowUp;
        if (!WorldActions.Types.Contains(action.Type))
            answer.SystemNotes.Add(applied.Note[Language]);
        Log(new ActionApplied(action.Type, applied.Note) { Action = action });
        int minutes = applied.UntilMorning ? GameTime.NightMinutes(Session.Story.Time, applied.Elapsed) : applied.Elapsed;
        if (minutes > 0 && Clock.PassTime(minutes) is var ended && ended != LocalizedText.Empty)
            answer.Tell(ended);
        if (applied.UntilMorning)
        {
            var woken = GameTime.Describe(Session.Story.Time);
            answer.Tell(LocalizedText.Create(l => l.Pick($"Réveil : {woken[l]}.", $"Waking: {woken[l]}.")));
        }
    }

    /// <summary>The character is on the way: what the journey costs and holds is told.</summary>
    private void Make(Answer answer, Trip trip)
    {
        foreach (var line in Journeys.Make(trip))
            answer.Tell(line);
        // The fight of the way: started like one the GM starts, the system's actions already fit the party.
        foreach (var foes in trip.Ambush?.Encounter ?? [])
            if (Character.Apply(foes) is GmEncounterRequired required)
                answer.Fights.Add((foes, required.Description));
    }

    /// <summary>
    /// The answer enters the transcript, the log and the turn's outputs: its narration, then what its actions did. Small models
    /// narrate the outcome before the dice: when the answer requests a roll or starts a fight (planned or emitted by the GM), its
    /// narration is dropped and the GM narrates once the dice have spoken.
    /// </summary>
    private void Show(TurnOutputs outputs, IReadOnlyList<GameOutput> warnings, Answer answer, bool startsFight)
    {
        if ((answer.Planned.Count > 0 || startsFight || Session.PendingRolls.Count > answer.PendingBefore) && answer.Response.Narration.Length > 0)
        {
            Observer?.NarrationDiscarded();
            answer.Response = answer.Response with { Narration = "" };
        }
        var response = answer.Response;
        Scene.Transcript.Insert(answer.TranscriptIndex, new TranscriptEntry(TranscriptRole.GameMaster, response.ToJson()));
        if (response.Narration.Length > 0)
        {
            outputs.Add(new GameOutput(GameOutputKind.Narration, LocalizedText.Invariant(response.Narration)));
            Session.Log.Insert(answer.LogIndex, new GmNarrated(response.Narration) { Turn = Session.Turn });
        }
        outputs.AddRange(warnings);
        outputs.AddRange(answer.Outputs);
        LearnNames(outputs, [response.Narration, .. response.Actions.Where(a => a.Type == WorldActions.NpcTold).Select(a => a.GetText("info")).OfType<string>()]);
        if (answer.Reports.Count > 0)
            TellGm(GmPrompts.Results(Language, answer.Reports));
    }

    /// <summary>What comes after an answer that starts no fight: the player's rolls, else a follow-up, the next scene, an end.</summary>
    private async Task GoOnAsync(TurnOutputs outputs, Answer answer, GmCall call, CancellationToken cancellationToken)
    {
        var next = answer.Change?.Next;
        // The reward that was to open the way was not given after all (its item is not here): the character stays.
        if (next is not null && Session.PendingRolls.Count == 0 && !Director.IsOpen(next))
        {
            TellGm(AdventureActions.StillClosed(next, Language));
            next = null;
        }
        bool goesOn = answer.NeedsFollowUp && call.FollowUp < Options.MaxFollowUps;
        // Nothing else will have the GM speak (a roll, a follow-up, the adventure's next scene or its conclusion): what the
        // answer left empty is asked now, before the scene it may end.
        if (Session.PendingRolls.Count == 0 && !goesOn && next is null && answer.Change is not { End: true } && !answer.QuestClosed)
        {
            if (answer.Response.Narration.Length == 0)
                await Dialogue.NarrateOnlyAsync(outputs, GmPrompts.SilentAnswer(Language), call.Kind ?? GmTurnKind.Ordinary, cancellationToken);
            // An empty list only: a model that does not write the field at all does not follow the schema.
            // Nor in an epilogue: the adventure's chapter ends with it.
            if (Options.SuggestActions && !Director.Concluding && answer.Response.Suggestions is { Count: 0 } && Session.Remaining.Count == 0 && !IsOver)
                Inputs.Suggest(await Dialogue.AskSuggestionsAsync(cancellationToken));
        }
        if (Session.PendingRolls.Count > 0)
        {
            // Rolls are resolved in the current scene; a scene end requested along with them is dropped, and an adventure
            // scene change waits for the result (applied after the GM narrates it, unless a fight breaks out).
            if (next is not null)
                Session.Adventure!.PendingScene = next.Id;
        }
        else if (goesOn)
            await GmStepAsync(outputs, new GmCall(FollowUp: call.FollowUp + 1), cancellationToken);
        else if (next is not null)
        {
            // The only thing the player asked for was the departure: nothing is left of it ("go to the tannery", once there).
            if (answer.Response.Intents is { Count: <= 1 })
                Session.Remaining.Clear();
            await Director.NextAdventureSceneAsync(outputs, next, answer.End, call.FollowUp, cancellationToken, answer.SystemNotes, Arrival(answer, next));
        }
        else if (answer.Change is { End: true } || answer.QuestClosed && answer.End is null)
            await Director.ConcludeAdventureAsync(outputs, call.FollowUp, rewardsGiven: answer.SystemNotes.Count > 0, cancellationToken);
        else if (answer.End is { } end)
        {
            await Keeper.EndSceneAsync(outputs, end.GetText("title"), end.Type == WorldActions.EndChapter, cancellationToken, WorldActions.DurationOf(end));
            Director.CompleteAdventureIfFinal(outputs);
        }
        else if (Scene.Transcript.Count >= Options.MaxSceneEntries)
        {
            // A scene cut for its length ends mid-action: the next scene starts with its last exchange, lest the GM
            // rebuild the situation from the summary and the recorded place only.
            var carryOver = Keeper.SceneCarryOver(Scene);
            await Keeper.EndSceneAsync(outputs, null, endChapter: false, cancellationToken);
            TellGm(carryOver);
        }
    }

    /// <summary>Shortest narration taken for an arrival told in full; a shorter one ("You set off.") leaves the scene to present.</summary>
    private const int ArrivalLength = 200;

    /// <summary>
    /// The leaving answer when it already told the arrival at the next scene's own place and gave the turn back there (it moves the
    /// character to that very place and suggests what to do next); null when the scene is still to present.
    /// </summary>
    private GmResponse? Arrival(Answer answer, AdventureScene next)
    {
        var response = answer.Response;
        bool generated = next.Id.StartsWith(AdventureActions.GeneratedScenePrefix, StringComparison.Ordinal);
        if (generated || response.Narration.Length < ArrivalLength || response.Suggestions is not { Count: > 0 })
            return null;
        bool there = next.Location is { } own
            ? response.Actions.Any(a => a.Type == WorldActions.ChangeLocation && a.GetText("location") is { } name && WorldState.SameName(name, own.Name[Language]))
            : next.Place is { } place && Session.World.CurrentLocation?.Id == place
                && response.Actions.Any(a => a.Type is WorldActions.ChangeLocation or WorldActions.Travel);
        return there ? response : null;
    }

    /// <summary>
    /// The places and NPCs of the world the player just heard named (the kept narration, what an NPC told them) enter the
    /// campaign glossary (<see cref="CampaignGlossary.Learn"/>); a note says which.
    /// </summary>
    public void LearnNames(TurnOutputs outputs, IEnumerable<string> heard)
    {
        var learned = heard.SelectMany(text => CampaignGlossary.Learn(Session.World, text)).ToList();
        if (learned.Count == 0)
            return;
        var note = CampaignGlossary.Note(learned);
        outputs.Note(note);
        Log(new ActionApplied(EngineActions.Glossary, note));
    }
}
