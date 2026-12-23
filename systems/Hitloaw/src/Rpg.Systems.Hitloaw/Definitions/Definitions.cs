using Rpg.Localization;

namespace Rpg.Systems.Hitloaw.Definitions;

/// <summary>The six attributes (RULES.md, 2). Short names: the JSON content and the saves write them.</summary>
public enum Stat { Str, Vit, Agi, Dex, Int, Spi }

/// <summary>The elements of magic: four on the first floors, then the Grand Mage's Thunder and Ice (RULES.md, 6.3).</summary>
public enum Element { Fire, Water, Wind, Earth, Thunder, Ice }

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
/// <param name="Jobs">So many other jobs unlocked (the Jobless).</param>
public sealed record UnlockCondition(IReadOnlyDictionary<string, int>? Levels = null, IReadOnlyList<string>? Deeds = null, string? Species = null, int? Jobs = null);

/// <param name="Growth">Two attributes: +1 at each Rank after the first; +1 at Ranks 3, 5, 7 and 9.</param>
/// <param name="Effects">Party effects, by attribute ("str"…) or "hp", "mp".</param>
/// <param name="Hearsay">What people say of its condition. The condition itself is never shown.</param>
public sealed record JobDefinition(string Id, LocalizedText Name, IReadOnlyList<Stat> Growth, IReadOnlyDictionary<string, EffectSize> Effects,
    IReadOnlyList<string> Skills, IReadOnlyList<string> Fields, UnlockCondition Unlock, LocalizedText Hearsay, bool Civilian = false, bool Guarded = false)
{
    /// <summary>One of the jobs that can wear heavy armor.</summary>
    public bool HeavyArmor { get; init; }
    /// <summary>The fixed size of its Item Box: so many boxes of so many identical items. The Explorer's follows the level.</summary>
    public int? ItemBox { get; init; }
    /// <summary>Its Item Box follows the level like the Explorer's, never below <see cref="ItemBox"/> (the Master Blacksmith).</summary>
    public bool ItemBoxGrows { get; init; }
    /// <summary>The size of its Item Box at this level.</summary>
    public int ItemBoxAt(int level) => ItemBox is not { } size ? level : ItemBoxGrows ? Math.Max(size, level) : size;
    /// <summary>A secret job (docs/SECRETS.md): never in a list, a prompt or an error shown to the player; only the Oracle gives it.</summary>
    public bool Secret { get; init; }
    /// <summary>What a native dreams when its condition is met: a clue, never the name.</summary>
    public LocalizedText? Dream { get; init; }
    /// <summary>Receives only half of the XP (the Hero).</summary>
    public bool HalfExperience { get; init; }
    /// <summary>No growth of its own (the Jobless).</summary>
    public bool NoGrowth { get; init; }
}

/// <param name="Cost">MP: a base, then an amount per Rank. Null: nothing the engine makes the character pay.</param>
public sealed record SkillDefinition(string Id, LocalizedText Name, LocalizedText Description, IReadOnlyList<int>? Cost = null)
{
    public int CostAt(int rank) => Cost is null ? 0 : Cost[0] + Cost[1] * rank;
}

/// <summary>The headings of the rules in the player's glossary, in their order.</summary>
public enum RuleGroup { Checks, Character, Jobs, Combat, Magic, Conditions, Party, Loot, Society, Labyrinths, Isekai }

/// <summary>A term of the rules explained to the player (the glossary page; docs/GLOSSARY.md and RULES.md). The engine reads nothing in it.</summary>
/// <param name="Unknown">What no inhabitant knows of it, shown apart.</param>
/// <param name="Secret">Nobody in the world knows of the whole.</param>
public sealed record RuleDefinition(string Id, RuleGroup Group, LocalizedText Name, LocalizedText Description, LocalizedText? Unknown = null, bool Secret = false);

public enum ItemKind { Weapon, Armor, Extremity, Shield, Accessory, Medicine, Goods }

/// <summary>What a monster card gives a power to (RULES.md, 8.3).</summary>
public enum CardHost { Weapon, Armor, Accessory }

/// <summary>A monster card with a known power; its id is the species'. The other species' cards do nothing anyone knows of.</summary>
/// <param name="Mark">Ends the name of the item: "of the rabbit"; <paramref name="GreatMark"/> with a Kobold card.</param>
/// <param name="Price">What the power adds to the price of the item.</param>
/// <param name="Element">The element of its attack, or of the damage it softens.</param>
public sealed record CardDefinition(string Id, IReadOnlyList<CardHost> On, LocalizedText Mark, LocalizedText GreatMark, long Price, LocalizedText Description, Element? Element = null);

/// <param name="Great">Fused with a Kobold card.</param>
public sealed record ItemPower(CardDefinition Card, bool Great);

public enum ArmorWeight { Light, Medium, Heavy }

/// <summary>An item of RULES.md, 8. Prices in copper, what a shop asks.</summary>
public sealed record ItemDefinition(string Id, ItemKind Kind, LocalizedText Name, long Price)
{
    /// <summary>What a shop pays for it, in hundredths of its price.</summary>
    public int SalePercent { get; init; } = Rpg.Game.Rules.Trade.SalePercent;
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
    /// <summary>The 1d10 from which it ends one condition (all-purpose pill).</summary>
    public int? Remedies { get; init; }
    /// <summary>Elixir: all HP and MP, every condition.</summary>
    public bool Restores { get; init; }
    /// <summary>Ends Paralyzed.</summary>
    public bool Frees { get; init; }
    /// <summary>Growth drug: a level without its strength.</summary>
    public bool Grows { get; init; }
    /// <summary>Something to eat: what Fine Butchery finds more of.</summary>
    public bool Food { get; init; }

    /// <summary>Materials a Blacksmith forges it from, by item id; null: nobody forges it.</summary>
    public IReadOnlyDictionary<string, int>? Recipe { get; init; }
    /// <summary>Powers fused into it (<see cref="Catalog"/> builds these items from their id).</summary>
    public IReadOnlyList<ItemPower> Powers { get; init; } = [];
    /// <summary>A monster card: the species it comes from.</summary>
    public string? CardOf { get; init; }
    /// <summary>The Soul Card of a dead Outlaw, which the Knights pay for: their Rank; 0: not such a card.</summary>
    public int BountyRank { get; init; }
    /// <summary>A card no altar has read yet.</summary>
    public bool BlankCard { get; init; }

    /// <summary>What a card may be fused with it as; null: not equipment.</summary>
    public CardHost? Host => Kind switch
    {
        ItemKind.Weapon => CardHost.Weapon,
        ItemKind.Armor or ItemKind.Extremity or ItemKind.Shield => CardHost.Armor,
        ItemKind.Accessory => CardHost.Accessory,
        _ => null,
    };

    /// <summary>Card slots at most: the Tier, 5 at the end.</summary>
    public int MaximumCardSlots => Host is null ? 0 : Math.Min(Tier, 5);

    /// <summary>
    /// Card slots of an item found or made, by the 1d10 rolled for it: 1–6 none, 7–8 one, 9 two, 10 three (the maximum from Tier 4
    /// on), never more than the Tier allows.
    /// </summary>
    public int SlotsOn(int roll) => Math.Min(MaximumCardSlots, roll switch { <= 6 => 0, <= 8 => 1, 9 => 2, _ => Tier >= 4 ? MaximumCardSlots : 3 });

    /// <summary>The medicine an Herbalist makes of this plant (Make Remedy).</summary>
    public string? Remedy { get; init; }

    /// <summary>The slot of the body it takes, null when it is not worn.</summary>
    public string? BodySlot => Kind switch
    {
        ItemKind.Weapon => Slots.Weapon,
        ItemKind.Armor => Slots.Body,
        ItemKind.Shield => Slots.OffHand,
        ItemKind.Accessory => Slots.Accessory,
        ItemKind.Extremity => Slot,
        _ => null,
    };
}

public static class Slots
{
    public const string Weapon = "weapon", OffHand = "offHand", Body = "body", Head = "head", Hands = "hands", Feet = "feet", Accessory = "accessory";

    public static readonly IReadOnlyList<(string Id, LocalizedText Name)> All =
    [
        (Weapon, new("Arme", "Weapon")), (OffHand, new("Main secondaire", "Off hand")), (Body, new("Corps", "Body")),
        (Head, new("Tête", "Head")), (Hands, new("Mains", "Hands")), (Feet, new("Pieds", "Feet")), (Accessory, new("Accessoire", "Accessory")),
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
    /// <summary>A circle, then half of a bolt on every enemy. Every monster has it on a 5 from floor 23 (<see cref="MonsterStats.AreaFloor"/>).</summary>
    Area,
}

/// <param name="On">Used on 1 to this number of a d10, at the start of the turn; at least 4 from floor 12 (<see cref="MonsterStats.SkillOn"/>).</param>
public sealed record MonsterSkill(MonsterSkillKind Kind, Element? Element = null, int On = 2);

/// <summary>What the boss of a species has of its own; null members: as the species.</summary>
public sealed record BossTraits(MonsterSkill? Skill = null, string? Drop = null, int Evasion = 0, bool StaysPut = false, bool CriticalTriples = false,
    bool DodgesSpells = false, int? PoisonFrom = null, bool Grounded = false);

/// <summary>A species of monster: what it adds to the numbers any monster of its floor has (<see cref="MonsterStats"/>), and what only it does.</summary>
public sealed record MonsterSpecies(string Id, LocalizedText Name)
{
    public MonsterKind Kind { get; init; }
    /// <summary>1: floors 1 to 11; 2: floors 12 to 22; 3: floors 23 to 33. Its evolved form walks 33 floors deeper.</summary>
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
    /// <summary>Its Rank once more in Defense.</summary>
    public bool Sturdy { get; init; }
    /// <summary>Weapon damage halved.</summary>
    public bool SoftBody { get; init; }
    /// <summary>Melee attacks against it are unfavorable.</summary>
    public bool Flies { get; init; }
    /// <summary>Twice as many dice of damage.</summary>
    public bool Crushes { get; init; }
    public bool Flees { get; init; }
    public MonsterSkill? Skill { get; init; }
    /// <summary>Natural total from which its ordinary attacks poison; null: never.</summary>
    public int? PoisonFrom { get; init; }
    public string? Drop { get; init; }
    public string? RareDrop { get; init; }
    /// <summary>Highest d100 that leaves the rare drop (from 2: 1 is the monster card).</summary>
    public int RareUpTo { get; init; } = 11;
    public BossTraits? Boss { get; init; }
}

/// <summary>Someone or something to fight: a monster, or a person who follows the rules of characters.</summary>
public interface IFoe
{
    /// <summary>The id written in adventures.</summary>
    string Id { get; }
    LocalizedText Name { get; }
    int Level { get; }
    bool Boss { get; }
    /// <summary>What it is worth in a fight, on the scale of a monster's XP.</summary>
    int Strength { get; }
    LocalizedText Describe();
}

/// <summary>A person to fight: a job at a level ("outlaw-8"). They give no XP (RULES.md, 5: only monsters do).</summary>
public sealed record PersonFoe(JobDefinition Job, int Level) : IFoe
{
    /// <summary>As many as a party at most (RULES.md, 7.1).</summary>
    public const int MaximumInFight = 6;
    public const int MaximumLevel = 99;

    public string Id => $"{Job.Id}-{Level}";
    public LocalizedText Name => Job.Name;
    public bool Boss => false;
    /// <summary>A monster of level N is worth about a person of level N + 4 (RULES.md, 11).</summary>
    public int Strength => 10 * Level;
    public LocalizedText Describe() => LocalizedText.Create(l => l.Pick($"{Name[l]}, une personne de niveau {Level}", $"{Name[l]}, a person of level {Level}"));
}

/// <summary>
/// A species at a level, boss or not: every number of RULES.md, 11. From floor 34 on, its ordinary monsters have the evolved form of
/// the bosses of the first 33 floors (<see cref="Elder"/>), without their HP.
/// </summary>
/// <param name="Guardian">The heart guardian of a labyrinth: a boss with half as many HP again.</param>
public sealed record MonsterStats(MonsterSpecies Species, int Level, bool Boss, bool Guardian = false) : IFoe
{
    public int Strength => Experience;

    public const string BossPrefix = "boss-", GuardianPrefix = "guardian-";
    public const int MinimumLevel = 1;
    public const int FloorsPerBand = 11, Bands = 3;
    /// <summary>The first floor where every monster has an area attack; the first where the boss room holds two bosses.</summary>
    public const int AreaFloor = 23, ElderFloor = FloorsPerBand * Bands + 1;
    /// <summary>The deepest floor there is, as people suppose.</summary>
    public const int DeepestFloor = 99;

    /// <summary>The floors a species is at home on, 33 floors apart, and the three below: how many times 33 above <paramref name="floor"/>; null: it does not walk there.</summary>
    public static int? CycleOf(MonsterSpecies species, int floor)
    {
        int below = floor - species.FirstFloor, period = FloorsPerBand * Bands;
        return below >= 0 && floor <= DeepestFloor && below % period < FloorsPerBand + 3 ? below / period : null;
    }

    /// <summary>Whether a floor is one the species may give its name to: it is the newest species there.</summary>
    public static bool IsHome(MonsterSpecies species, int floor) => floor >= species.FirstFloor && floor <= DeepestFloor && (floor - species.FirstFloor) % (FloorsPerBand * Bands) < FloorsPerBand;

    /// <summary>The evolved form, met as an ordinary monster from floor 34 on.</summary>
    public bool Elder => !Boss && CycleOf(Species, Level) > 0;

    /// <summary>What sets the evolved form apart, boss or not.</summary>
    public BossTraits? Traits => Boss || Elder ? Species.Boss : null;

    /// <summary>The most bosses a boss room holds.</summary>
    public static int MaximumBosses(int floor) => floor >= ElderFloor ? 2 : 1;

    /// <summary>The most monsters a fight of a floor holds, all species together: 1 + log2 of the floor, rounded down. Absolute (RULES.md, 10.2).</summary>
    public static int MaximumInFight(int floor) => 1 + int.Log2(floor);

    /// <summary>"kobold-digger-2", "boss-walking-bramble-1": the id written in adventures.</summary>
    public string Id => $"{(Guardian ? GuardianPrefix : Boss ? BossPrefix : "")}{Species.Id}-{Level}";

    /// <summary>"Kobold fouisseur", "Ronce marcheuse (boss)": no level, which nobody can see.</summary>
    public LocalizedText Name => Guardian ? LocalizedText.Create(l => $"{Species.Name[l]} ({l.Pick("gardien du cœur", "heart guardian")})") : Boss ? LocalizedText.Create(l => $"{Species.Name[l]} (boss)")
        : Elder ? LocalizedText.Create(l => $"{Species.Name[l]} ({l.Pick("ancien", "elder")})") : Species.Name;

    public int Rank => Ranks.Of(Level);
    public int HitPoints => (24 + 2 * Level + Species.HitPoints) * (Guardian ? 9 : Boss ? 6 : 1);
    public int Accuracy => 4 + Rank;
    public int Evasion => 10 + Rank + Species.Evasion + (Traits?.Evasion ?? 0);
    public int Defense => Species.NoDefense ? 0 : Rank * (Species.Sturdy ? 2 : 1) + Species.Defense + (Boss ? 1 : 0);
    /// <summary>Dice of an ordinary attack.</summary>
    public int Dice => Rank * (Species.Crushes ? 2 : 1);
    public bool Flies => Species.Flies && Traits is not { Grounded: true };
    /// <summary>Added to (Rank)d6.</summary>
    public int DamageBonus => Rank + 3 + Species.Damage;
    public int Attacks => Boss ? Level >= 12 ? 3 : 2 : 1;
    /// <summary>Its other checks, against the players' difficulties.</summary>
    public int CheckBonus => 3 + Rank;
    public MonsterSkill? Skill => Traits?.Skill ?? Species.Skill;
    public int SkillOn => Math.Max(Skill?.On ?? 0, Level >= 12 ? 4 : 2);
    public int? PoisonFrom => Traits?.PoisonFrom ?? Species.PoisonFrom;
    public bool Flees => Species.Flees && Traits is not { StaysPut: true };
    public string? Drop => Traits?.Drop ?? Species.Drop;

    /// <summary>Charges left in the mana stone: half the square of the level, one at least, ten times as much for a boss.</summary>
    public int Charges => Math.Max(1, Level * Level / 2) * (Boss ? 10 : 1);

    /// <summary>10 × (level + 4), ten times as much for a boss.</summary>
    public int Experience => 10 * (Level + 4) * (Boss ? 10 : 1);

    public LocalizedText Describe() => LocalizedText.Create(l => l.Pick(
        $"{Name[l]}, étage {Level} ({HitPoints} PV, {Experience} PX)", $"{Name[l]}, floor {Level} ({HitPoints} HP, {Experience} XP)"));
}

public static class Ranks
{
    /// <summary>1 + level ÷ 10.</summary>
    public static int Of(int level) => 1 + level / 10;

    /// <summary>Tier of the equipment usual at a Rank (RULES.md, 8.2): what a Blacksmith of this Rank can forge.</summary>
    public static int UsualTier(int rank) => rank / 2 + 1;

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
