using Rpg.Core.Dice;
using Rpg.Core.Tables;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>One group of creatures of a travel encounter: a monster of the catalog and how many (dice, "1d4+1", or a number).</summary>
public sealed record TravelFoes(string Monster, string Count = "1");

/// <summary>
/// The party on a journey, for its encounters (<see cref="TravelEncounters.Draw(Journey, TravelParty, IRandomSource)"/>).
/// </summary>
/// <param name="Levels">The living members' levels (the encounter budget).</param>
/// <param name="PassivePerception">The best Passive Perception of the living members (before the pace).</param>
/// <param name="Sneak">The group's Dexterity (Stealth) check against a DC, at a roll mode: success when at least half the
/// members succeed (SRD "Group Ability Checks"); with the rolls, for the GM.</param>
public sealed record TravelParty(IReadOnlyList<int> Levels, int PassivePerception, Func<int, RollMode, IRandomSource, (bool Success, LocalizedText Rolls)> Sneak)
{
    /// <summary>The best Passive Perception of the living members in a light (Disadvantage of Dim Light, Darkness, Darkvision); null: <see cref="PassivePerception"/> whatever the light.</summary>
    public Func<LightLevel, int>? WatchIn { get; init; }

    /// <summary>Whether a member sees anything at a distance in a light (Darkvision); null: always.</summary>
    public Func<LightLevel, bool>? SeesIn { get; init; }

    /// <summary>A member holds a lit light source: seen from afar when it is not broad daylight.</summary>
    public bool Lit { get; init; }

    /// <summary>The guide's Wisdom (Survival) check against a DC at a roll mode (finding the way); null: nobody guides, no check.</summary>
    public Func<int, RollMode, IRandomSource, (bool Success, LocalizedText Roll)>? Survival { get; init; }
}

/// <summary>What a line of a travel table gives when it is an encounter: the foes and how far they are first seen.</summary>
/// <param name="Distance">melee / near / far (<see cref="CombatRanges.TryParse"/>).</param>
public sealed record TravelEncounter(IReadOnlyList<TravelFoes> Foes, string Distance = "near");

/// <summary>
/// What happens on the road (Content/Data/encounters.json: one <see cref="RandomTable{T}"/> per terrain, the game's own —
/// the SRD gives none): for each part of a stage (<see cref="PartMinutes"/> on the road) the terrain's table is rolled once.
/// Nothing most of the time; a sight the GM narrates; or an encounter, whose numbers are cut down to the party's Moderate
/// XP budget ("Combat Encounters") — foes too strong even alone only leave their tracks.
/// </summary>
public static class TravelEncounters
{
    /// <summary>Time on the road per roll of the terrain's table.</summary>
    public const int PartMinutes = 4 * 60;

    /// <summary>Rolls for one stage at most (a week on the same road is not seven days of ambushes).</summary>
    public const int MaxRollsPerStage = 4;

    /// <summary>
    /// A line of the SRD's "Travel Terrain" table: the fastest pace, how far apart an encounter starts (dice × 10 feet) and the
    /// DCs of foraging, finding the way and searching there.
    /// </summary>
    /// <param name="MaxPace">Null aboard a vessel: no pace (its speed).</param>
    public sealed record TerrainRules(string? MaxPace, string EncounterDistance, int ForagingDc, int NavigationDc, int SearchDc);

    /// <summary>
    /// The SRD's "Travel Terrain" lines of each terrain. A road is the game's own reading of "Good Roads" (one step faster than
    /// the land: Fast), with Grassland's other values; underground is the Underdark's line; settlements, Urban. Arctic is
    /// Fast in the table only with equipment such as skis, which the game does not model: Normal.
    /// </summary>
    public static IReadOnlyDictionary<string, TerrainRules> TerrainTable { get; } = new Dictionary<string, TerrainRules>
    {
        ["arctic"] = new("normal", "6d6", 20, 10, 10),
        ["desert"] = new("normal", "6d6", 20, 10, 10),
        ["water"] = new(null, "6d6", 15, 10, 15),
        ["road"] = new("fast", "6d6", 15, 5, 15),
        ["grassland"] = new("fast", "6d6", 15, 5, 15),
        ["forest"] = new("normal", "2d8", 10, 15, 15),
        ["hill"] = new("normal", "2d10", 15, 10, 15),
        ["mountain"] = new("slow", "4d10", 20, 15, 20),
        ["swamp"] = new("slow", "2d8", 10, 15, 20),
        ["coast"] = new("normal", "2d10", 10, 5, 15),
        ["urban"] = new("normal", "2d6", 20, 15, 15),
        ["underground"] = new("normal", "2d6", 20, 10, 20),
    };

    private static readonly Dictionary<string, LocalizedText> PaceNames = new()
    {
        ["fast"] = new("rapide", "Fast"),
        ["normal"] = new("normale", "Normal"),
        ["slow"] = new("lente", "Slow"),
    };

    /// <summary>The colors of the lands on the player's map; under the ground, none. Before <see cref="Terrains"/>, which reads it.</summary>
    private static readonly Dictionary<string, string> MapColors = new()
    {
        ["road"] = "#b59a6a", ["grassland"] = "#9bb45c", ["forest"] = "#4f8a4c", ["hill"] = "#b08a4e", ["mountain"] = "#8c8279", ["swamp"] = "#6f8464",
        ["coast"] = "#5fa8b8", ["urban"] = "#b5765a", ["arctic"] = "#a9c6d9", ["desert"] = "#dcb765", ["water"] = "#4a86c5",
    };

    /// <summary>The terrains the content may name: under the sky (lit by the hour) except underground; settlements have no table.</summary>
    public static IReadOnlyList<Terrain> Terrains { get; } =
    [
        Land("road", new("route", "road")),
        Land("grassland", new("plaine", "grassland")),
        Land("forest", new("forêt", "forest")),
        Land("hill", new("collines", "hills")),
        Land("mountain", new("montagne", "mountain")),
        Land("swamp", new("marais", "swamp")),
        Land("coast", new("côte", "coast")),
        Land("urban", new("ville ou village", "town or village")),
        Land("underground", new("souterrain", "underground"), outdoors: false),
        Land("arctic", new("arctique", "arctic")),
        Land("desert", new("désert", "desert")),
        Land("water", new("voie d’eau", "waterborne")),
    ];

    /// <summary>Lands where a road or the streets lead the way: nobody gets lost there.</summary>
    private static readonly HashSet<string> Signposted = ["road", "urban"];

    private static Terrain Land(string id, LocalizedText name, bool outdoors = true)
    {
        var rules = TerrainTable[id];
        var pace = LocalizedText.Create(l => rules.MaxPace is { } max
            ? l.Pick($"allure maximale {PaceNames[max][l]}", $"maximum pace {PaceNames[max][l]}")
            : l.Pick("à bord d’un bateau : pas d’allure, la durée écrite sur le chemin, celle d’un bateau à voiles (de jour comme de nuit avec un équipage ; le moteur la change selon le navire du groupe)",
                "aboard a vessel: no pace, the time written on the way, a Sailing Ship’s (day and night with a crew; the engine changes it for the party’s own vessel)"));
        return new Terrain(id, name, outdoors)
        {
            MaxPace = rules.MaxPace,
            Aboard = rules.MaxPace is null,
            Color = MapColors.GetValueOrDefault(id),
            Guidance = LocalizedText.Create(l => l.Pick(
                $"{pace[l]} ; DD d’alimentation {rules.ForagingDc}, DD d’orientation {rules.NavigationDc} (Sagesse (Survie)), DD d’observation {rules.SearchDc} (Sagesse (Perception)).",
                $"{pace[l]}; Foraging DC {rules.ForagingDc}, Navigation DC {rules.NavigationDc} (Wisdom (Survival)), Search DC {rules.SearchDc} (Wisdom (Perception)).")),
        };
    }

    /// <summary>The light under the sky of <paramref name="terrain"/> at <paramref name="time"/> (daylight when unknown); Darkness underground.</summary>
    public static LightLevel LightOf(string? terrain, long? time) =>
        Terrains.FirstOrDefault(t => t.Id == terrain) is { Outdoors: false } ? LightLevel.Darkness : time is { } at ? AmbientLight(at) : LightLevel.Bright;

    /// <summary>
    /// How far apart the party and the creatures of an encounter are when one side notices the other (SRD "Travel Terrain":
    /// the terrain's dice × 10 feet; 6d6 × 10 when the land is unknown).
    /// </summary>
    public static int EncounterFeet(string? terrain, IRandomSource random) =>
        new DiceRoller(random).Roll(terrain is not null && TerrainTable.TryGetValue(terrain, out var rules) ? rules.EncounterDistance : "6d6").Total * 10;

    private static readonly Lazy<RandomTableSet<TravelEncounter>> Loaded = new(Load);

    public static RandomTableSet<TravelEncounter> Tables => Loaded.Value;

    private static RandomTableSet<TravelEncounter> Load()
    {
        var tables = new RandomTableSet<TravelEncounter>(ContentLoader.Read<List<RandomTable<TravelEncounter>>>("encounters.json"));
        var catalog = ContentLoader.LoadSrd();
        var errors = new List<string>();
        foreach (var table in tables.Tables)
            foreach (var encounter in table.Entries.Select(e => e.Value).OfType<TravelEncounter>())
            {
                if (encounter.Foes.Count == 0)
                    errors.Add($"Travel table {table.Id}: an encounter without foes.");
                if (!CombatRanges.TryParse(encounter.Distance, out _))
                    errors.Add($"Travel table {table.Id}: unknown distance \"{encounter.Distance}\".");
                foreach (var foes in encounter.Foes)
                {
                    if (!catalog.Monsters.ContainsKey(foes.Monster))
                        errors.Add($"Travel table {table.Id}: unknown monster \"{foes.Monster}\".");
                    if (!DiceExpression.TryParse(foes.Count, out var count) || count.Minimum < 1)
                        errors.Add($"Travel table {table.Id}: invalid count \"{foes.Count}\" for {foes.Monster}.");
                }
            }
        foreach (var table in tables.Tables.Where(t => t.Entries.Any(e => e.Value is not null && e.Text is null)))
            errors.Add($"Travel table {table.Id}: every encounter needs a text for the GM.");
        if (errors.Count > 0)
            throw new InvalidDataException("Invalid SRD travel tables:\n- " + string.Join("\n- ", errors));
        return tables;
    }

    /// <summary>
    /// The events of <paramref name="journey"/> for a party of <paramref name="levels"/>, stage by stage, up to and including
    /// the first encounter, every encounter fought with nobody surprised. The fight actions are written in French: the rules
    /// read their values in either language.
    /// </summary>
    public static IReadOnlyList<TravelEvent> Draw(Journey journey, IReadOnlyList<int> levels, IRandomSource random) =>
        Draw(journey, levels, null, random);

    /// <summary>
    /// The events of <paramref name="journey"/> for <paramref name="party"/>, stage by stage, up to and including the first
    /// encounter that stops it. Each encounter is played by who notices whom (<see cref="Meet"/>).
    /// </summary>
    public static IReadOnlyList<TravelEvent> Draw(Journey journey, TravelParty party, IRandomSource random) =>
        Draw(journey, party.Levels, party, random);

    private static IReadOnlyList<TravelEvent> Draw(Journey journey, IReadOnlyList<int> levels, TravelParty? party, IRandomSource random)
    {
        var events = new List<TravelEvent>();
        var catalog = ContentLoader.LoadSrd();
        var budget = levels.All(level => level is >= 1 and <= 20) ? EncounterDifficulty.Evaluate(levels, []) : null;
        for (int stage = 0; stage < journey.Stages.Count; stage++)
        {
            var step = journey.Stages[stage];
            if (step.Terrain is not { } terrain)
                continue;
            if (party is not null && FindWay(journey, stage, party, random) is { } lost)
                events.Add(lost);
            if (Tables.Find(terrain) is null)
                continue;
            int rolls = Math.Clamp((step.Minutes + PartMinutes - 1) / PartMinutes, 1, MaxRollsPerStage);
            for (int roll = 0; roll < rolls; roll++)
            {
                int into = roll * PartMinutes + Math.Min(PartMinutes, Math.Max(0, step.Minutes - roll * PartMinutes)) / 2;
                var light = LightOf(terrain, journey.ClockAt(stage, into));
                var drawn = Tables.Draw(terrain, random);
                if (drawn.Text is not { } text)
                    continue;
                if (drawn.Value is not { } encounter)
                {
                    events.Add(new TravelEvent(stage, Sentence(text)));
                    continue;
                }
                var foes = Fit(encounter, budget, catalog, random);
                if (foes.Count == 0)
                {
                    events.Add(new TravelEvent(stage, LocalizedText.Create(l => l.Pick("les traces de : ", "the tracks of: ") + text[l] + l.Pick(" — passés par là il y a peu, déjà loin.", " — gone by not long ago, already far."))));
                    continue;
                }
                var met = Meet(stage, text, encounter, foes, party, journey.PaceOf(step), terrain, light, random);
                events.Add(met);
                if (met.Halts)
                    return events;
            }
        }
        return events;
    }

    /// <summary>
    /// Finding the way to a place never visited (the game's reading of the "Navigation DC" of "Travel Terrain"; the SRD gives
    /// the DC, not the procedure): the guide — the member with the best Wisdom (Survival) — makes one check per stage against
    /// the land's Navigation DC, with the pace's Advantage or Disadvantage ("Travel Pace") and Disadvantage when nobody sees in
    /// the dark without a light. A failure: the party wanders and the stage takes half its time again (an hour at least).
    /// None on a road or in a settlement, aboard a vessel (the crew steers) or to a place already visited.
    /// </summary>
    private static TravelEvent? FindWay(Journey journey, int stage, TravelParty party, IRandomSource random)
    {
        var step = journey.Stages[stage];
        if (party.Survival is not { } survival || step.Known || step.Aboard || step.Minutes <= 0 || step.Terrain is not { } terrain
            || Signposted.Contains(terrain) || !TerrainTable.TryGetValue(terrain, out var rules))
            return null;
        var light = LightOf(terrain, journey.ClockAt(stage, step.Minutes / 2));
        bool blind = !party.Lit && party.SeesIn?.Invoke(light) == false;
        var mode = SurvivalMode(journey.PaceOf(step), blind);
        var (found, roll) = survival(rules.NavigationDc, mode, random);
        if (found)
            return null;
        int delay = Math.Max(60, step.Minutes / 2);
        return new TravelEvent(stage, LocalizedText.Create(l => l.Pick(
            $"le groupe s'égare et tourne en rond avant de retrouver son chemin ({GameTime.Duration(delay)[l]} de plus{(blind ? ", dans le noir" : "")}) — orientation DD {rules.NavigationDc} : {roll[l]}.",
            $"the party loses its way and wanders before finding it again ({GameTime.Duration(delay)[l]} more{(blind ? ", in the dark" : "")}) — Navigation DC {rules.NavigationDc}: {roll[l]}.")))
        { Delay = delay };
    }

    /// <summary>Wisdom (Survival) at <paramref name="pace"/> (SRD "Travel Pace": Disadvantage at Fast, Advantage at Slow), with Disadvantage in the dark.</summary>
    public static RollMode SurvivalMode(TravelPace pace, bool dark)
    {
        bool advantage = pace.Id == "slow";
        bool disadvantage = pace.Id == "fast" || dark;
        return advantage == disadvantage ? RollMode.Normal : advantage ? RollMode.Advantage : RollMode.Disadvantage;
    }

    /// <summary>Paces that give Disadvantage on Dexterity (Stealth) checks (SRD "Travel Pace": Fast and Normal).</summary>
    private static bool StealthHindered(TravelPace pace) => pace.Id != "slow";

    /// <summary>
    /// The Passive Perception at <paramref name="pace"/>: +5 with the Advantage of a Slow pace, −5 with the Disadvantage of a
    /// Fast one (SRD "Passive Perception").
    /// </summary>
    public static int PassiveAt(int passive, TravelPace pace) => passive + pace.Id switch { "slow" => 5, "fast" => -5, _ => 0 };

    /// <summary>The roll mode of the party's Dexterity (Stealth) checks at <paramref name="pace"/>.</summary>
    public static RollMode StealthMode(TravelPace pace) => StealthHindered(pace) ? RollMode.Disadvantage : RollMode.Normal;

    /// <summary>
    /// Who notices whom (the game's reading of "Surprise", "Hide" and "Travel Pace"; the SRD leaves it to the GM). Without a
    /// party: a fight, nobody surprised. Otherwise the foes, who lie in wait, make one Dexterity (Stealth) check — the
    /// clumsiest's modifier — against the party's best Passive Perception at the pace: when it reaches it, they attack and
    /// the party is surprised. Else the party saw them first and tries to slip past: a group Dexterity (Stealth) check
    /// (Disadvantage unless at a Slow pace) against the foes' best Passive Perception — success: they are avoided, the
    /// journey goes on. Failure: each side has seen the other; creatures that can talk (Intelligence 7 or more, not Undead)
    /// stop at a distance — the journey halts, the GM plays the meeting —, the others attack. An ambush starts where the foes
    /// chose (the table's distance); when both sides have seen each other, they are as far apart as the land allows
    /// (<see cref="EncounterFeet"/>).
    /// </summary>
    private static TravelEvent Meet(int stage, LocalizedText text, TravelEncounter encounter, List<(MonsterDefinition Monster, int Count)> foes,
        TravelParty? party, TravelPace pace, string terrain, LightLevel light, IRandomSource random)
    {
        var names = LocalizedText.Create(l => " (" + string.Join(", ", foes.Select(f => f.Count > 1 ? $"{f.Monster.Name[l]} ×{f.Count}" : f.Monster.Name[l]))
            + (light == LightLevel.Bright ? "" : ", " + light.Label()[l]) + ")");
        List<GmAction> Fight(Surprised? surprise, string distance) =>
            [.. foes.Select(f => Srd521GameRules.Instance.FoeAction(new AdventureFoe(f.Monster.Id, f.Count, distance), Language.French, surprise: surprise)).OfType<GmAction>()];
        if (party is null)
            return new TravelEvent(stage, LocalizedText.Create(l => l.Pick("rencontre : ", "encounter: ") + text[l] + names[l] + "."), Fight(null, encounter.Distance));

        int stealth = foes.Min(f => f.Monster.SkillModifier(Skill.Stealth));
        int ambush = new DiceRoller(random).Roll("1d20").Total + stealth;
        int watch = PassiveAt(party.WatchIn?.Invoke(light) ?? party.PassivePerception, pace);
        if (ambush >= watch)
            return new TravelEvent(stage, LocalizedText.Create(l => l.Pick("embuscade : ", "ambush: ") + text[l] + names[l]
                + l.Pick($" — le groupe est surpris (Discrétion des adversaires {ambush} contre Perception passive {watch}).",
                    $" — the party is surprised (the foes' Stealth {ambush} against Passive Perception {watch}).")), Fight(Surprised.Character, encounter.Distance));

        int lookout = foes.Max(f => 10 + f.Monster.SkillModifier(Skill.Perception));
        // A light carried when it is not broad daylight gives the party away from afar.
        bool betrayed = party.Lit && light != LightLevel.Bright;
        var (sneaked, rolls) = betrayed ? (false, LocalizedText.Create(l => l.Pick("leur lumière les trahit de loin", "their light gives them away from afar")))
            : party.Sneak(lookout, StealthMode(pace), random);
        var seen = LocalizedText.Create(l => l.Pick($"Perception passive {watch} contre Discrétion des adversaires {ambush}", $"Passive Perception {watch} against the foes' Stealth {ambush}"));
        var sneak = LocalizedText.Create(l => betrayed ? rolls[l]
            : l.Pick($"Discrétion du groupe contre Perception passive {lookout} : ", $"party's Stealth against Passive Perception {lookout}: ") + rolls[l]);

        int feet = EncounterFeet(terrain, random);
        var band = CombatRanges.Of(feet);
        var label = Srd521GameRules.Distances.First(d => d.Range == band).Label;
        // Seen first and unseen: the player chooses to slip past or to strike first.
        if (sneaked)
        {
            var surprised = Srd521GameRules.Surprises.First(s => s.Surprise == FightSurprise.Enemies).Label;
            return new TravelEvent(stage, LocalizedText.Create(l => l.Pick("adversaires repérés : ", "foes spotted: ") + text[l] + names[l]
                + l.Pick($" — le groupe les a vus à {RulesText.Distance(feet, l)} sans être vu ({seen[l]} ; {sneak[l]}). Le voyage s'arrête le temps que le joueur choisisse : passer son chemin sans bruit (le voyage reprend : nouvelle action travel), ou les attaquer par surprise (start_combat contre ces adversaires, surprise « {surprised[l]} », distance « {label[l]} »). Ne décide pas à sa place.",
                    $" — the party saw them {RulesText.Distance(feet, l)} away without being seen ({seen[l]}; {sneak[l]}). The journey stops while the player chooses: slip past quietly (the journey resumes: a new travel action), or attack them by surprise (start_combat against these foes, surprise \"{surprised[l]}\", distance \"{label[l]}\"). Do not decide for them.")))
            { Halts = true };
        }
        if (foes.All(f => f.Monster.Abilities.Intelligence >= 7 && !f.Monster.IsOfType("Undead")))
            return new TravelEvent(stage, LocalizedText.Create(l => l.Pick("rencontre : ", "encounter: ") + text[l] + names[l]
                + l.Pick($" — chaque camp a vu l'autre à {RulesText.Distance(feet, l)} ({seen[l]} ; {sneak[l]}). Ils s'arrêtent à distance : parlementer, exiger un péage, menacer ou attaquer, à toi de jouer la rencontre. Si le combat éclate : start_combat contre ces adversaires, distance « {label[l]} ».",
                    $" — each side has seen the other {RulesText.Distance(feet, l)} away ({seen[l]}; {sneak[l]}). They stop at a distance: parley, demand a toll, threaten or attack, you play the meeting. If a fight breaks out: start_combat against these foes, distance \"{label[l]}\".")))
            { Halts = true };
        return new TravelEvent(stage, LocalizedText.Create(l => l.Pick("rencontre : ", "encounter: ") + text[l] + names[l]
            + l.Pick($" — ils ont vu le groupe à {RulesText.Distance(feet, l)} et attaquent ({seen[l]} ; {sneak[l]}).", $" — they have seen the party {RulesText.Distance(feet, l)} away and attack ({seen[l]}; {sneak[l]})."))
            , Fight(null, band.ToString().ToLowerInvariant()));
    }

    private static LocalizedText Sentence(LocalizedText text) => LocalizedText.Create(l => text[l] + ".");

    /// <summary>
    /// The groups with their numbers rolled, then cut down (the largest group first, one creature at least each) until the
    /// whole fits the Moderate budget; empty when even one creature of a group is beyond the High budget.
    /// </summary>
    private static List<(MonsterDefinition Monster, int Count)> Fit(TravelEncounter encounter, EncounterDifficulty? budget, RulesCatalog catalog, IRandomSource random)
    {
        var roller = new DiceRoller(random);
        var groups = encounter.Foes.Select(f => (Monster: catalog.Monsters[f.Monster], Count: Math.Max(1, roller.Roll(f.Count).Total))).ToList();
        if (budget is null)
            return groups;
        if (groups.Any(g => g.Monster.Experience > budget.High))
            return [];
        while (groups.Sum(g => g.Monster.Experience * g.Count) > budget.Moderate && groups.Any(g => g.Count > 1))
        {
            int largest = groups.FindIndex(g => g.Count == groups.Max(x => x.Count));
            groups[largest] = (groups[largest].Monster, groups[largest].Count - 1);
        }
        // Still too much with one of each: only the first group stays (the leader's escort stays home).
        while (groups.Count > 1 && groups.Sum(g => g.Monster.Experience * g.Count) > budget.High)
            groups.RemoveAt(groups.Count - 1);
        return groups;
    }

    /// <summary>
    /// The light under the sky (SRD "Vision and Light": Bright Light by day, Darkness outdoors at night, even most moonlit
    /// nights): Dim Light for the hour of dawn (5 to 6) and of dusk (20 to 21).
    /// </summary>
    public static Rpg.Game.World.LightLevel AmbientLight(long time)
    {
        long minute = (time % Rpg.Game.World.GameTime.MinutesPerDay + Rpg.Game.World.GameTime.MinutesPerDay) % Rpg.Game.World.GameTime.MinutesPerDay;
        return minute is >= 6 * 60 and < 20 * 60 ? Rpg.Game.World.LightLevel.Bright
            : minute is >= 5 * 60 and < 21 * 60 ? Rpg.Game.World.LightLevel.Dim
            : Rpg.Game.World.LightLevel.Darkness;
    }
}
