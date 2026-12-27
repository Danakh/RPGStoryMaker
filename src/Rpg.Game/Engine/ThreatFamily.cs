using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// Threats and reputation (option <see cref="GameOptions.Threats"/>): the factions' goals advance whether the player acts or
/// not — with game time, and a share of a step per failed roll of the character —; each step reached is told to the GM alone
/// (the player learns it in the story). The GM may give a faction a new threat (<see cref="EngineActions.CreateThreat"/>) and move the
/// character's reputation with it (<see cref="EngineActions.FactionReputation"/>, one step per faction and scene, bounded); the faction's NPCs
/// read it. Off, nothing moves and the GM has neither the actions nor the clocks.
/// </summary>
internal sealed class ThreatFamily(GameEngine engine) : ActionFamily(engine)
{
    public override IEnumerable<GmActionDefinition> Definitions()
    {
        if (!Session.Options.Threats || Session.World.Factions.Count == 0)
            yield break;
        var factions = GmSchema.Enum([.. Session.World.Factions.Select(f => f.Name)]);
        yield return new GmActionDefinition(EngineActions.CreateThreat,
            new("Une faction se met à poursuivre un but menaçant (seulement quand l'histoire le révèle, et pour une faction sans menace en cours) : le moteur fait avancer son horloge avec le temps et les échecs du personnage, et te dit chaque étape atteinte.",
                "A faction starts pursuing a threatening goal (only when the story reveals it, and for a faction with no threat under way): the engine advances its clock with time and the character's failures, and tells you each step reached."),
            [
                new("faction", factions, new("la faction", "the faction")),
                new("name", GmSchema.String(), new("le but, en quelques mots", "the goal, in a few words")),
                new("steps", GmSchema.String(), new("2 à 5 étapes dans l'ordre, séparées par « | », la dernière = le but atteint", "2 to 5 steps in order, separated by \"|\", the last = the goal reached")),
                new("days", GmSchema.Integer(1, Threat.MaxDays), new($"jours de jeu par étape (1 à {Threat.MaxDays})", $"game days per step (1 to {Threat.MaxDays})")),
            ]);
        yield return new GmActionDefinition(EngineActions.FactionReputation,
            new("Ce que le personnage vient de faire change sa réputation auprès d'une faction (une fois par faction et par scène) : ses membres le traiteront en conséquence.",
                "What the character just did changes their reputation with a faction (once per faction and scene): its members will treat them accordingly."),
            [
                new("faction", factions, new("la faction", "the faction")),
                new("change", GmSchema.Enum(["+1", "-1"]), new("en mieux (+1) ou en pire (-1)", "better (+1) or worse (-1)")),
                new("reason", GmSchema.String(), new("pourquoi, en une phrase", "why, in one sentence")),
            ]);
    }

    public override string Offer => Session.Options.Threats ? "threats" : "";

    public override LocalizedText? Validate(GmAction action, WorldState world)
    {
        var name = action.GetText("faction") ?? "";
        if (world.Factions.FirstOrDefault(f => WorldState.SameName(f.Name, name)) is not { } faction)
            return LocalizedText.Create(l => l.Pick($"faction inconnue « {name} »", $"unknown faction \"{name}\""));
        if (action.Type == EngineActions.CreateThreat)
        {
            if (faction.Threat is { Running: true } current)
                return LocalizedText.Create(l => l.Pick($"{faction.Name} poursuit déjà : {current.Name}", $"{faction.Name} already pursues: {current.Name}"));
            var steps = Steps(action);
            if (steps.Count is < 2 or > 5)
                return new LocalizedText("« steps » : 2 à 5 étapes séparées par « | »", "\"steps\": 2 to 5 steps separated by \"|\"");
            if (action.GetInt("days") is not (>= 1 and <= Threat.MaxDays))
                return new LocalizedText($"« days » : 1 à {Threat.MaxDays}", $"\"days\": 1 to {Threat.MaxDays}");
            return null;
        }
        int scene = Scene.Number, chapter = Session.Story.CurrentChapter.Number;
        if (Session.Log.OfType<ReputationChanged>().Any(r => r.Faction == faction.Id && r.Chapter == chapter && r.Scene == scene))
            return LocalizedText.Create(l => l.Pick($"la réputation auprès de {faction.Name} a déjà changé dans cette scène", $"the reputation with {faction.Name} already changed in this scene"));
        return action.GetString("change") is "+1" or "-1" ? null : new LocalizedText("« change » : +1 ou -1", "\"change\": +1 or -1");
    }

    private static List<string> Steps(GmAction action) =>
        [.. (action.GetText("steps") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    public override GmActionResult Apply(GmAction action)
    {
        if (Validate(action, Session.World) is { } error)
            return new GmActionRejected(error);
        var faction = Session.World.Factions.First(f => WorldState.SameName(f.Name, action.GetText("faction")!));
        if (action.Type == EngineActions.CreateThreat)
        {
            faction.Threat = new Threat
            {
                Name = action.GetText("name") ?? "",
                Steps = Steps(action),
                MinutesPerStep = action.GetInt("days")!.Value * GameTime.MinutesPerDay,
            };
            Log(new ThreatCreated(faction.Id, faction.Threat.Name, [.. faction.Threat.Steps]));
            // The player does not see the clock: nothing shown.
            return new GmActionApplied(LocalizedText.Empty);
        }
        int change = action.GetString("change") == "+1" ? 1 : -1;
        int reputation = Math.Clamp(faction.Reputation + change, Threat.MinReputation, Threat.MaxReputation);
        if (reputation == faction.Reputation)
            return new GmActionApplied(LocalizedText.Empty);
        faction.Reputation = reputation;
        var note = LocalizedText.Create(l => l.Pick(
            $"Réputation auprès de {faction.Name} : {Threat.ReputationLabel(reputation)[l]} ({action.GetText("reason")}).",
            $"Reputation with {faction.Name}: {Threat.ReputationLabel(reputation)[l]} ({action.GetText("reason")})."));
        Log(new ReputationChanged(faction.Id, reputation, Session.Story.CurrentChapter.Number, Scene.Number, note, change));
        return new GmActionApplied(note);
    }

    /// <summary>
    /// The threats' clocks move on (option on): <paramref name="minutes"/> of game time, or a failed roll's share of a step
    /// (<paramref name="failure"/>), as fast as the standing that drives them says. Returns what the player sees of what the steps
    /// reached changed; the steps themselves are told to the GM alone.
    /// </summary>
    public IReadOnlyList<LocalizedText> AdvanceThreats(long minutes, bool failure = false)
    {
        var notes = new List<LocalizedText>();
        if (!Session.Options.Threats)
            return notes;
        foreach (var faction in Session.World.Factions)
        {
            // One that reached its goal still ends: the GM stops telling of it.
            if (faction.Threat is not { Ended: false } threat || Ends(faction, threat) || threat.Done)
                continue;
            int pace = threat.DrivenBy is { } driver ? Session.World.Standings.FirstOrDefault(s => s.Id == driver)?.Rank ?? 0 : 1;
            threat.Progress += (!failure ? minutes : threat.Failures == 0 ? 0 : threat.MinutesPerStep / threat.Failures) * pace;
            while (threat.Progress >= threat.MinutesPerStep && !threat.Done)
            {
                threat.Progress -= threat.MinutesPerStep;
                notes.AddRange(ReachStep(faction, threat));
            }
            if (threat.Done)
                threat.Progress = 0;
        }
        return notes;
    }

    /// <summary>What puts an end to the threat came true: its clock stops for good, and the GM is told.</summary>
    private bool Ends(Faction faction, Threat threat)
    {
        if (threat.Until.Count == 0 || !Forces.Hold(threat.Until))
            return false;
        threat.Ended = true;
        TellGm(Language.Pick($"{GmPrompts.EngineTag(Language)} Menace (MJ seulement) : {faction.Name} — {threat.Name} : c'est fini, le personnage y a mis un terme.",
            $"{GmPrompts.EngineTag(Language)} Threat (GM only): {faction.Name} — {threat.Name}: it is over, the character put an end to it."));
        return true;
    }

    /// <summary>
    /// The faction's threat gains <paramref name="steps"/> steps, or loses them when negative: the hero set it back. A goal already
    /// reached is not undone. Returns what the player sees.
    /// </summary>
    public IReadOnlyList<LocalizedText> Move(Faction faction, int steps)
    {
        var notes = new List<LocalizedText>();
        if (faction.Threat is not { Ended: false } threat || Ends(faction, threat) || threat.Done)
            return notes;
        for (; steps > 0 && !threat.Done; steps--)
            notes.AddRange(ReachStep(faction, threat));
        if (steps >= 0)
            return notes;
        threat.Reached = Math.Max(0, threat.Reached + steps);
        threat.Progress = 0;
        TellGm(Language.Pick(
            $"{GmPrompts.EngineTag(Language)} Menace (MJ seulement) : {faction.Name} — {threat.Name} recule, étape {threat.Reached}/{threat.Steps.Count}. Le personnage ne l'apprend que s'il peut le voir ou l'entendre dire.",
            $"{GmPrompts.EngineTag(Language)} Threat (GM only): {faction.Name} — {threat.Name} is set back, step {threat.Reached}/{threat.Steps.Count}. The character learns of it only if they can see it or hear of it."));
        return notes;
    }

    /// <summary>The next step of the threat is reached: logged, told to the GM, its effects applied.</summary>
    private IReadOnlyList<LocalizedText> ReachStep(Faction faction, Threat threat)
    {
        var step = threat.Steps[threat.Reached];
        int reached = ++threat.Reached;
        bool over = threat.Done && threat.Repeats;
        Log(new ThreatAdvanced(faction.Id, threat.Name, reached, step));
        var end = over ? Language.Pick(" Puis tout recommence.", " Then it all starts over.") : threat.Done ? Language.Pick(" Le but est atteint.", " The goal is reached.") : "";
        TellGm(Language.Pick(
            $"{GmPrompts.EngineTag(Language)} Menace (MJ seulement) : {faction.Name} — {threat.Name}, étape {reached}/{threat.Steps.Count} atteinte : {step}.{end} Le monde en porte les conséquences ; le personnage ne l'apprend que s'il peut le voir ou l'entendre dire.",
            $"{GmPrompts.EngineTag(Language)} Threat (GM only): {faction.Name} — {threat.Name}, step {reached}/{threat.Steps.Count} reached: {step}.{end} The world bears its consequences; the character learns of it only if they can see it or hear of it."));
        if (over)
            threat.Reached = 0;
        // A step never moves a threat: two of them could drive each other forever.
        var changes = threat.Effects.Where(e => e.Step == reached).ToList();
        return [.. changes.Select(c => c.Rumor).OfType<LocalizedText>().Select(r => LocalizedText.Create(l => l.Pick($"On raconte : {r[l]}", $"Word goes around: {r[l]}"))),
            .. Forces.Apply([.. changes.SelectMany(e => e.Effects).Where(e => e.Threat is null)])];
    }

    /// <summary>The option changed (or the game is loaded): the world shows the threats to the GM, and content threats are set up.</summary>
    public void SyncThreats()
    {
        Session.World.ThreatsShown = Session.Options.Threats;
        if (!Session.Options.Threats || Session.Setting?.World is null)
            return;
        // What the content has and the world does not yet (a game created before the option was turned on).
        var setting = new ResolvedSetting(Session.Setting.World, Session.Setting.Campaign);
        foreach (var faction in Session.World.Factions.Where(f => f.Threat is null && f.SourceId is not null))
            if (setting.Factions.FirstOrDefault(s => s.Id == faction.SourceId)?.Threat is { } threat)
                faction.Threat = Threat.Of(threat, Language);
        foreach (var standing in setting.Standings.Where(s => Session.World.Standings.All(k => k.Id != s.Id)))
            Session.World.Standings.Add(Standing.Of(standing, Language));
    }
}
