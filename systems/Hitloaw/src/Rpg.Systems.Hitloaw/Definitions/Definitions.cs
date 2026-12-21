using Rpg.Localization;

namespace Rpg.Systems.Hitloaw.Definitions;

/// <summary>The six attributes (RULES.md, 2). Short names: the JSON content and the saves write them.</summary>
public enum Stat { Str, Vit, Agi, Dex, Int, Spi }

/// <summary>The four elements of the first floors' magic.</summary>
public enum Element { Fire, Water, Wind, Earth }

/// <summary>The four sizes of a party effect.</summary>
public enum EffectSize { Slight, Small, Medium, Large }

/// <summary>Kinds of monsters: what hunters' skills and some conditions look at. Beast: none of the kinds of RULES.md.</summary>
public enum MonsterKind { Beast, Plant, Insect, Humanoid, Aquatic, Mineral }

/// <param name="FreePoint">The Human's +1 to one attribute of the player's choice.</param>
public sealed record SpeciesDefinition(string Id, LocalizedText Name, IReadOnlyDictionary<Stat, int> Attributes, LocalizedText Trait, bool FreePoint = false);

/// <param name="Trade">May be the trade of a native hero.</param>
public sealed record FieldDefinition(string Id, LocalizedText Name, bool Trade = false);

/// <param name="Levels">Levels asked in other jobs.</param>
/// <param name="Deeds">Things done once (<see cref="Characters.Deeds"/>), all of them.</param>
/// <param name="Species">A racial job: the only species that may have it, which everyone knows.</param>
public sealed record UnlockCondition(IReadOnlyDictionary<string, int>? Levels = null, IReadOnlyList<string>? Deeds = null, string? Species = null);

/// <param name="Growth">Two attributes: +1 at each Rank after the first; +1 at Ranks 3, 5, 7 and 9.</param>
/// <param name="Effects">Party effects, by attribute ("str"…) or "hp", "mp".</param>
/// <param name="Hearsay">What people say of its condition. The condition itself is never shown.</param>
public sealed record JobDefinition(string Id, LocalizedText Name, IReadOnlyList<Stat> Growth, IReadOnlyDictionary<string, EffectSize> Effects,
    IReadOnlyList<string> Skills, IReadOnlyList<string> Fields, UnlockCondition Unlock, LocalizedText Hearsay, bool Civilian = false, bool Guarded = false);

/// <param name="Cost">MP: a base, then an amount per Rank. Null: nothing the engine makes the character pay.</param>
public sealed record SkillDefinition(string Id, LocalizedText Name, LocalizedText Description, IReadOnlyList<int>? Cost = null)
{
    public int CostAt(int rank) => Cost is null ? 0 : Cost[0] + Cost[1] * rank;
}

public enum ItemKind { Weapon, Armor, Extremity, Shield, Medicine, Goods }

public enum ArmorWeight { Light, Medium, Heavy }

/// <summary>An item of RULES.md, 8. Prices in copper, what a shop asks.</summary>
public sealed record ItemDefinition(string Id, ItemKind Kind, LocalizedText Name, long Price)
{
    public int Tier { get; init; }
    public int Die { get; init; }
    /// <summary>Kind of weapon ("sword", "staff"…): what skills and deeds look at.</summary>
    public string? Weapon { get; init; }
    public int Accuracy { get; init; }
    /// <summary>Strikes from the back row (spears).</summary>
    public bool Reach { get; init; }
    public bool Ranged { get; init; }
    public bool TwoHanded { get; init; }
    public ArmorWeight Weight { get; init; }
    /// <summary>A tower shield: Defense as its Tier, for Dragon Knights only.</summary>
    public bool Tower { get; init; }
    /// <summary>"head", "hands" or "feet".</summary>
    public string? Slot { get; init; }
    /// <summary>Medicine: dice of HP or MP given back, end of Poisoned.</summary>
    public string? Hp { get; init; }
    public string? Mp { get; init; }
    public bool Cures { get; init; }

    /// <summary>The medicine an Herbalist makes of this plant (Make Remedy).</summary>
    public string? Remedy { get; init; }

    /// <summary>The slot of the body it takes, null when it is not worn.</summary>
    public string? BodySlot => Kind switch
    {
        ItemKind.Weapon => Slots.Weapon,
        ItemKind.Armor => Slots.Body,
        ItemKind.Shield => Slots.OffHand,
        ItemKind.Extremity => Slot,
        _ => null,
    };
}

public static class Slots
{
    public const string Weapon = "weapon", OffHand = "offHand", Body = "body", Head = "head", Hands = "hands", Feet = "feet";

    public static readonly IReadOnlyList<(string Id, LocalizedText Name)> All =
    [
        (Weapon, new("Arme", "Weapon")), (OffHand, new("Main secondaire", "Off hand")), (Body, new("Corps", "Body")),
        (Head, new("Tête", "Head")), (Hands, new("Mains", "Hands")), (Feet, new("Pieds", "Feet")),
    ];
}

public enum MonsterSkillKind
{
    /// <summary>A circle, then at the end of the round (Rank)d6 + Rank that ignores Defense.</summary>
    Bolt,
    /// <summary>One target loses its next action.</summary>
    Web,
    /// <summary>An ordinary attack that reaches the back row, and that a Wall does not stop.</summary>
    Shot,
    /// <summary>An ordinary attack that poisons on a hit.</summary>
    PoisonStrike,
    /// <summary>One target makes a Normal VIT check or is Poisoned.</summary>
    Poison,
    /// <summary>One target makes a Normal VIT check or falls Asleep.</summary>
    Sleep,
}

/// <param name="On">Used on 1 to this number of a d10, at the start of the turn; at least 4 from floor 12 (<see cref="MonsterStats.SkillOn"/>).</param>
public sealed record MonsterSkill(MonsterSkillKind Kind, Element? Element = null, int On = 2);

/// <summary>What the boss of a species has of its own; null members: as the species.</summary>
public sealed record BossTraits(MonsterSkill? Skill = null, string? Drop = null, int Evasion = 0, bool StaysPut = false, bool CriticalTriples = false,
    bool DodgesSpells = false, int? PoisonFrom = null);

/// <param name="PoisonFrom">Natural total from which its ordinary attacks poison; null: never.</param>
/// <param name="RareUpTo">Highest d100 that leaves the rare drop (from 2: 1 is the monster card).</param>
public sealed record MonsterSpecies(string Id, LocalizedText Name)
{
    public MonsterKind Kind { get; init; }
    /// <summary>1: floors 1 to 11; 2: floors 12 to 22.</summary>
    public int Band { get; init; } = 1;
    public int FirstFloor => MonsterStats.FloorsPerBand * (Band - 1) + 1;
    /// <summary>Deepest floor it walks: the last of its band and the three below.</summary>
    public int LastFloor => MonsterStats.FloorsPerBand * Band + 3;
    /// <summary>Attacks the back row when there is one (Cave Bat).</summary>
    public bool TargetsBack { get; init; }
    public IReadOnlyList<Element> Weaknesses { get; init; } = [];
    public IReadOnlyList<Element> Resistances { get; init; } = [];
    public int HitPoints { get; init; }
    public int Damage { get; init; }
    public int Evasion { get; init; }
    public int Defense { get; init; }
    public bool NoDefense { get; init; }
    public bool Flees { get; init; }
    public MonsterSkill? Skill { get; init; }
    public int? PoisonFrom { get; init; }
    public string? Drop { get; init; }
    public string? RareDrop { get; init; }
    public int RareUpTo { get; init; } = 11;
    public BossTraits? Boss { get; init; }
}

/// <summary>A species at a level, boss or not: every number of RULES.md, 11.</summary>
public sealed record MonsterStats(MonsterSpecies Species, int Level, bool Boss)
{
    public const string BossPrefix = "boss-";
    public const int MinimumLevel = 1;
    public const int FloorsPerBand = 11;
    /// <summary>The deepest floor whose own species is written.</summary>
    public const int DeepestFloor = 22;
    /// <summary>A species still walks the three floors below its own.</summary>
    public const int MaximumLevel = DeepestFloor + 3;

    /// <summary>The most monsters a fight of a floor holds, all species together: 1 + log2 of the floor, rounded down. Absolute (RULES.md, 10.2).</summary>
    public static int MaximumInFight(int floor) => 1 + int.Log2(floor);

    /// <summary>"kobold-digger-2", "boss-walking-bramble-1": the id written in adventures.</summary>
    public string Id => $"{(Boss ? BossPrefix : "")}{Species.Id}-{Level}";

    /// <summary>"Kobold fouisseur", "Ronce marcheuse (boss)": no level, which nobody can see.</summary>
    public LocalizedText Name => Boss ? LocalizedText.Create(l => $"{Species.Name[l]} (boss)") : Species.Name;

    public int Rank => Ranks.Of(Level);
    public int HitPoints => (24 + 2 * Level + Species.HitPoints) * (Boss ? 6 : 1);
    public int Accuracy => 4 + Rank;
    public int Evasion => 10 + Rank + Species.Evasion + (Boss ? Species.Boss?.Evasion ?? 0 : 0);
    public int Defense => Species.NoDefense ? 0 : Rank + Species.Defense + (Boss ? 1 : 0);
    /// <summary>Added to (Rank)d6.</summary>
    public int DamageBonus => Rank + 3 + Species.Damage;
    public int Attacks => Boss ? Level >= 12 ? 3 : 2 : 1;
    /// <summary>Its other checks, against the players' difficulties.</summary>
    public int CheckBonus => 3 + Rank;
    public MonsterSkill? Skill => Boss && Species.Boss?.Skill is { } own ? own : Species.Skill;
    public int SkillOn => Math.Max(Skill?.On ?? 0, Level >= 12 ? 4 : 2);
    public int? PoisonFrom => Boss && Species.Boss?.PoisonFrom is { } from ? from : Species.PoisonFrom;
    public bool Flees => Species.Flees && !(Boss && Species.Boss is { StaysPut: true });
    public string? Drop => Boss && Species.Boss?.Drop is { } own ? own : Species.Drop;

    /// <summary>10 × (level + 4), ten times as much for a boss.</summary>
    public int Experience => 10 * (Level + 4) * (Boss ? 10 : 1);

    public LocalizedText Describe() => LocalizedText.Create(l => l.Pick(
        $"{Name[l]}, étage {Level} ({HitPoints} PV, {Experience} PX)", $"{Name[l]}, floor {Level} ({HitPoints} HP, {Experience} XP)"));
}

public static class Ranks
{
    /// <summary>1 + level ÷ 10.</summary>
    public static int Of(int level) => 1 + level / 10;

    /// <summary>What a party effect of <paramref name="size"/> is worth for a job of this Rank.</summary>
    public static int Effect(EffectSize size, int rank)
    {
        int band = rank <= 3 ? 0 : rank <= 6 ? 1 : 2;
        return size switch
        {
            EffectSize.Slight => band == 2 ? 2 : 1,
            EffectSize.Small => 1 + band,
            EffectSize.Medium => 2 + band,
            _ => 3 + band,
        };
    }

    /// <summary>XP from level <paramref name="level"/> to the next.</summary>
    public static int ExperienceToNext(int level) => level * (50 + level * level);
}
