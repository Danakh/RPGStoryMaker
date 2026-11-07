using System.Text.Json.Serialization;
using Rpg.Localization;
using Rpg.Core.Dice;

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

    [JsonIgnore]
    public Money Price => Money.Parse(Cost);
}

public sealed record GearDefinition : ItemDefinition
{
    /// <summary>Hands the item takes when held (a torch, a lantern: 1); 0 for gear that is not held.</summary>
    public int Hands { get; init; }
    /// <summary>The light the item sheds once lit (held, or set down on the ground lit); null for gear giving none.</summary>
    public LightEmission? Light { get; init; }
}

/// <summary>A light source: Bright Light within <paramref name="Bright"/> feet, Dim Light for <paramref name="Dim"/> feet more.</summary>
public sealed record LightEmission(int Bright, int Dim)
{
    /// <summary>The farthest it lights, in feet (Bright then Dim).</summary>
    public int Reach => Bright + Dim;
}

public sealed record ToolDefinition : ItemDefinition
{
    /// <summary>Ability used with the tool, e.g. "dexterity" for Thieves' Tools.</summary>
    public Abilities.Ability? Ability { get; init; }
    /// <summary>Tools sharing a group (e.g. "gaming-set") can be offered as a single choice.</summary>
    public string? Group { get; init; }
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

    [JsonIgnore]
    public string Kind => WeaponKind ?? Id;

    public bool Has(WeaponProperty property) => Properties.Contains(property);

    [JsonIgnore]
    public DiceExpression DamageExpression => DiceExpression.Parse(Damage);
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
