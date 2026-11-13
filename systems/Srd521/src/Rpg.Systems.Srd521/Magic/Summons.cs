using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Magic;

/// <summary>
/// Stat blocks spells summon (SRD "Otherworldly Steed" of Find Steed), generated per spell level since their numbers follow
/// it. The summoned creature joins the party as a follower (<see cref="Rpg.Game.Rules.SummonedFollower"/>) who fights at its
/// side; it disappears at 0 Hit Points (its NPC dies) or when the spell is cast again.
/// </summary>
public static class Summons
{
    /// <summary>The spell levels Find Steed is generated for (a slot of level 2 to 5).</summary>
    public const int FirstSteedLevel = 2, LastSteedLevel = 5;

    /// <summary>Id of the Otherworldly Steed of a Find Steed cast with a slot of <paramref name="level"/>.</summary>
    public static string SteedId(int level) => $"otherworldly-steed-{Math.Clamp(level, FirstSteedLevel, LastSteedLevel)}";

    /// <summary>
    /// The Otherworldly Steed (Celestial: Radiant damage), for each spell level: AC 10 + level, 5 + 10 × level HP (level d10s),
    /// Speed 60 ft. (Fly 60 ft. from level 4), Str 18 Dex 12 Con 14 Int 6 Wis 12 Cha 8, Otherworldly Slam 1d8 + level. Its attack
    /// bonus equals the caster's spell attack modifier: the game uses 3 + the spell level (a Paladin's usual one at those levels).
    /// </summary>
    public static IReadOnlyList<MonsterDefinition> StatBlocks { get; } =
    [
        .. Enumerable.Range(FirstSteedLevel, LastSteedLevel - FirstSteedLevel + 1).Select(level => new MonsterDefinition
        {
            Id = SteedId(level),
            Name = new("Monture d’outre-monde", "Otherworldly Steed"),
            Type = new("Céleste", "Celestial"),
            Size = Size.Large,
            ArmorClass = 10 + level,
            HitPoints = 5 + 10 * level,
            HitDice = $"{level}d10",
            Speed = 60,
            FlySpeed = level >= 4 ? 60 : 0,
            Abilities = new AbilityScores(Strength: 18, Dexterity: 12, Constitution: 14, Intelligence: 6, Wisdom: 12, Charisma: 8),
            Initiative = 1,
            ChallengeRating = "0",
            Experience = 0,
            Attacks =
            [
                new MonsterAttackDefinition
                {
                    Id = "otherworldly-slam",
                    Name = new("Coup d’outre-monde", "Otherworldly Slam"),
                    Kind = MonsterAttackKind.Melee,
                    Bonus = 3 + level,
                    Damage = $"1d8+{level}",
                    DamageType = DamageType.Radiant,
                },
            ],
            Summoned = true,
        }),
    ];
}
