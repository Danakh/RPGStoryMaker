using System.Text.Json.Serialization;
using Rpg.Localization;
using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Conditions;

namespace Rpg.Systems.Srd521.Definitions;

public enum WeaponCategory
{
    Simple,
    Martial,
}

public enum WeaponProperty
{
    Ammunition,
    Finesse,
    Heavy,
    Light,
    Loading,
    Range,
    Reach,
    Thrown,
    TwoHanded,
    Versatile,
}

public enum WeaponMastery
{
    Cleave,
    Graze,
    Nick,
    Push,
    Sap,
    Slow,
    Topple,
    Vex,
}

public enum ArmorCategory
{
    Light,
    Medium,
    Heavy,
    Shield,
}

/// <summary>Anything that can be carried. The JSON "kind" property selects the concrete type.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(GearDefinition), "gear")]
[JsonDerivedType(typeof(ToolDefinition), "tool")]
[JsonDerivedType(typeof(WeaponDefinition), "weapon")]
[JsonDerivedType(typeof(ArmorDefinition), "armor")]
[JsonDerivedType(typeof(PackDefinition), "pack")]
public abstract record ItemDefinition
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    /// <summary>Price as written in the SRD, e.g. "15 gp".</summary>
    public required string Cost { get; init; }
    /// <summary>In pounds.</summary>
    public decimal Weight { get; init; }
    public LocalizedText? Description { get; init; }
    /// <summary>Other names the item goes by, in either language ("Potion de soins" for the Potion of Healing).</summary>
    public IReadOnlyList<string> Aliases { get; init; } = [];

    /// <summary>A magic item's rarity; null for a mundane item.</summary>
    public Rarity? Rarity { get; init; }

    /// <summary>
    /// Works only once attuned: equipping it attunes the character to it (3 items at most), putting it away ends the
    /// attunement (the game's simplification of "Attunement").
    /// </summary>
    public bool Attunement { get; init; }

    /// <summary>Worn without a hand (a cloak, a ring, boots): it can be equipped.</summary>
    public bool Worn { get; init; }

    /// <summary>What the item gives while equipped (and attuned when it asks for it): grants like those of features.</summary>
    public IReadOnlyList<Grant> Grants { get; init; } = [];

    /// <summary>
    /// What using the item does (a consumable: potion, flask, kit…; a wand or a staff casting a spell, a weapon with its own
    /// use like the Trident of Fish Command); null for an item with no rules effect of its own.
    /// </summary>
    public ItemUse? Use { get; init; }

    /// <summary>
    /// A magic item.s bonus to the attack and damage rolls made with it ("Weapon, +1, +2, or +3"; "Ammunition, +1, +2, or +3":
    /// the bonus of the piece shot).
    /// </summary>
    public int MagicBonus { get; init; }

    /// <summary>What a hit with it does besides its damage (a magic weapon, a piece of magic ammunition); empty for other items.</summary>
    public IReadOnlyList<HitEffect> OnHit { get; init; } = [];

    /// <summary>Charges of the item (a wand: 7); spent ones in <c>CharacterSheet.ItemUsesSpent</c>; 0 for an item without.</summary>
    public int Charges { get; init; }

    /// <summary>Charges regained at dawn ("1d6+1"); null: none.</summary>
    public string? ChargesRegain { get; init; }

    [JsonIgnore]
    public Money Price => Money.Parse(Cost);
}

/// <summary>A magic item's rarity ("Magic Item Rarities and Values").</summary>
public enum Rarity { Common, Uncommon, Rare, VeryRare, Legendary, Artifact }

public sealed record GearDefinition : ItemDefinition
{
    /// <summary>Hands the item takes when held (a torch, a lantern: 1); 0 for gear that is not held.</summary>
    public int Hands { get; init; }
    /// <summary>The light the item sheds once lit (held, or set down on the ground lit); null for gear giving none.</summary>
    public LightEmission? Light { get; init; }
    /// <summary>Pieces of ammunition in one item ("Arrows (20)": 20), shot one by one (see <c>Characters.Ammunition</c>); 0 for other gear.</summary>
    public int Pieces { get; init; }
    /// <summary>
    /// Magic ammunition ("Ammunition, +1, +2, or +3"): the id of the ordinary ammunition it stands for, so a weapon asking for
    /// that one shoots it (<c>Characters.Ammunition.Loaded</c>); null for ordinary ammunition and other gear.
    /// </summary>
    public string? AmmunitionFor { get; init; }
    /// <summary>
    /// A mount ("Mounts and Other Animals"): its carrying capacity in pounds; null for other gear. Owned like an item (weight
    /// 0: it walks), it lets its owner ride on journeys (<c>Srd521PlayerCharacter.Ride</c>).
    /// </summary>
    public decimal? MountCapacity { get; init; }
    /// <summary>A mount that only a Small rider can ride (the Mastiff).</summary>
    public bool SmallRiders { get; init; }
    /// <summary>
    /// An extradimensional container (Bag of Holding: 500 pounds): carried, the weight it holds does not count (the game's
    /// reading: unequipped items up to that weight); null for other gear.
    /// </summary>
    public decimal? Holds { get; init; }
    /// <summary>
    /// A vehicle ("Tack, Harness, and Drawn Vehicles", "Airborne and Waterborne Vehicles"); null for other gear. Owned like an
    /// item, its weight is not carried (it rolls, sails or flies).
    /// </summary>
    public VehicleDefinition? Vehicle { get; init; }
}

/// <summary>
/// A vehicle of the SRD. A drawn vehicle (carriage, cart, chariot, sled, wagon) has no speed of its own: its travelers choose
/// a pace as normal, and the animal pulling it moves five times its carrying capacity. A large vehicle (airship, ships) has
/// its speed in miles per hour: its travelers choose no pace (<c>Srd521Party.Ride</c>).
/// </summary>
public sealed record VehicleDefinition
{
    /// <summary>Pulled by animals ("Mounts and Cargo"): no speed of its own.</summary>
    public bool Drawn { get; init; }
    /// <summary>Speed of a large vehicle in miles per hour (the French SRD's km/h = mph × 1,5); null for a drawn vehicle.</summary>
    public decimal? Speed { get; init; }
    /// <summary>Minimum number of skilled hirelings crewing it.</summary>
    public int? Crew { get; init; }
    /// <summary>Small and Medium passengers in hammocks; null for none (the Galley).</summary>
    public int? Passengers { get; init; }
    /// <summary>Cargo in tons; null for none (the Rowboat).</summary>
    public decimal? CargoTons { get; init; }
    public int? ArmorClass { get; init; }
    public int? HitPoints { get; init; }
    /// <summary>Damage threshold ("Rules Glossary"); null for none.</summary>
    public int? DamageThreshold { get; init; }
    /// <summary>Flies (the Airship) rather than floats.</summary>
    public bool Flies { get; init; }
}

/// <summary>
/// The rules effect of a consumable item, used up by <see cref="Uses"/> uses (one item each). The JSON "effect" property
/// selects the concrete type.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "effect")]
[JsonDerivedType(typeof(HealItemUse), "heal")]
[JsonDerivedType(typeof(ThrownItemUse), "thrown")]
[JsonDerivedType(typeof(AntitoxinItemUse), "antitoxin")]
[JsonDerivedType(typeof(WeaponPoisonItemUse), "weaponPoison")]
[JsonDerivedType(typeof(PoisonItemUse), "poison")]
[JsonDerivedType(typeof(StabilizeItemUse), "stabilize")]
[JsonDerivedType(typeof(ScrollItemUse), "scroll")]
[JsonDerivedType(typeof(SpellItemUse), "spell")]
[JsonDerivedType(typeof(ResistanceItemUse), "resistance")]
[JsonDerivedType(typeof(LastingItemUse), "lasting")]
[JsonDerivedType(typeof(SpellSlotItemUse), "spellSlot")]
[JsonDerivedType(typeof(SaveItemUse), "save")]
[JsonDerivedType(typeof(SummonItemUse), "summon")]
[JsonDerivedType(typeof(InvisibilityItemUse), "invisibility")]
[JsonDerivedType(typeof(CallItemUse), "call")]
public abstract record ItemUse
{
    /// <summary>Uses of one item before it is used up (a Healer's Kit: 10).</summary>
    public int Uses { get; init; } = 1;
}

/// <summary>Drunk or eaten as a Bonus Action (Potion of Healing, Goodberry): the creature regains <see cref="Dice"/> Hit Points.</summary>
public sealed record HealItemUse(string Dice) : ItemUse
{
    /// <summary>This use as the common primitive.</summary>
    [JsonIgnore] public HealEffect Healing => new(Dice);
}

/// <summary>
/// Thrown in place of one attack of the Attack action at a creature within <see cref="RangeFeet"/> (Acid, Alchemist's Fire,
/// Holy Water, Oil): Dexterity saving throw (DC 8 + Dexterity modifier + Proficiency Bonus) or the effect.
/// </summary>
public sealed record ThrownItemUse : ItemUse
{
    public string? Damage { get; init; }
    public DamageType? DamageType { get; init; }
    public int RangeFeet { get; init; } = 20;
    /// <summary>Creature types the damage affects (Holy Water: Fiend, Undead); empty = every creature.</summary>
    public IReadOnlyList<string> CreatureTypes { get; init; } = [];
    /// <summary>The target starts burning (1d4 Fire damage at the start of each of its turns until put out).</summary>
    public bool Burning { get; init; }
    /// <summary>The target is covered in oil: the next Fire damage within 1 minute deals 5 Fire damage more.</summary>
    public bool Oil { get; init; }
    /// <summary>Whether the thrower must see the target (Oil does not say so).</summary>
    public bool Sight { get; init; } = true;
}

/// <summary>Drunk as a Bonus Action (Antitoxin): Advantage on saving throws to avoid or end the Poisoned condition for 1 hour.</summary>
public sealed record AntitoxinItemUse : ItemUse;

/// <summary>Coats a weapon as a Bonus Action (Basic Poison): its next Piercing or Slashing hit within 1 minute deals <see cref="Dice"/> Poison damage more.</summary>
public sealed record WeaponPoisonItemUse(string Dice) : ItemUse;

/// <summary>How a poison is delivered (SRD "Poison": contact, ingested, inhaled, injury).</summary>
public enum PoisonKind
{
    Contact,
    Ingested,
    Inhaled,
    /// <summary>Applied to a weapon or ammunition as a Bonus Action; a creature taking Piercing or Slashing damage from it is exposed.</summary>
    Injury,
}

/// <summary>When a poison asks its saving throw again.</summary>
public enum PoisonRepeat
{
    /// <summary>At the start of each of the creature's turns (Burnt Othur Fumes).</summary>
    TurnStart,
    /// <summary>At the end of each of the creature's turns (Crawler Mucus).</summary>
    TurnEnd,
    /// <summary>Every 24 hours (Pale Tincture).</summary>
    Day,
}

/// <summary>
/// One of the SRD's sample poisons ("Sample Poisons"): a creature subjected to it makes a Constitution saving throw against
/// <paramref name="Dc"/>; what a failure (and a success) does is data. Played on party characters by the GM's hazard action
/// (<c>Srd521PlayerCharacter.Poisons</c>), on enemies by a weapon coated with an injury poison (<c>Fight</c>).
/// </summary>
public sealed record PoisonItemUse(PoisonKind Type, int Dc) : ItemUse
{
    /// <summary>Poison damage of a failed save ("1d12").</summary>
    public string? Damage { get; init; }
    /// <summary>A successful save halves <see cref="Damage"/> (else it avoids it).</summary>
    public bool HalfOnSuccess { get; init; }
    /// <summary>A failed save gives the Poisoned condition, for <see cref="PoisonedMinutes"/> or <see cref="PoisonedHours"/>, or until the repeated saves end it.</summary>
    public bool Poisoned { get; init; }
    public int? PoisonedMinutes { get; init; }
    /// <summary>Hours rolled once (Torpor: "4d6").</summary>
    public string? PoisonedHours { get; init; }
    /// <summary>A condition the creature also has while Poisoned in this way (Paralyzed, Unconscious, Blinded).</summary>
    public Condition? While { get; init; }
    /// <summary><see cref="While"/> only when the save fails by at least this much (Spider's Sting: 5); 0 = on any failure.</summary>
    public int WhileFailedBy { get; init; }
    /// <summary>An Unconscious creature wakes up when another takes an action to shake it (it always wakes up on damage).</summary>
    public bool ShakenAwake { get; init; }
    /// <summary>The Speed is halved while Poisoned in this way (Torpor).</summary>
    public bool HalfSpeed { get; init; }
    /// <summary>The creature can't knowingly communicate a lie while Poisoned (Truth Serum): told to the GM.</summary>
    public bool NoLies { get; init; }
    /// <summary>When the save is made again after a failure; null: never.</summary>
    public PoisonRepeat? Repeat { get; init; }
    /// <summary>Poison damage of each failed repeated save ("1d6").</summary>
    public string? RepeatDamage { get; init; }
    /// <summary>Successful repeated saves that end the poison (Burnt Othur Fumes 3, Pale Tincture 7).</summary>
    public int RepeatSuccesses { get; init; } = 1;
    /// <summary>The damage the poison deals can't be healed while the creature remains Poisoned (Pale Tincture).</summary>
    public bool Unhealable { get; init; }
    /// <summary>No effect until the stroke of midnight, then the save (Midnight Tears); ending the Poisoned condition neutralizes it before.</summary>
    public bool Midnight { get; init; }
}

/// <summary>Utilize action (Healer's Kit): stabilizes an Unconscious creature at 0 Hit Points without a Wisdom (Medicine) check.</summary>
public sealed record StabilizeItemUse : ItemUse;

/// <summary>
/// A Spell Scroll ("Spell Scroll"): read to cast <paramref name="Spell"/> (a spell id) without a spell slot when it is on the
/// reader's spell list; it crumbles to dust once cast (<c>Magic.Spellcasting.PlanScroll</c>). Generated for every spell of
/// the catalog (<c>Characters.Crafting.ScrollItems</c>).
/// </summary>
public sealed record ScrollItemUse(string Spell) : ItemUse;

/// <summary>
/// A wand or a staff: one charge (<see cref="ItemDefinition.Charges"/>) casts <paramref name="Spell"/> (a spell id), whatever
/// the user's spell list; with the item's <paramref name="Dc"/> when it sets one, else the user's spell save DC.
/// </summary>
/// <remarks>
/// An item without <see cref="ItemDefinition.Charges"/> casts its spell at will (Hat of Disguise); one worn (<see cref="ItemDefinition.Worn"/>)
/// casts only while equipped.
/// </remarks>
/// <param name="AttackBonus">The item's own spell attack bonus (Circlet of Blasting: +5); null: the user's.</param>
/// <param name="SelfOnly">The spell can target only the user (Ring of Jumping).</param>
public sealed record SpellItemUse(string Spell, int? Dc = null, int? AttackBonus = null, bool SelfOnly = false) : ItemUse
{
    /// <summary>The other spells the item casts (Helm of Telepathy: Suggestion besides Detect Thoughts).</summary>
    public IReadOnlyList<string> OtherSpells { get; init; } = [];
    /// <summary>Each spell is cast from the item once, then not until the next dawn (Helm of Telepathy); the item has no charges.</summary>
    public bool OncePerDawn { get; init; }

    /// <summary>Every spell the item casts.</summary>
    [JsonIgnore]
    public IEnumerable<string> Spells => [Spell, .. OtherSpells];

    /// <summary>Whether the item casts <paramref name="spellId"/>.</summary>
    public bool Casts(string spellId) => Spell == spellId || OtherSpells.Contains(spellId);
}

/// <summary>
/// Drunk as a Bonus Action (Potion of Climbing, Potion of Water Breathing): <see cref="Grants"/> for <see cref="Minutes"/>
/// game minutes (item effect = the item's id on the sheet's clock, not ended by a rest).
/// </summary>
public sealed record LastingItemUse(int Minutes, IReadOnlyList<Grant> Grants) : ItemUse
{
    /// <summary>
    /// Used with the Magic action, and the item stays (Winged Boots: one of its charges; Broom of Flying: at will, the game's
    /// reading of "until you land": an hour aloft, then the Magic action again).
    /// </summary>
    public bool Magic { get; init; }
    /// <summary>Applied in that many minutes rather than drunk (Oil of Slipperiness: 10): never in a fight.</summary>
    public int ApplyMinutes { get; init; }
    /// <summary>
    /// What the item does poured on the ground in a fight instead (Oil of Slipperiness: the Grease spell's effect, as a Magic
    /// action, on the enemies in melee), a spell id; null: nothing.
    /// </summary>
    public string? Poured { get; init; }
}

/// <summary>
/// A Magic action (Pearl of Power): regains one expended spell slot of <see cref="MaxLevel"/> or lower (the highest one);
/// spends one of the item's charges.
/// </summary>
public sealed record SpellSlotItemUse(int MaxLevel) : ItemUse;

/// <summary>
/// An action (Magic, or Utilize for <see cref="Utilize"/>) forcing a saving throw (Pipes of Haunting, Gem of Brightness, Dust of
/// Sneezing and Choking): each creature affected makes a <paramref name="Ability"/> save against <paramref name="Dc"/> or takes
/// <see cref="Damage"/> (Horn of Blasting, Javelin of Lightning) and has <paramref name="Condition"/>, for 1 minute, repeating
/// the save at the end of each of its turns (a fight lasts less than that) unless the item says otherwise.
/// An item with charges spends one, another is used up unless it is <see cref="Reusable"/>.
/// </summary>
public sealed record SaveItemUse(Abilities.Ability Ability, int Dc, Conditions.Condition? Condition = null) : ItemUse
{
    public DamageEffect? Damage { get; init; }
    /// <summary>"Success: half as much damage only."</summary>
    public bool HalfOnSuccess { get; init; }
    /// <summary>When the condition ends by itself (Robe of Scintillating Colors), instead of the repeated save.</summary>
    public ConditionEnd? Until { get; init; }
    /// <summary>The condition has no repeated save (Prone, or the Horn of Blasting's Deafened for 1 minute: the rest of the fight).</summary>
    public bool NoRepeat { get; init; }
    /// <summary>The effect is a Cone of <see cref="RangeFeet"/>, not an Emanation (the game: every enemy within that distance either way).</summary>
    public bool Cone { get; init; }
    /// <summary>Used at will: the item has no charges and stays (Horn of Blasting, Thunderous Greatclub).</summary>
    public bool Reusable { get; init; }
    /// <summary>Chance out of 100 that the item explodes when used, dealing <see cref="ExplosionDamage"/> to the user (Horn of Blasting: 20).</summary>
    public int ExplosionPercent { get; init; }
    public DamageEffect? ExplosionDamage { get; init; }

    /// <summary>How far it reaches from the user, in feet (an Emanation, or the range of the single target).</summary>
    public int RangeFeet { get; init; } = 30;
    /// <summary>One creature the user can see (the Gem of Brightness's beam); otherwise every creature of the user's choice in range: the enemies.</summary>
    public bool SingleTarget { get; init; }
    /// <summary>The user and every creature in range, its own party included (Dust of Sneezing and Choking), not creatures of its choice.</summary>
    public bool Everyone { get; init; }
    /// <summary>Creature types that succeed on the save automatically (Construct, Elemental, Ooze, Plant, Undead).</summary>
    public IReadOnlyList<string> UnaffectedTypes { get; init; } = [];
    /// <summary>A creature that succeeds is immune to the item for 24 hours (the game keeps it for the fight).</summary>
    public bool ImmuneOnSuccess { get; init; }
    /// <summary>A creature that fails is choking too: 1 Exhaustion level at the end of each of its turns, all removed when the effect ends.</summary>
    public bool Choking { get; init; }
    /// <summary>The Utilize action (a dust thrown into the air) rather than the Magic action.</summary>
    public bool Utilize { get; init; }
    /// <summary>
    /// The item's other use against every enemy in a Cone of <see cref="RangeFeet"/> (the Gem of Brightness: 5 charges, a 30-foot
    /// Cone); null when it has none.
    /// </summary>
    public int? ConeCharges { get; init; }
    /// <summary>The Cone's length in feet.</summary>
    public int ConeFeet { get; init; } = 30;

    /// <summary>Whether a save repeated at the end of each turn ends the condition.</summary>
    [JsonIgnore] public bool Repeats => Condition is not null && Until is null && !NoRepeat;

    /// <summary>This use's save as the common primitive.</summary>
    [JsonIgnore]
    public SaveEffect Save => new(Ability, Dc)
    {
        Damage = Damage,
        HalfOnSuccess = HalfOnSuccess,
        Condition = Condition is { } condition ? new(condition) { Until = Until, RepeatSave = Repeats } : null,
        Magical = true,
    };
}

/// <summary>
/// A Utilize action (Dust of Disappearance, used up): the user and each creature within <see cref="RadiusFeet"/> (an Emanation)
/// have the Invisible condition for <see cref="Minutes"/> (rolled once, the same for all); it ends for a creature right after
/// it makes an attack roll, deals damage or casts a spell. In a fight, the creatures in melee with the user, enemies included;
/// outside fights, the party. On a party character it is the item's effect on the sheet's clock.
/// </summary>
public sealed record InvisibilityItemUse : ItemUse
{
    /// <summary>The duration in minutes, rolled ("2d4").</summary>
    public string Minutes { get; init; } = "2d4";
    public int RadiusFeet { get; init; } = 10;
}

/// <summary>
/// An action (Magic, or Utilize for <see cref="Utilize"/>) summoning a creature to the party's side (Elemental Gem, Bag of
/// Tricks, Staff of the Python): one of <paramref name="Creatures"/> (monster ids), rolled at random when there are several
/// (1d4, 1d8). It acts right after the user and is played by the tactics. The game keeps it for the fight only (the SRD's
/// durations — 1 hour, until the next dawn — outlast a fight; the GM narrates what follows). An item with charges spends one
/// (Bag of Tricks), another is used up (the gem breaks).
/// </summary>
public sealed record SummonItemUse(IReadOnlyList<string> Creatures) : ItemUse
{
    /// <summary>The Utilize action (a gem broken) rather than the Magic action.</summary>
    public bool Utilize { get; init; }
    /// <summary>
    /// The item becomes the creature and comes back when it does not die (Staff of the Python): back in the user's hands at
    /// the end of the fight, destroyed if the creature drops to 0 Hit Points.
    /// </summary>
    public bool Returns { get; init; }
}

/// <summary>
/// Pipes calling creatures (Pipes of the Sewers): played as a Magic action, with a Bonus Action spending 1 to
/// <see cref="MaxCharges"/> charges, each calling one <see cref="Creature"/> (a monster id). The game's reading in fights: a
/// called creature comes at once (enough rats are assumed nearby; the GM narrates otherwise) and makes the
/// <see cref="Ability"/> save against <see cref="Dc"/>: on a failure it fights at the user's side while the user plays the pipes
/// each round (the Magic action; a turn without leaves it free, and it goes), on a success it goes its way. While attuned,
/// <see cref="Indifferent"/> creatures (monster ids) don't attack the user unless the user attacked or harmed them.
/// </summary>
public sealed record CallItemUse(string Creature, Abilities.Ability Ability, int Dc) : ItemUse
{
    public int MaxCharges { get; init; } = 3;
    public IReadOnlyList<string> Indifferent { get; init; } = [];
}

/// <summary>Drunk as a Bonus Action (Potion of Resistance): Resistance to <paramref name="DamageType"/> for 1 hour.</summary>
public sealed record ResistanceItemUse(DamageType DamageType) : ItemUse;

/// <summary>A light source: Bright Light within <paramref name="Bright"/> feet, Dim Light for <paramref name="Dim"/> feet more.</summary>
public sealed record LightEmission(int Bright, int Dim)
{
    /// <summary>Game minutes it burns (a Torch: 60; a Lamp: 360 on its <see cref="Fuel"/>); null: it never runs out.</summary>
    public int? Minutes { get; init; }

    /// <summary>
    /// Id of the item it burns as fuel (Oil: one flask per <see cref="Minutes"/>); null with <see cref="Minutes"/>: the source
    /// itself is used up (a Torch, a Candle).
    /// </summary>
    public string? Fuel { get; init; }

    /// <summary>Invisible creatures and objects are visible in its Bright Light (Lantern of Revealing).</summary>
    public bool RevealsInvisible { get; init; }

    /// <summary>The light it sheds with its hood lowered (a Hooded Lantern: Dim Light in a 5-foot radius); null: it has no hood.</summary>
    public LightEmission? Hooded { get; init; }

    /// <summary>The farthest it lights, in feet (Bright then Dim).</summary>
    public int Reach => Bright + Dim;
}

public sealed record ToolDefinition : ItemDefinition
{
    /// <summary>Ability used with the tool, e.g. "dexterity" for Thieves' Tools.</summary>
    public Abilities.Ability? Ability { get; init; }
    /// <summary>Tools sharing a group (e.g. "gaming-set") can be offered as a single choice.</summary>
    public string? Group { get; init; }
    /// <summary>
    /// Skills used with the tool's checks (the game's reading of "Tool Proficiency": proficiency in one of them gives
    /// Advantage on a check with the tool the character is proficient with). The SRD names none.
    /// </summary>
    public IReadOnlyList<Abilities.Skill> Skills { get; init; } = [];
    /// <summary>
    /// What the tool crafts ("Craft"): item ids, "weapons:melee" / "weapons:ranged" / "armor:light|medium|heavy" for a whole
    /// category, "-id" to leave one out (<c>Characters.Crafting.Crafts</c>).
    /// </summary>
    public IReadOnlyList<string> Crafts { get; init; } = [];
}

public sealed record WeaponDefinition : ItemDefinition
{
    public required WeaponCategory Category { get; init; }
    public required bool Ranged { get; init; }
    /// <summary>Damage dice, e.g. "1d8". A flat value such as "1" is allowed (Blowgun).</summary>
    public required string Damage { get; init; }
    public required DamageType DamageType { get; init; }
    public IReadOnlyList<WeaponProperty> Properties { get; init; } = [];
    public WeaponMastery? Mastery { get; init; }
    /// <summary>Two-handed damage for Versatile weapons.</summary>
    public string? VersatileDamage { get; init; }
    /// <summary>Normal / long range in feet, for Thrown and Ammunition weapons.</summary>
    public int? RangeNormal { get; init; }
    public int? RangeLong { get; init; }
    /// <summary>Ammunition item consumed, e.g. "arrows".</summary>
    public string? AmmunitionId { get; init; }
    /// <summary>
    /// Kind of weapon this item is, when it is a variant of another weapon (an Arcane Focus staff is also a Quarterstaff).
    /// Weapon Mastery applies to kinds of weapons, so variants share their base weapon's mastery choice.
    /// </summary>
    public string? WeaponKind { get; init; }

    /// <summary>
    /// Extra damage a magic weapon deals on a hit, each entry with its condition: the first one that applies is dealt
    /// (Dwarven Thrower: 2d8 against a Giant, else 1d8). Empty for a weapon dealing only its own damage.
    /// </summary>
    public IReadOnlyList<WeaponExtraDamage> ExtraDamage { get; init; } = [];

    /// <summary>A higher bonus against some creature types (Mace of Smiting: +2 more against a Construct); null for none.</summary>
    public WeaponBonusAgainst? BonusAgainst { get; init; }

    [JsonIgnore]
    public string Kind => WeaponKind ?? Id;

    public bool Has(WeaponProperty property) => Properties.Contains(property);

    [JsonIgnore]
    public DiceExpression DamageExpression => DiceExpression.Parse(Damage);
}

/// <summary>What a magic weapon adds to its <see cref="ItemDefinition.MagicBonus"/> against creatures of <paramref name="CreatureTypes"/>.</summary>
public sealed record WeaponBonusAgainst(IReadOnlyList<string> CreatureTypes, int Bonus);

/// <summary>
/// Extra damage of a magic weapon on a hit (Flame Tongue: 2d6 Fire; Dragon Slayer: 3d6 of the weapon's own type against a
/// Dragon), rolled apart from the weapon's damage and resisted on its own (<c>Fight.MagicWeaponDamage</c>).
/// </summary>
/// <param name="Dice">Dice rolled on a hit ("2d6"), doubled on a Critical Hit like any damage dice.</param>
/// <param name="Type">Damage type; null for the weapon's own (Dragon Slayer, Giant Slayer, Vicious Weapon).</param>
public sealed record WeaponExtraDamage(string Dice, DamageType? Type = null)
{
    /// <summary>Creature types it hurts (Dragon Slayer: Dragon; Holy Avenger: Fiend and Undead); empty = every creature.</summary>
    public IReadOnlyList<string> CreatureTypes { get; init; } = [];

    /// <summary>Only on a hit with a ranged attack (Dwarven Thrower: the hammer thrown).</summary>
    public bool Ranged { get; init; }

    [JsonIgnore]
    public DiceExpression Expression => DiceExpression.Parse(Dice);
}

public sealed record ArmorDefinition : ItemDefinition
{
    public required ArmorCategory Category { get; init; }
    /// <summary>Base AC for armor; AC bonus for shields.</summary>
    public required int ArmorClass { get; init; }
    /// <summary>Whether the Dexterity modifier is added (light and medium armor).</summary>
    public bool AddDexterity { get; init; }
    /// <summary>Cap on the Dexterity bonus (2 for medium armor), null if uncapped.</summary>
    public int? MaxDexterityBonus { get; init; }
    public int? StrengthRequirement { get; init; }
    public bool StealthDisadvantage { get; init; }
}

public sealed record ItemQuantity(string ItemId, int Quantity = 1);

/// <summary>An equipment pack, unpacked into its contents when acquired.</summary>
public sealed record PackDefinition : ItemDefinition
{
    public required IReadOnlyList<ItemQuantity> Contents { get; init; }
}

/// <summary>One of the "choose A or B" starting equipment options of a class or background.</summary>
public sealed record EquipmentOption(string Id, IReadOnlyList<ItemQuantity> Items, string Gold)
{
    [JsonIgnore]
    public Money GoldAmount => Money.Parse(Gold);
}
