using System.Text.Json;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;
using static Rpg.Game.Engine.MemberNotes;

namespace Rpg.Game.Engine;

/// <summary>
/// What a valid answer of the GM does: planned checks and fights, decisions, actions on the world and the party, rolls to
/// confirm, fights that start, and what comes next (a follow-up, the next scene, the end of a scene or of the adventure).
/// </summary>
internal sealed class AnswerApplier(GameEngine engine) : EnginePart(engine)
{
    /// <summary>Has the GM answer (what it answers is in the transcript already) and applies its answer, then what it leads to.</summary>
    /// <param name="forced">An answer the engine applies instead of asking the GM (<see cref="ForcedProgress.ForceProgressAsync"/>).</param>
    public async Task GmStepAsync(TurnOutputs outputs, GmCall call, CancellationToken cancellationToken, GmResponse? forced = null)
    {
        var warnings = new List<GameOutput>();
        var response = forced ?? await Dialogue.AskGmAsync(warnings, call, narrationOnly: false, cancellationToken);
        Keeper.ApplyOpening(response, call.Opening, outputs);
        Town.TakeTownPick(response);
        // "Out of the frame": a scene written for where the player goes (or none, and the character stays).
        response = await Detours.GenerateSceneIfAskedAsync(response, warnings, cancellationToken);
        Inputs.Take(response);

        // A planned fight or check named by the GM: the engine starts the fight or requests the roll itself (unless the GM
        // emitted an action of that kind).
        // When the character moves to another scene, the current scene's checks and fights no longer apply.
        List<GmAction> planned = [];
        if (Adventure is not null && AdventureActions.Resolve(response.Scene, Adventure, Session.Adventure!) is { Next: null, End: false })
        {
            // A planned check named along with a planned fight comes first: the fight breaks out only if the check fails.
            var progress = Session.Adventure!;
            if (AdventureActions.PlannedRoll(response.Check, Adventure, progress, Catalog.Actions, Language, out var checkKey).Roll is { } roll)
            {
                // The GM's own roll of that kind gives way to the planned one (its DC, its planned outcome), and the check is
                // used either way: otherwise a failed check is simply asked again.
                response = response with { Actions = [.. response.Actions.Where(a => a.Type != roll.Type)] };
                planned.Add(roll);
                AdventureActions.UseCheck(Adventure, progress, checkKey!);
            }
            else if (AdventureActions.PlannedFight(response.Fight, Adventure, progress, Rules, Language, out var fightKey, Session.World).Actions is { } fight
                && response.Actions.All(a => fight.All(f => f.Type != a.Type)))
            {
                planned.AddRange(fight);
                progress.Used.Add(fightKey!);
            }
        }
        // A fight the GM starts against the creature of a hostile NPC who is here: that foe is the NPC.
        response = response with { Actions = NameFoes(response.Actions) };
        // The answer's outputs are gathered first: the narration is kept only if the answer requests no roll and starts no
        // encounter (see below), and it must come before the action notes.
        var answerOutputs = new TurnOutputs(null);
        int pendingBefore = Session.PendingRolls.Count;
        int logIndex = Session.Log.Count;
        int transcriptIndex = Scene.Transcript.Count;

        var reports = new List<string>();
        var encounter = new List<(GmAction Action, LocalizedText Description)>();
        bool needsFollowUp = false;
        // Whether a rule-system action changed something (money, items, XP…) in this answer, and what.
        bool systemApplied = false;
        var systemNotes = new List<string>();
        GmAction? end = null;
        // Validated by AskGmAsync; an invalid title kept by the fallback leaves the character in the current scene.
        var change = Adventure is null ? null : AdventureActions.Resolve(response.Scene, Adventure, Session.Adventure!);
        var next = change?.Next;
        // The system's decision fields (e.g. a rest): their action is applied unless the answer has one of that type, or an
        // earlier answer to the same player input already gave that value (the GM repeats it when narrating the roll results).
        var earlier = Reader.AnswersSincePlayerInput();
        var decided = Catalog.Decisions
            .Where(d => !earlier.Any(e => e.Decision(d.Name) is { } value && d.Find(value) is { Action: not null } choice
                && WorldState.SameName(choice.Value, response.Decision(d.Name) ?? "")))
            .Select(d => d.Find(response.Decision(d.Name))?.Action)
            .OfType<GmAction>()
            .Where(action => response.Actions.All(a => a.Type != action.Type) && !Trading.ServiceEffectTypes(response).Contains(action.Type))
            .ToList();
        // Before the dice: an answer that triggers a planned check or fight, or emits an action of a kind the adventure uses
        // for them (a roll, a fight), does not apply its other rule-system actions: models apply the outcome (rewards, items
        // spent) before the result. The GM is told to apply them once the result is known.
        bool beforeDice = planned.Count > 0 || response.Actions.Any(a => Director.PlannedTypes.Contains(a.Type));
        var deferred = beforeDice
            ? response.Actions.Where(a => !WorldActions.Types.Contains(a.Type) && !Director.PlannedTypes.Contains(a.Type)
                && Catalog.Actions.FirstOrDefault(d => d.Type == a.Type) is not { Declared: true }).ToList()
            : [];
        if (deferred.Count > 0)
        {
            var types = string.Join(", ", deferred.Select(a => a.Type));
            reports.Add(Language.Pick(
                $"Actions non appliquées car données avant le résultat du jet ou du combat : {types}. Applique-les après, seulement si l'issue les justifie.",
                $"Actions not applied because given before the result of the roll or fight: {types}. Apply them afterwards, only if the outcome warrants them."));
            Log(new ActionRejected(types, new("Actions données avant le résultat : ignorées.", "Actions given before the result: ignored.")));
        }
        // Actions only planned rewards may grant during this adventure (a fallback answer may still hold them).
        var forbidden = response.Actions.Where(a => Catalog.PlannedOnly(a.Type)).ToList();
        if (forbidden.Count > 0)
        {
            var types = string.Join(", ", forbidden.Select(a => a.Type).Distinct());
            Log(new ActionRejected(types, new("Hors des récompenses prévues de l'aventure : ignorées.", "Outside the adventure's planned rewards: ignored.")));
        }
        // The planned rewards the GM named (current scene, before any scene change): their actions come after the answer's own,
        // so that an item put down by the answer counts. Named before the dice, they wait like the other rewards.
        var rewards = Adventure is null ? []
            : AdventureActions.PlannedRewards(response.Rewards, Adventure, Session.Adventure!, Catalog.Actions, Language, Session.World, response.Actions, Director.Concluding).Rewards;
        if (beforeDice && rewards.Count > 0)
        {
            var labels = string.Join(", ", rewards.Select(r => Language.Pick($"« {r.Reward.Label[Language]} »", $"\"{r.Reward.Label[Language]}\"")));
            reports.Add(Language.Pick(
                $"Récompenses prévues non données car nommées avant le résultat du jet ou du combat : {labels}. Nomme-les dans « rewards » après, seulement si l'issue les justifie.",
                $"Planned rewards not given because named before the result of the roll or fight: {labels}. Name them in \"rewards\" afterwards, only if the outcome warrants them."));
            rewards = [];
        }
        foreach (var reward in rewards)
        {
            Session.Adventure!.Used.Add(reward.Key);
            Session.Adventure.Rewarded.Add(reward.Key);
        }
        IReadOnlyList<GmAction> answerActions = [.. response.Actions.Except(deferred).Except(forbidden), .. decided, .. rewards.SelectMany(r => r.Grants), .. planned];
        // A recruit's price paid by the GM in the answer that hires them: the engine takes it with recruit_companion.
        if (Recruits.HirePayments(answerActions) is { Count: > 0 } hirePayments)
        {
            answerActions = [.. answerActions.Where(a => !hirePayments.Any(p => ReferenceEquals(p, a)))];
            var types = string.Join(", ", hirePayments.Select(a => a.Type).Distinct());
            reports.Add(Language.Pick(
                $"{types} non appliqué : le moteur prend lui-même le prix de l'embauche avec recruit_companion.",
                $"{types} not applied: the engine takes the hire's price itself with recruit_companion."));
            Log(new ActionRejected(types, new("Prix de l'embauche, pris par le moteur avec recruit_companion : ignoré.", "The hire's price, taken by the engine with recruit_companion: ignored.")));
        }
        // A service bought (a night at the inn) brings its effect (the rest), given once the service is paid.
        (answerActions, var servicePaidBy) = Trading.WithServiceEffects(Trading.PaidOnce(answerActions));
        var paidServices = new HashSet<GmAction>(ReferenceEqualityComparer.Instance);
        // Closing the adventure's quest in its final scene, once the player has acted there (not when presenting it), concludes
        // the adventure, even when the "scene" field forgot it.
        bool questClosed = Adventure?.Quest is { } adventureQuest && Session.Adventure is { Completed: false } current
            && Adventure.FindScene(current.SceneId)!.IsFinal && Scene.Transcript.Any(e => e.Role == TranscriptRole.Player)
            && answerActions.Any(a => WorldActions.ClosesQuest(a, adventureQuest.Title[Language]));
        // Items the answer's actions gave the character (the rules' item action takes them from the place).
        var gainedItems = new List<ItemCount>();
        foreach (var action in answerActions)
        {
            if (servicePaidBy.TryGetValue(action, out var purchase) && !paidServices.Contains(purchase))
                continue;
            // Taking an item the answer already gave (give_item then pick_up_item, both for "I pick up the sling"): already done.
            if (action.Type == WorldActions.PickUpItem && action.GetText("item") is { } taken && Session.World.CurrentLocation?.FindItem(taken) is null
                && gainedItems.Any(g => Languages.All.Any(l => WorldState.SameName(g.Name[l], taken))))
                continue;
            if (action.Type is WorldActions.EndScene or WorldActions.EndChapter)
            {
                // A chapter end wins over a scene end in the same answer.
                if (end is null || action.Type == WorldActions.EndChapter)
                    end = action;
                continue;
            }
            // Moving to a scene with a place of its own: the GM sets that place when presenting the scene; a place named in
            // the leaving answer would only duplicate it under another name.
            if (action.Type is WorldActions.ChangeLocation or WorldActions.Travel && next?.Location is not null)
                continue;

            // A journey is planned from the known way before the character moves along it.
            var journey = action.Type == WorldActions.Travel ? Journeys.PlanJourney(action) : action.Type == WorldActions.ChangeLocation ? Journeys.PlanLeap(action) : null;
            // What the way holds is drawn before setting out: an encounter stops the journey at its stage.
            var onTheWay = journey is null || journey.Elapsed == 0 ? [] : PartyRules.TravelEvents(journey, Random);
            // A party that lost its way takes longer on that stage.
            foreach (var lost in onTheWay.Where(e => e.Delay > 0))
                journey = journey!.Delayed(lost.Stage, lost.Delay);
            var ambush = onTheWay.FirstOrDefault(e => e.Halts);
            string? destination = null;
            var travelled = action;
            if (journey is not null && ambush is not null && ambush.Stage < journey.Stages.Count - 1)
            {
                destination = journey.Stages[^1].Place;
                journey = journey.Until(ambush.Stage);
                travelled = WorldActions.TravelTo(action, journey.Stages[^1].Place);
            }
            var result = Catalog.Apply(travelled);
            if (action.Type == EngineActions.BuyService && result is GmActionApplied)
                paidServices.Add(action);
            if (result is GmActionApplied { ItemsGained.Count: > 0 } gained)
            {
                WorldActions.ItemsGained(Session.World, gained.ItemsGained, Language);
                gainedItems.AddRange(gained.ItemsGained);
            }
            if (result is GmActionApplied { Summons: { } summoned })
                Engine.Summon(summoned);
            if (action.Type is WorldActions.ChangeLocation or WorldActions.Travel or WorldActions.UpdateLocation
                && Perceive() is { } notice && notice != LocalizedText.Empty)
            {
                answerOutputs.Add(new GameOutput(GameOutputKind.Note, notice));
                reports.Add(notice[Language]);
            }

            switch (result)
            {
                case GmActionApplied applied when applied.Note == LocalizedText.Empty:
                    break;
                case GmActionApplied applied:
                    answerOutputs.Add(new GameOutput(GameOutputKind.Note, applied.Note));
                    reports.Add((applied.GmReport ?? applied.Note)[Language]);
                    needsFollowUp |= applied.NeedsFollowUp;
                    if (!WorldActions.Types.Contains(action.Type))
                    {
                        systemApplied = true;
                        systemNotes.Add(applied.Note[Language]);
                    }
                    Log(new ActionApplied(action.Type, applied.Note) { Action = action });
                    int minutes = applied.UntilMorning ? GameTime.NightMinutes(Session.Story.Time, applied.Elapsed) : applied.Elapsed;
                    if (minutes > 0 && Clock.PassTime(minutes) is { } ended && ended != LocalizedText.Empty)
                    {
                        answerOutputs.Add(new GameOutput(GameOutputKind.Note, ended));
                        reports.Add(ended[Language]);
                    }
                    if (applied.UntilMorning)
                    {
                        var woken = GameTime.Describe(Session.Story.Time);
                        var waking = LocalizedText.Create(l => l.Pick($"Réveil : {woken[l]}.", $"Waking: {woken[l]}."));
                        answerOutputs.Add(new GameOutput(GameOutputKind.Note, waking));
                        reports.Add(waking[Language]);
                    }
                    if (journey is not null)
                    {
                        foreach (var line in Journeys.Travel(journey).Concat(Journeys.TravelEvents(journey, onTheWay, destination)))
                        {
                            answerOutputs.Add(new GameOutput(GameOutputKind.Note, line));
                            reports.Add(line[Language]);
                        }
                        // The fight of the way: started like one the GM starts, the system's actions already fit the party.
                        foreach (var foes in ambush?.Encounter ?? [])
                            if (Character.Apply(foes) is GmEncounterRequired required)
                                encounter.Add((foes, required.Description));
                    }
                    break;
                case GmRollRequired roll:
                    Session.PendingRolls.Add(new PendingRoll(action, roll.Description));
                    Log(new RollRequested(action.Type, roll.Description));
                    break;
                case GmEncounterRequired required:
                    encounter.Add((action, required.Description));
                    break;
                case GmActionRejected rejected:
                    answerOutputs.Add(new GameOutput(GameOutputKind.Warning, rejected.Reason));
                    reports.Add(Language.Pick($"Action {action.Type} refusée : ", $"Action {action.Type} rejected: ") + rejected.Reason[Language]);
                    Log(new ActionRejected(action.Type, rejected.Reason));
                    break;
            }
        }
        Sync();

        // Small models narrate the outcome before the dice: when the answer requests a roll or starts an encounter (planned
        // or emitted by the GM), its narration is dropped and the GM narrates once the dice have spoken.
        bool startsEncounter = encounter.Count > 0 && Encounter is null;
        if ((planned.Count > 0 || startsEncounter || Session.PendingRolls.Count > pendingBefore) && response.Narration.Length > 0)
        {
            Observer?.NarrationDiscarded();
            response = response with { Narration = "" };
        }
        Scene.Transcript.Insert(transcriptIndex, new TranscriptEntry(TranscriptRole.GameMaster, response.ToJson()));
        if (response.Narration.Length > 0)
        {
            outputs.Add(new GameOutput(GameOutputKind.Narration, LocalizedText.Invariant(response.Narration)));
            Session.Log.Insert(logIndex, new GmNarrated(response.Narration) { Turn = Session.Turn });
        }
        outputs.AddRange(warnings);
        outputs.AddRange(answerOutputs);
        LearnNames(outputs, [response.Narration, .. response.Actions.Where(a => a.Type == WorldActions.NpcTold).Select(a => a.GetText("info")).OfType<string>()]);

        if (reports.Count > 0)
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, GmPrompts.Results(Language, reports)));

        // An encounter starts once the whole answer is applied; rolls and scene ends of the same answer are dropped.
        if (startsEncounter)
        {
            var declaredReports = new List<string>();
            foreach (var pending in Session.PendingRolls)
            {
                // What the character does as declared (a potion drunk before the fight breaks out) still happens: rolled now.
                if (Catalog.Actions.FirstOrDefault(d => d.Type == pending.Action.Type) is { Declared: true })
                {
                    var companion = Party.ActorOf(pending.Action).Member is { IsHero: false } member ? member : null;
                    var resolution = Done(companion, (companion?.Character ?? Character).Roll(pending.Action, Random));
                    outputs.Add(new GameOutput(GameOutputKind.Roll, resolution.Detail));
                    declaredReports.Add(resolution.GmReport[Language]);
                    Log(new RollResolved(pending.Action.Type, resolution.Detail, resolution.Success) { Action = pending.Action });
                    continue;
                }
                var reason = new LocalizedText($"Jet annulé par le combat : {pending.Description.French}", $"Roll cancelled by the fight: {pending.Description.English}");
                outputs.Add(new GameOutput(GameOutputKind.Warning, reason));
                Log(new ActionRejected(pending.Action.Type, reason));
            }
            Session.PendingRolls.Clear();
            if (declaredReports.Count > 0)
            {
                Sync();
                Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, GmPrompts.Results(Language, declaredReports)));
            }

            var descriptions = encounter.Select(e => e.Description).ToList();
            outputs.AddRange(descriptions.Select(d => new GameOutput(GameOutputKind.Note, d)));
            // Just after a lost fight, in the same scene and place, the foes left standing come back.
            var survivors = Session.LostEncounter is { } lost && lost.Chapter == Session.Story.CurrentChapter.Number
                && lost.Scene == Scene.Number && lost.LocationId == Session.World.CurrentLocationId ? lost.Survivors : (JsonElement?)null;
            Session.LostEncounter = null;
            var started = Engine.Encounter = PartyRules.StartEncounter(encounter.Select(e => e.Action).ToList(), Random, survivors);
            // Where a planned check left the character, and whom it surprised, only hold for the fight that follows it.
            if (Session.Adventure is not null)
            {
                Session.Adventure.FightDistance = null;
                Session.Adventure.FightSurprise = null;
            }
            var lines = started.TakeNewLines();
            outputs.AddRange(lines.Select(line => new GameOutput(GameOutputKind.Encounter, line.Text)));
            Log(new EncounterStarted(descriptions, [.. lines.Select(line => line.Text)]));
            await Fights.EncounterStartedAsync(outputs, lines, cancellationToken);
            return;
        }

        // Rolls are resolved in the current scene; a scene end requested along with them is dropped, and an adventure
        // scene change waits for the result (applied after the GM narrates it, unless a fight breaks out).
        if (Session.PendingRolls.Count > 0)
        {
            if (next is not null)
                Session.Adventure!.PendingScene = next.Id;
            return;
        }

        if (needsFollowUp && call.FollowUp < Options.MaxFollowUps)
        {
            await GmStepAsync(outputs, new GmCall(FollowUp: call.FollowUp + 1), cancellationToken);
            return;
        }

        if (next is not null)
        {
            await Director.NextAdventureSceneAsync(outputs, next, end, call.FollowUp, cancellationToken, systemNotes);
            return;
        }

        if (change is { End: true } || questClosed && end is null)
        {
            await Director.ConcludeAdventureAsync(outputs, call.FollowUp, rewardsGiven: systemApplied, cancellationToken);
            return;
        }

        if (end is not null)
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
            Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, carryOver));
        }
    }

    /// <summary>
    /// The GM's fights against the creature of a hostile, living NPC who is here (a world NPC at the current place, or an
    /// NPC foe of the current adventure scene), when no other such NPC has that creature: one foe of the fight is that NPC
    /// (<see cref="IGameRules.NameFoe"/>), so that the fight shows it and its death is recorded.
    /// </summary>
    private IReadOnlyList<GmAction> NameFoes(IReadOnlyList<GmAction> actions)
    {
        if (actions.Count == 0)
            return actions;
        var candidates = HostileNpcsHere().GroupBy(c => c.Creature).Where(g => g.Count() == 1).Select(g => g.Single()).ToList();
        if (candidates.Count == 0)
            return actions;
        var named = new HashSet<string>();
        var result = new List<GmAction>();
        foreach (var action in actions)
        {
            var match = candidates.Where(c => !named.Contains(c.Name))
                .Select(c => (c.Name, Actions: Rules.NameFoe(action, c.Creature, c.Name)))
                .FirstOrDefault(m => m.Actions is not null);
            if (match.Actions is null)
            {
                result.Add(action);
                continue;
            }
            named.Add(match.Name);
            result.AddRange(match.Actions);
        }
        return result;
    }

    /// <summary>Hostile living NPCs with a creature of the rule system who are here (see <see cref="NameFoes"/>).</summary>
    private IEnumerable<(string Creature, string Name)> HostileNpcsHere()
    {
        var world = Session.World;
        static bool Hostile(Npc npc) => npc.Status == NpcStatus.Alive && !npc.Following && npc.Attitude == NpcAttitude.Hostile;
        var found = world.Npcs.Where(n => n.Creature is not null && n.LocationId == world.CurrentLocationId && world.CurrentLocationId is not null && Hostile(n))
            .Select(n => (Creature: n.Creature!, n.Name)).ToList();
        if (Adventure is not null && Session.Adventure is { } progress && Adventure.FindScene(progress.SceneId) is { } scene)
        {
            foreach (var foe in scene.Encounters.SelectMany(e => e.Foes).Where(f => f.Npc is not null))
            {
                var source = Adventure.FindNpc(foe.Npc!);
                if (source is null)
                    continue;
                var name = source.Name[Language];
                var state = world.Npcs.FirstOrDefault(n => n.SourceId == source.Id) ?? world.FindNpc(name);
                bool hostile = state is null ? source.Attitude == NpcAttitude.Hostile : Hostile(state);
                if (hostile && !found.Any(f => WorldState.SameName(f.Name, state?.Name ?? name)))
                    found.Add((foe.Creature, state?.Name ?? name));
            }
        }
        return found;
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
        outputs.Add(new GameOutput(GameOutputKind.Note, note));
        Log(new ActionApplied(EngineActions.Glossary, note));
    }
}
