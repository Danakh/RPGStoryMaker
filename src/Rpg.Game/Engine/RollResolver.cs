using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Localization;
using static Rpg.Game.Engine.MemberNotes;

namespace Rpg.Game.Engine;

/// <summary>
/// The rolls the GM asked for, once the player confirms them: resolved with the game's dice, with what the adventure planned for
/// a success or a failure, then narrated by the GM.
/// </summary>
internal sealed class RollResolver(GameEngine engine) : EnginePart(engine)
{
    /// <summary>While the GM narrates roll results: the scene change it asked for along with the rolls, applied afterwards.</summary>
    public AdventureScene? PendingScene { get; private set; }

    /// <summary>Rolls every pending roll (the player confirmed), then the GM narrates the outcome.</summary>
    public async Task<TurnOutcome> RollAsync(CancellationToken cancellationToken = default)
    {
        if (Session.PendingRolls.Count == 0)
            throw new InvalidOperationException("No pending roll.");
        Fate.ThrowIfOver();

        var outputs = new TurnOutputs(Observer);
        // Rolls resolved before one was held for the player's choice come first.
        var reports = new List<string>(Session.HeldReports);
        Session.HeldReports.Clear();
        var sceneId = Session.Adventure?.SceneId;
        var pendingScene = Session.Adventure?.PendingScene is { } id ? Adventure?.FindScene(id) : null;
        if (Session.Adventure is not null)
            Session.Adventure.PendingScene = null;
        PendingScene = pendingScene;
        // What the successful planned checks establish, kept by the engine if the GM's answer records nothing.
        var established = new List<string>();
        for (int index = 0; index < Session.PendingRolls.Count; index++)
        {
            var pending = Session.PendingRolls[index];
            var companion = Party.ActorOf(pending.Action).Member is { IsHero: false } member ? member : null;
            var resolution = Done(companion, (companion?.Character ?? Character).Roll(pending.Action, Random));
            outputs.Add(new GameOutput(GameOutputKind.Roll, resolution.Detail));
            // The player decides first (a reroll): the roll stays pending, those resolved before it wait with it.
            if (resolution.Held)
            {
                Session.PendingRolls.RemoveRange(0, index);
                Session.HeldReports.AddRange(reports);
                if (Session.Adventure is not null)
                    Session.Adventure.PendingScene = pendingScene?.Id;
                PendingScene = null;
                Sync();
                return Engine.Finish(outputs);
            }
            reports.Add(resolution.GmReport[Language]);
            if (pending.Bargain is { } bargain && Quests.SettleBargain(bargain, resolution.Success == true) is { } settled)
            {
                outputs.Note(settled);
                reports.Add(settled[Language]);
                Log(new ActionApplied(EngineActions.NegotiateReward, settled));
            }
            if (resolution.Elapsed > 0 && Clock.PassTime(resolution.Elapsed) is { } ended && ended != LocalizedText.Empty)
            {
                outputs.Note(ended);
                reports.Add(ended[Language]);
            }
            if (Adventure is not null
                && AdventureActions.PlannedOutcome(Adventure, Session.Adventure!, pending.Action.GetText("reason"), resolution.Success, Language) is { } outcome)
                reports.Add(outcome);
            if (Adventure is not null && resolution.Success == false)
            {
                var consequences = AdventureActions.FailureActions(Adventure, Session.Adventure!, pending.Action.GetText("reason"), Language);
                // A group check failed: what follows befalls every member.
                foreach (var victim in Party.ByGroup(pending.Action) ? Party.Living.ToList() : [companion ?? Party.Hero])
                    ApplyFailureActions(consequences, victim.Character, victim, outputs, reports);
            }
            if (Adventure is not null && resolution.Success == true
                && AdventureActions.SuccessFact(Adventure, Session.Adventure!, pending.Action.GetText("reason"), Language) is { } fact)
                established.Add(fact);
            if (Adventure is not null && resolution.Success == true
                && AdventureActions.Reveals(Adventure, Session.Adventure!, pending.Action.GetText("reason")) is { Count: > 0 } ids
                && Session.World.Locations.SelectMany(p => p.Items.Where(i => i.Hidden && i.Id is not null && ids.Contains(i.Id)).Select(i => (Place: p, Item: i))).ToList() is { Count: > 0 } revealed)
            {
                reports.Add(Director.Reveal(revealed, Language.Pick(
                    "Le test réussi fait découvrir : {0}. Décris cette trouvaille ; le personnage ne l'a pas encore en main (pick_up_item quand le joueur la prend).",
                    "The successful check finds: {0}. Describe this find; the character does not hold it yet (pick_up_item when the player takes it).")));
                outputs.Note(AdventureDirector.FoundNote(revealed));
            }
            Log(new RollResolved(pending.Action.Type, resolution.Detail, resolution.Success) { Action = pending.Action });
            if (resolution.Success == false)
                Forces.Show(Threats.AdvanceThreats(0, failure: true), outputs);
        }
        Session.PendingRolls.Clear();
        Sync();
        // A danger outside a fight (a trap, a fall) killed the character: the GM narrates the epilogue.
        Fate.SpareHero(outputs);
        if (IsOver)
        {
            await Fate.NarrateDeathAsync(outputs, string.Join("\n", reports), cancellationToken);
            return Engine.Finish(outputs);
        }

        // What the player had announced, from the latest answer that listed it.
        var intents = Reader.AnswersSincePlayerInput().FirstOrDefault(a => a.Intents is { Count: > 0 })?.Intents;
        var done = Session.Log.SinceInput().OfType<ActionApplied>().Where(e => e.Action is not null && e.Note[Language].Length > 0).Select(e => e.Note[Language]).ToList();
        TellGm(GmPrompts.RollResults(Language, reports, intents, done));
        try
        {
            await Applier.GmStepAsync(outputs, new GmCall(), cancellationToken);
        }
        finally
        {
            PendingScene = null;
        }
        KeepEstablished(established, outputs);
        if (await Fate.DiedByActionAsync(outputs, cancellationToken))
            return Engine.Finish(outputs);
        // The scene change the GM asked for along with the rolls, if the GM did not move or start a fight since.
        if (pendingScene is not null && Session.Adventure!.SceneId == sceneId && Director.IsOpen(pendingScene) && Encounter is null && Session.PendingRolls.Count == 0 && !IsOver)
            await Director.NextAdventureSceneAsync(outputs, pendingScene, null, 0, cancellationToken);
        await Director.ContinueCampaignAsync(outputs, cancellationToken);
        return Engine.Finish(outputs);
    }

    /// <summary>
    /// The planned outcomes of successful checks, recorded as facts when nothing the GM did since the roll keeps a trace of
    /// them: the spirit of the haunted house was laid to rest and nothing said so afterwards, neither to the player nor to the GM.
    /// </summary>
    private void KeepEstablished(IReadOnlyList<string> facts, TurnOutputs outputs)
    {
        if (facts.Count == 0 || Session.Log.Since(e => e is RollResolved).OfType<ActionApplied>().Any(e => KeepsTrace(e.Action)))
            return;
        foreach (var fact in facts)
        {
            var about = string.Join(", ", Session.World.Npcs.Where(n => fact.Contains(n.Name, StringComparison.OrdinalIgnoreCase)).Select(n => n.Name));
            var action = GmAction.Create(WorldActions.RecordFact, new { fact, about });
            if (Catalog.Apply(action) is not GmActionApplied applied || applied.Note == LocalizedText.Empty)
                continue;
            outputs.Note(applied.Note);
            Log(new ActionApplied(action.Type, applied.Note) { Action = action });
        }

        static bool KeepsTrace(GmAction? action) => action?.Type is WorldActions.RecordFact or WorldActions.NpcTold or WorldActions.NpcLearns or WorldActions.UpdateLocation
            || action?.Type is WorldActions.UpdateNpc or WorldActions.UpdateQuest && action.GetText("note") is not null;
    }

    /// <summary>
    /// The consequences of a failed planned check (<see cref="AdventureCheck.OnFailure"/>) on whoever rolled it: applied at
    /// once, their own dice rolled right away (the player already confirmed the roll).
    /// </summary>
    private void ApplyFailureActions(IReadOnlyList<GmAction> actions, IPlayerCharacter target, PartyMember? companion, TurnOutputs outputs, List<string> reports)
    {
        foreach (var action in actions)
        {
            if (target.IsDead)
                return;
            switch (target.Apply(action))
            {
                case GmRollRequired:
                {
                    var resolution = target.Roll(action, Random);
                    outputs.Add(new GameOutput(GameOutputKind.Roll, Done(companion, resolution.Detail)));
                    reports.Add(Done(companion, resolution.GmReport)[Language]);
                    Log(new RollResolved(action.Type, resolution.Detail, resolution.Success) { Action = action });
                    break;
                }
                case GmActionApplied applied:
                    if (applied.Note[Language].Length > 0)
                        outputs.Note(Done(companion, applied.Note));
                    reports.Add(Done(companion, applied.GmReport ?? applied.Note)[Language]);
                    Log(new ActionApplied(action.Type, applied.Note) { Action = action });
                    break;
                case GmActionRejected rejected:
                    Log(new ActionRejected(action.Type, rejected.Reason));
                    break;
            }
        }
    }
}
