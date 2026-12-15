using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// Threats and reputation (option <see cref="GameOptions.Threats"/>): the factions' goals advance whether the player acts or
/// not — with game time, and a share of a step per failed roll of the character —; each step reached is told to the GM alone
/// (the player learns it in the story). The GM may give a faction a new threat (<see cref="CreateThreat"/>) and move the
/// character's reputation with it (<see cref="FactionReputation"/>, one step per faction and scene, bounded); the faction's NPCs
/// read it. Off, nothing moves and the GM has neither the actions nor the clocks.
/// </summary>
public sealed partial class GameEngine
{
    public const string CreateThreat = "create_threat", FactionReputation = "faction_reputation";

    /// <summary>The share of a step a failed roll of the character adds to each threat.</summary>
    public const int FailureShare = 4;

    /// <summary>The GM's threat actions, while the option is on and the world has factions.</summary>
    private IEnumerable<GmActionDefinition> ThreatActions()
    {
        if (!Session.Options.Threats || Session.World.Factions.Count == 0)
            yield break;
        var factions = GmSchema.Enum([.. Session.World.Factions.Select(f => f.Name)]);
        yield return new GmActionDefinition(CreateThreat,
            new("Une faction se met à poursuivre un but menaçant (seulement quand l'histoire le révèle, et pour une faction sans menace en cours) : le moteur fait avancer son horloge avec le temps et les échecs du personnage, et te dit chaque étape atteinte.",
                "A faction starts pursuing a threatening goal (only when the story reveals it, and for a faction with no threat under way): the engine advances its clock with time and the character's failures, and tells you each step reached."),
            [
                new("faction", factions, new("la faction", "the faction")),
                new("name", GmSchema.String(), new("le but, en quelques mots", "the goal, in a few words")),
                new("steps", GmSchema.String(), new("2 à 5 étapes dans l'ordre, séparées par « | », la dernière = le but atteint", "2 to 5 steps in order, separated by \"|\", the last = the goal reached")),
                new("days", GmSchema.Integer(1, Threat.MaxDays), new($"jours de jeu par étape (1 à {Threat.MaxDays})", $"game days per step (1 to {Threat.MaxDays})")),
            ]);
        yield return new GmActionDefinition(FactionReputation,
            new("Ce que le personnage vient de faire change sa réputation auprès d'une faction (une fois par faction et par scène) : ses membres le traiteront en conséquence.",
                "What the character just did changes their reputation with a faction (once per faction and scene): its members will treat them accordingly."),
            [
                new("faction", factions, new("la faction", "the faction")),
                new("change", GmSchema.Enum(["+1", "-1"]), new("en mieux (+1) ou en pire (-1)", "better (+1) or worse (-1)")),
                new("reason", GmSchema.String(), new("pourquoi, en une phrase", "why, in one sentence")),
            ]);
    }

    private static bool IsThreatAction(string type) => type is CreateThreat or FactionReputation;

    private LocalizedText? ValidateThreatAction(GmAction action, WorldState? world = null)
    {
        world ??= Session.World;
        var name = action.GetText("faction") ?? "";
        if (world.Factions.FirstOrDefault(f => WorldState.SameName(f.Name, name)) is not { } faction)
            return LocalizedText.Create(l => l.Pick($"faction inconnue « {name} »", $"unknown faction \"{name}\""));
        if (action.Type == CreateThreat)
        {
            if (faction.Threat is { Done: false } current)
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

    private GmActionResult ApplyThreatAction(GmAction action)
    {
        if (ValidateThreatAction(action) is { } error)
            return new GmActionRejected(error);
        var faction = Session.World.Factions.First(f => WorldState.SameName(f.Name, action.GetText("faction")!));
        if (action.Type == CreateThreat)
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
            $"Réputation auprès de {faction.Name} : {ReputationLabel(reputation)[l]} ({action.GetText("reason")}).",
            $"Reputation with {faction.Name}: {ReputationLabel(reputation)[l]} ({action.GetText("reason")})."));
        Log(new ReputationChanged(faction.Id, reputation, Session.Story.CurrentChapter.Number, Scene.Number, note));
        return new GmActionApplied(note);
    }

    /// <summary>The name of a reputation, from sworn enemy (−3) to devoted (+3).</summary>
    public static LocalizedText ReputationLabel(int reputation) => reputation switch
    {
        <= -3 => new("ennemi juré", "sworn enemy"),
        -2 => new("hostile", "hostile"),
        -1 => new("méfiant", "wary"),
        0 => new("neutre", "neutral"),
        1 => new("bien vu", "well regarded"),
        2 => new("allié", "ally"),
        _ => new("dévoué", "devoted"),
    };

    /// <summary>
    /// The threats' clocks move on (option on): <paramref name="minutes"/> of game time, or a failed roll's share of a step
    /// (<paramref name="failure"/>). Each step reached is logged and told to the GM in an engine entry, not shown to the player.
    /// </summary>
    private void AdvanceThreats(long minutes, bool failure = false)
    {
        if (!Session.Options.Threats)
            return;
        foreach (var faction in Session.World.Factions)
        {
            if (faction.Threat is not { Done: false } threat)
                continue;
            threat.Progress += failure ? threat.MinutesPerStep / FailureShare : minutes;
            while (threat.Progress >= threat.MinutesPerStep && !threat.Done)
            {
                threat.Progress -= threat.MinutesPerStep;
                var step = threat.Steps[threat.Reached];
                threat.Reached++;
                Log(new ThreatAdvanced(faction.Id, threat.Name, threat.Reached, step));
                Scene.Transcript.Add(new TranscriptEntry(TranscriptRole.Engine, Language.Pick(
                    $"{GmPrompts.EngineTag(Language)} Menace (MJ seulement) : {faction.Name} — {threat.Name}, étape {threat.Reached}/{threat.Steps.Count} atteinte : {step}.{(threat.Done ? " Le but est atteint." : "")} Le monde en porte les conséquences ; le personnage ne l'apprend que s'il peut le voir ou l'entendre dire.",
                    $"{GmPrompts.EngineTag(Language)} Threat (GM only): {faction.Name} — {threat.Name}, step {threat.Reached}/{threat.Steps.Count} reached: {step}.{(threat.Done ? " The goal is reached." : "")} The world bears its consequences; the character learns of it only if they can see it or hear of it.")));
            }
            if (threat.Done)
                threat.Progress = 0;
        }
    }

    /// <summary>The option changed (or the game is loaded): the world shows the threats to the GM, and content threats are set up.</summary>
    private void SyncThreats()
    {
        Session.World.ThreatsShown = Session.Options.Threats;
        if (!Session.Options.Threats || Session.Setting?.World is null)
            return;
        // Factions of the content whose threat the world does not have yet (a game created before the option was turned on).
        foreach (var faction in Session.World.Factions.Where(f => f.Threat is null && f.SourceId is not null))
            if (new Settings.ResolvedSetting(Session.Setting.World, Session.Setting.Campaign).Factions.FirstOrDefault(s => s.Id == faction.SourceId)?.Threat is { } threat)
                faction.Threat = new Threat
                {
                    Name = threat.Name[Language],
                    Steps = [.. threat.Steps.Select(s => s[Language])],
                    MinutesPerStep = threat.Days * GameTime.MinutesPerDay,
                };
    }
}
