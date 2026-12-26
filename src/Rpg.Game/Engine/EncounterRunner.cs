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
/// Encounters (fights): how one starts and who the foes are, the player's commands, the decisive moments narrated by the GM, the
/// end and its consequences.
/// </summary>
internal sealed class EncounterRunner(GameEngine engine) : EnginePart(engine)
{
    /// <summary>The map written for the planned fight the answer being applied starts; null: the place's.</summary>
    public Settings.TacticalMapDefinition? PlannedMap { get; set; }

    /// <summary>
    /// A command of the player during an encounter, resolved by the rule system without the GM.
    /// When the encounter ends, its report is sent to the GM, who narrates the outcome.
    /// Invalid commands give a warning and change nothing.
    /// </summary>
    public async Task<TurnOutcome> ActAsync(string command, CancellationToken cancellationToken = default)
    {
        if (Encounter is null)
            throw new InvalidOperationException("No encounter in progress.");
        if (string.IsNullOrWhiteSpace(command))
            throw new ArgumentException("The command is empty.", nameof(command));

        var outputs = new TurnOutputs(Observer);
        command = command.Trim();
        try
        {
            if (!Encounter.Act(command))
            {
                outputs.Note(Encounter.Help);
                return Engine.Finish(outputs);
            }
        }
        catch (LocalizedException ex)
        {
            outputs.Warn(ex.Text);
            return Engine.Finish(outputs);
        }

        Session.Turn++;
        var lines = Encounter.TakeNewLines();
        outputs.AddRange(lines.Select(line => new GameOutput(GameOutputKind.Encounter, line.Text)));
        Log(new EncounterActed(command, [.. lines.Select(line => line.Text)]));
        await AfterEncounterLinesAsync(outputs, lines, cancellationToken);
        await Director.ContinueCampaignAsync(outputs, cancellationToken);
        return Engine.Finish(outputs);
    }

    /// <summary>
    /// The most recent lines of the fight shown to the GM when it ends; a long fight keeps its last ones (the decisive blows
    /// are at its end).
    /// </summary>
    private const int MaxCourseLines = 40;

    /// <summary>
    /// The fights an answer of the GM asks for start, once the whole answer is applied; the rolls it asked along with them are
    /// dropped, but for what the character does as declared (a potion drunk before the fight breaks out): rolled now.
    /// </summary>
    public async Task StartAsync(TurnOutputs outputs, IReadOnlyList<(GmAction Action, LocalizedText Description)> fights, CancellationToken cancellationToken)
    {
        var declared = new List<string>();
        foreach (var pending in Session.PendingRolls)
        {
            if (Catalog.Find(pending.Action.Type) is { Declared: true })
            {
                var companion = Party.ActorOf(pending.Action).Member is { IsHero: false } member ? member : null;
                var resolution = Done(companion, (companion?.Character ?? Character).Roll(pending.Action, Random));
                outputs.Add(new GameOutput(GameOutputKind.Roll, resolution.Detail));
                declared.Add(resolution.GmReport[Language]);
                Log(new RollResolved(pending.Action.Type, resolution.Detail, resolution.Success) { Action = pending.Action });
                continue;
            }
            var reason = new LocalizedText($"Jet annulé par le combat : {pending.Description.French}", $"Roll cancelled by the fight: {pending.Description.English}");
            outputs.Warn(reason);
            Log(new ActionRejected(pending.Action.Type, reason));
        }
        Session.PendingRolls.Clear();
        if (declared.Count > 0)
        {
            Sync();
            TellGm(GmPrompts.Results(Language, declared));
        }

        var descriptions = fights.Select(f => f.Description).ToList();
        foreach (var description in descriptions)
            outputs.Note(description);
        // Just after a lost fight, in the same scene and place, the foes left standing come back.
        var survivors = Session.LostEncounter is { } lost && lost.Chapter == Session.Story.CurrentChapter.Number
            && lost.Scene == Scene.Number && lost.LocationId == Session.World.CurrentLocationId ? lost.Survivors : (JsonElement?)null;
        Session.LostEncounter = null;
        PartyRules.LayOut(PlannedMap ?? MapOf(Session.World.CurrentLocation)
            ?? await Engine.Battlefields.MapOfAsync(outputs, Session.World.CurrentLocation, descriptions, cancellationToken));
        PlannedMap = null;
        var started = Engine.Encounter = PartyRules.StartEncounter(fights.Select(f => f.Action).ToList(), Random, survivors);
        // Where a planned check left the character, and whom it surprised, only hold for the fight that follows it.
        if (Session.Adventure is not null)
        {
            Session.Adventure.FightDistance = null;
            Session.Adventure.FightSurprise = null;
        }
        var lines = started.TakeNewLines();
        outputs.AddRange(lines.Select(line => new GameOutput(GameOutputKind.Encounter, line.Text)));
        Log(new EncounterStarted(descriptions, [.. lines.Select(line => line.Text)]));

        // The GM tells what happens up to the player's first turn (who is faster, what the foes acting first do), when
        // encounter narration is enabled; else, or when it is already over, as after any command.
        if (started.IsOver || !Options.NarrateEncounterHighlights)
        {
            await AfterEncounterLinesAsync(outputs, lines, cancellationToken);
            return;
        }
        Sync();
        Observer?.EncounterUpdated(started, Character);
        await Dialogue.NarrateOnlyAsync(outputs, GmPrompts.EncounterOpening(Language, lines.Select(line => line.Text[Language])), GmTurnKind.Fight, cancellationToken);
    }

    /// <summary>The map the content draws for a place, whoever fights there.</summary>
    private Settings.TacticalMapDefinition? MapOf(Location? place) => place?.SourceId is not { } id ? null
        : (Session.Setting?.Resolve() ?? (Session.Adventure is { } progress ? Engine.WorldOf(progress.AdventureId) : null))?.FindLocation(id)?.Map;

    /// <summary>The engine's lines of the encounter in progress (from its start), the last <see cref="MaxCourseLines"/> of them.</summary>
    private (IReadOnlyList<string> Lines, int Omitted) EncounterCourse()
    {
        int start = Session.Log.FindLastIndex(e => e is EncounterStarted);
        if (start < 0)
            return ([], 0);
        var lines = Session.Log.Skip(start).SelectMany(e => e switch
        {
            EncounterStarted started => started.Lines,
            EncounterActed acted => acted.Lines,
            _ => [],
        }).Select(line => line[Language]).ToList();
        int omitted = Math.Max(0, lines.Count - MaxCourseLines);
        return (lines.Skip(omitted).ToList(), omitted);
    }

    /// <summary>Ends the encounter when it is over, else has the GM narrate its decisive moments (if enabled).</summary>
    private async Task AfterEncounterLinesAsync(TurnOutputs outputs, IReadOnlyList<EncounterLine> lines, CancellationToken cancellationToken)
    {
        var highlights = lines.Where(line => line.Highlight is not null).Select(line => line.Highlight![Language]).ToList();
        if (Encounter!.IsOver)
        {
            await EndEncounterAsync(outputs, Options.NarrateEncounterHighlights ? highlights : [], cancellationToken);
            return;
        }
        Sync();
        if (Options.NarrateEncounterHighlights && highlights.Count > 0)
        {
            Observer?.EncounterUpdated(Encounter, Character);
            await NarrateHighlightsAsync(outputs, highlights, cancellationToken);
        }
    }

    /// <summary>A short narration of decisive moments, without actions: the encounter goes on.</summary>
    private Task NarrateHighlightsAsync(TurnOutputs outputs, IReadOnlyList<string> highlights, CancellationToken cancellationToken) =>
        Dialogue.NarrateOnlyAsync(outputs, GmPrompts.EncounterHighlights(Language, highlights), GmTurnKind.Fight, cancellationToken);

    private async Task EndEncounterAsync(TurnOutputs outputs, IReadOnlyList<string> highlights, CancellationToken cancellationToken)
    {
        var ended = Encounter!;
        var report = ended.Report;
        RecordDeaths(ended.Defeated);
        foreach (var name in ended.FallenFollowers)
            if (Session.World.FindNpc(name) is { Status: NpcStatus.Alive, Companion: false } fallen)
            {
                fallen.Status = NpcStatus.Dead;
                fallen.Following = false;
                fallen.Light = null;
            }
        foreach (var summoned in ended.Summoned)
            Engine.Summon(summoned);
        var survivors = ended.Survivors;
        var course = EncounterCourse();
        Engine.Encounter = null;
        Log(new EncounterEnded(report));
        Sync();
        // The display shows the fight's last state (the last foe down) while the GM narrates the outcome.
        Observer?.EncounterUpdated(ended, Character);
        Session.LostEncounter = survivors is { } standing && !Character.IsDead
            ? new LostEncounter(Session.Story.CurrentChapter.Number, Scene.Number, Session.World.CurrentLocationId, standing)
            : null;
        Fate.SpareHero(outputs);
        if (IsOver)
        {
            await Fate.NarrateDeathAsync(outputs, report[Language], cancellationToken);
            return;
        }
        var over = GmPrompts.EncounterOver(Language, report[Language], highlights, course.Lines, course.Omitted);
        if (Adventure is not null && Session.Adventure is { Completed: false } progress
            && AdventureActions.FightChoices(Adventure, progress, Rules, Language, Session.World) is null)
            over += AdventureActions.ExitsAfterFights(Adventure, progress, Language);
        TellGm(over);
        await Applier.GmStepAsync(outputs, new GmCall(GmTurnKind.Fight), cancellationToken);
    }

    /// <summary>The NPCs the encounter killed (foes of a planned fight that are NPCs) are dead in the world.</summary>
    private void RecordDeaths(IReadOnlyList<string> names)
    {
        foreach (var name in names)
        {
            var npc = Adventure is not null ? AdventureActions.NpcState(Adventure, Session.World, name) : Session.World.FindNpc(name);
            if (npc is null || npc.Status == NpcStatus.Dead)
                continue;
            npc.Status = NpcStatus.Dead;
            npc.Met = true;
        }
    }

    /// <summary>
    /// The GM's fights against the creature of a hostile, living NPC who is here (a world NPC at the current place, or an
    /// NPC foe of the current adventure scene), when no other such NPC has that creature: one foe of the fight is that NPC
    /// (<see cref="IGameRules.NameFoe"/>), so that the fight shows it and its death is recorded.
    /// </summary>
    public IReadOnlyList<GmAction> NameFoes(IReadOnlyList<GmAction> actions)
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
}
