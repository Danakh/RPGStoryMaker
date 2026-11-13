using Rpg.Core.Dice;
using Rpg.Core.Tables;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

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
public sealed record TravelParty(IReadOnlyList<int> Levels, int PassivePerception, Func<int, RollMode, IRandomSource, (bool Success, LocalizedText Rolls)> Sneak);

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

    /// <summary>The terrains the content may name: under the sky (lit by the hour) except underground; settlements have no table.</summary>
    public static IReadOnlyList<Terrain> Terrains { get; } =
    [
        new("road", new("route", "road")),
        new("grassland", new("plaine", "grassland")),
        new("forest", new("forêt", "forest")),
        new("hill", new("collines", "hills")),
        new("mountain", new("montagne", "mountain")),
        new("swamp", new("marais", "swamp")),
        new("coast", new("côte", "coast")),
        new("urban", new("ville ou village", "town or village")),
        new("underground", new("souterrain", "underground"), Outdoors: false),
    ];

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
            if (journey.Stages[stage].Terrain is not { } terrain || Tables.Find(terrain) is null)
                continue;
            int rolls = Math.Clamp((journey.Stages[stage].Minutes + PartMinutes - 1) / PartMinutes, 1, MaxRollsPerStage);
            for (int roll = 0; roll < rolls; roll++)
            {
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
                var met = Meet(stage, text, encounter, foes, party, journey.Pace, random);
                events.Add(met);
                if (met.Halts)
                    return events;
            }
        }
        return events;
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
    /// stop at a distance — the journey halts, the GM plays the meeting —, the others attack.
    /// </summary>
    private static TravelEvent Meet(int stage, LocalizedText text, TravelEncounter encounter, List<(MonsterDefinition Monster, int Count)> foes,
        TravelParty? party, TravelPace pace, IRandomSource random)
    {
        var names = LocalizedText.Create(l => " (" + string.Join(", ", foes.Select(f => f.Count > 1 ? $"{f.Monster.Name[l]} ×{f.Count}" : f.Monster.Name[l])) + ")");
        List<GmAction> Fight(Surprised? surprise) =>
            [.. foes.Select(f => Srd521GameRules.Instance.FoeAction(new AdventureFoe(f.Monster.Id, f.Count, encounter.Distance), Language.French, surprise: surprise)).OfType<GmAction>()];
        if (party is null)
            return new TravelEvent(stage, LocalizedText.Create(l => l.Pick("rencontre : ", "encounter: ") + text[l] + names[l] + "."), Fight(null));

        int stealth = foes.Min(f => f.Monster.SkillModifier(Skill.Stealth));
        int ambush = new DiceRoller(random).Roll("1d20").Total + stealth;
        int watch = PassiveAt(party.PassivePerception, pace);
        if (ambush >= watch)
            return new TravelEvent(stage, LocalizedText.Create(l => l.Pick("embuscade : ", "ambush: ") + text[l] + names[l]
                + l.Pick($" — le groupe est surpris (Discrétion des adversaires {ambush} contre Perception passive {watch}).",
                    $" — the party is surprised (the foes' Stealth {ambush} against Passive Perception {watch}).")), Fight(Surprised.Character));

        int lookout = foes.Max(f => 10 + f.Monster.SkillModifier(Skill.Perception));
        var (sneaked, rolls) = party.Sneak(lookout, StealthMode(pace), random);
        var seen = LocalizedText.Create(l => l.Pick($"Perception passive {watch} contre Discrétion des adversaires {ambush}", $"Passive Perception {watch} against the foes' Stealth {ambush}"));
        var sneak = LocalizedText.Create(l => l.Pick($"Discrétion du groupe contre Perception passive {lookout} : ", $"party's Stealth against Passive Perception {lookout}: ") + rolls[l]);
        if (sneaked)
            return new TravelEvent(stage, LocalizedText.Create(l => l.Pick("rencontre évitée : ", "encounter avoided: ") + text[l] + names[l]
                + l.Pick(" — repérés à temps, le groupe passe sans être vu", " — spotted in time, the party slips past unseen") + $" ({seen[l]} ; {sneak[l]})."));

        if (foes.All(f => f.Monster.Abilities.Intelligence >= 7 && !f.Monster.IsOfType("Undead")))
        {
            var distance = CombatRanges.TryParse(encounter.Distance, out var range) ? range : CombatRange.Near;
            return new TravelEvent(stage, LocalizedText.Create(l => l.Pick("rencontre : ", "encounter: ") + text[l] + names[l]
                + l.Pick($" — chaque camp a vu l'autre ({seen[l]} ; {sneak[l]}). Ils s'arrêtent à distance ({distance.Name()[l]}) : parlementer, exiger un péage, menacer ou attaquer, à toi de jouer la rencontre. Si le combat éclate : start_combat contre ces adversaires.",
                    $" — each side has seen the other ({seen[l]}; {sneak[l]}). They stop at a distance ({distance.Name()[l]}): parley, demand a toll, threaten or attack, you play the meeting. If a fight breaks out: start_combat against these foes.")))
            { Halts = true };
        }
        return new TravelEvent(stage, LocalizedText.Create(l => l.Pick("rencontre : ", "encounter: ") + text[l] + names[l]
            + l.Pick($" — ils ont vu le groupe et attaquent ({seen[l]} ; {sneak[l]}).", $" — they have seen the party and attack ({seen[l]}; {sneak[l]})."))
            , Fight(null));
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
