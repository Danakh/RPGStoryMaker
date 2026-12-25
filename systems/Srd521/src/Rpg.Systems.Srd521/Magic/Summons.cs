using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;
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

    /// <summary>The spell levels Summon Dragon is generated for (a slot of level 5 to 9).</summary>
    public const int FirstDragonLevel = 5, LastDragonLevel = 9;

    /// <summary>Id of the Draconic Spirit of a Summon Dragon cast with a slot of <paramref name="level"/>.</summary>
    public static string DragonId(int level) => $"draconic-spirit-{Math.Clamp(level, FirstDragonLevel, LastDragonLevel)}";

    /// <summary>The spell levels Animate Objects is generated for (a slot of level 5 to 9).</summary>
    public const int FirstObjectLevel = 5, LastObjectLevel = 9;

    /// <summary>Id of the Animated Object (Medium) of an Animate Objects cast with a slot of <paramref name="level"/>.</summary>
    public static string ObjectId(int level) => $"animated-object-{Math.Clamp(level, FirstObjectLevel, LastObjectLevel)}";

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
        .. Enumerable.Range(FirstInsectLevel, LastInsectLevel - FirstInsectLevel + 1).Select(level => new MonsterDefinition
        {
            Id = InsectId(level),
            Name = new("Insecte géant", "Giant Insect"),
            Type = new("Bête", "Beast"),
            Size = Size.Large,
            ArmorClass = 11 + level,
            HitPoints = 30 + 10 * (level - 4),
            HitDice = $"{level}d10",
            Speed = 40,
            FlySpeed = 40,
            Abilities = new AbilityScores(Strength: 17, Dexterity: 13, Constitution: 15, Intelligence: 4, Wisdom: 14, Charisma: 3),
            Initiative = 1,
            ChallengeRating = "0",
            Experience = 0,
            Attacks =
            [
                new MonsterAttackDefinition
                {
                    Id = "poison-jab",
                    Name = new("Piqûre venimeuse", "Poison Jab"),
                    Kind = MonsterAttackKind.Melee,
                    Bonus = 3 + level,
                    Reach = 10,
                    Damage = $"1d6+{3 + level}",
                    DamageType = DamageType.Piercing,
                    ExtraDamage = "1d4",
                    ExtraDamageType = DamageType.Poison,
                },
            ],
            Traits = [new MultiattackTrait { Name = new("Attaques multiples", "Multiattack"), Description = new("Autant d’attaques que la moitié du niveau du sort.", "As many attacks as half the spell’s level."), Count = level / 2 }],
            Summoned = true,
        }),
        .. Enumerable.Range(FirstDragonLevel, LastDragonLevel - FirstDragonLevel + 1).Select(DraconicSpirit),
        .. Enumerable.Range(FirstObjectLevel, LastObjectLevel - FirstObjectLevel + 1).Select(AnimatedObject),
    ];

    // The attack bonus and the save DC of a summoned creature are the caster's: the game takes those of a caster of the level
    // that casts the spell (spell attack 3 + level, save DC 11 + level), as the Otherworldly Steed does.

    /// <summary>
    /// The Draconic Spirit (Large Dragon): AC 14 + level, 50 + 10 per level above 5 HP, Speed 30 ft., Fly 60 ft., Swim 30 ft., Resistance to
    /// Acid, Cold, Fire, Lightning and Poison, half the level in Rend attacks (reach 10 ft., 1d6 + 4 + level) and a Breath Weapon (30-foot
    /// Cone, 2d6, Dexterity save). The damage type of the breath is the caster's choice: the game uses Fire. The Shared Resistances trait
    /// (the caster's Resistance to one type) is told by the GM.
    /// </summary>
    private static MonsterDefinition DraconicSpirit(int level) => new()
    {
        Id = DragonId(level),
        Name = new("Esprit draconique", "Draconic Spirit"),
        Type = new("Dragon", "Dragon"),
        Size = Size.Large,
        ArmorClass = 14 + level,
        HitPoints = 50 + 10 * (level - 5),
        HitDice = $"{5 + (level - 5) * 2}d10",
        Speed = 30,
        FlySpeed = 60,
        SwimSpeed = 30,
        Abilities = new AbilityScores(Strength: 19, Dexterity: 14, Constitution: 17, Intelligence: 10, Wisdom: 14, Charisma: 14),
        Initiative = 2,
        ChallengeRating = "0",
        Experience = 0,
        Resistances = [DamageType.Acid, DamageType.Cold, DamageType.Fire, DamageType.Lightning, DamageType.Poison],
        ConditionImmunities = [Condition.Charmed, Condition.Frightened, Condition.Poisoned],
        Darkvision = 60,
        Attacks =
        [
            new MonsterAttackDefinition
            {
                Id = "rend",
                Name = new("Saignée", "Rend"),
                Kind = MonsterAttackKind.Melee,
                Bonus = 3 + level,
                Reach = 10,
                Damage = $"1d6+{4 + level}",
                DamageType = DamageType.Piercing,
            },
        ],
        SaveAttacks =
        [
            new MonsterSaveAttackDefinition
            {
                Id = "breath-weapon",
                Name = new("Souffle", "Breath Weapon"),
                Ability = Ability.Dexterity,
                Dc = 11 + level,
                Area = MonsterArea.Near,
                Shape = new(Rpg.Tactics.AreaShape.Cone, 30),
                Damage = "2d6",
                DamageType = DamageType.Fire,
                HalfOnSuccess = true,
            },
        ],
        Traits =
        [
            new MultiattackTrait
            {
                Name = new("Attaques multiples", "Multiattack"),
                Description = new("L’esprit effectue autant d’attaques de Saignée que la moitié du niveau du sort (arrondi à l’inférieur) et recourt à Souffle.",
                    "The spirit makes a number of Rend attacks equal to half the spell’s level (round down), and it uses Breath Weapon."),
                Count = level / 2,
                With = ["breath-weapon"],
            },
        ],
        Summoned = true,
    };

    /// <summary>
    /// The Animated Object (Medium Construct): AC 15, 10 HP, Speed 30 ft., Slam 1d4 + 3 Force plus 1d4 per level above 5; immune to
    /// Poison and Psychic damage and to Charmed, Frightened, Poisoned, Exhaustion and Paralyzed.
    /// </summary>
    private static MonsterDefinition AnimatedObject(int level) => new()
    {
        Id = ObjectId(level),
        Name = new("Objet animé", "Animated Object"),
        Type = new("Artificiel", "Construct"),
        Size = Size.Medium,
        ArmorClass = 15,
        HitPoints = 10,
        HitDice = "3d8-3",
        Speed = 30,
        Abilities = new AbilityScores(Strength: 16, Dexterity: 10, Constitution: 10, Intelligence: 3, Wisdom: 3, Charisma: 1),
        Initiative = 0,
        ChallengeRating = "0",
        Experience = 0,
        Immunities = [DamageType.Poison, DamageType.Psychic],
        ConditionImmunities = [Condition.Charmed, Condition.Frightened, Condition.Poisoned, Condition.Paralyzed],
        ExhaustionImmunity = true,
        Attacks =
        [
            new MonsterAttackDefinition
            {
                Id = "slam",
                Name = new("Coup", "Slam"),
                Kind = MonsterAttackKind.Melee,
                Bonus = 3 + level,
                Damage = $"{level - 4}d4+3",
                DamageType = DamageType.Force,
            },
        ],
        Summoned = true,
    };

    /// <summary>The spell levels Giant Insect is generated for (a slot of level 4 to 9).</summary>
    public const int FirstInsectLevel = 4, LastInsectLevel = 9;

    /// <summary>
    /// Id of the Giant Insect of a spell cast with a slot of <paramref name="level"/>: the game plays the Wasp form (Fly Speed 40 ft.);
    /// AC 11 + level, 30 HP + 10 per level above 4, Poison Jab (reach 10 ft.) with half the level in attacks. HP, Hit Dice are listed
    /// for the validator's average only (the creature has no Hit Dice of its own).
    /// </summary>
    public static string InsectId(int level) => $"giant-insect-{Math.Clamp(level, FirstInsectLevel, LastInsectLevel)}";
}
