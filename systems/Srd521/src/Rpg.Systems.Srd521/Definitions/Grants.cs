using System.Text.Json.Serialization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Localization;

namespace Rpg.Systems.Srd521.Definitions;

/// <summary>
/// A mechanical effect granted by a species trait, background, class feature or feat.
/// Grants are data (JSON "kind" discriminator) interpreted by <c>CharacterEvaluator</c>;
/// new rules are added as new grant kinds rather than as per-feature code.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(SkillProficiencyGrant), "skills")]
[JsonDerivedType(typeof(SavingThrowProficiencyGrant), "savingThrows")]
[JsonDerivedType(typeof(ArmorTrainingGrant), "armorTraining")]
[JsonDerivedType(typeof(WeaponProficiencyGrant), "weapons")]
[JsonDerivedType(typeof(ToolProficiencyGrant), "tools")]
[JsonDerivedType(typeof(SpeedGrant), "speed")]
[JsonDerivedType(typeof(DarkvisionGrant), "darkvision")]
[JsonDerivedType(typeof(HitPointsPerLevelGrant), "hitPointsPerLevel")]
[JsonDerivedType(typeof(DamageResistanceGrant), "resistance")]
[JsonDerivedType(typeof(SaveAdvantageAgainstConditionGrant), "saveAdvantageAgainst")]
[JsonDerivedType(typeof(RerollNaturalOnesGrant), "rerollNaturalOnes")]
[JsonDerivedType(typeof(ArmoredArmorClassBonusGrant), "armoredArmorClassBonus")]
[JsonDerivedType(typeof(SkillBonusFromAbilityGrant), "skillBonusFromAbility")]
[JsonDerivedType(typeof(FeatGrant), "feat")]
[JsonDerivedType(typeof(SkillChoiceGrant), "skillChoice")]
[JsonDerivedType(typeof(ExpertiseChoiceGrant), "expertiseChoice")]
[JsonDerivedType(typeof(FeatChoiceGrant), "featChoice")]
[JsonDerivedType(typeof(OptionChoiceGrant), "optionChoice")]
[JsonDerivedType(typeof(LanguagesGrant), "languages")]
[JsonDerivedType(typeof(LanguageChoiceGrant), "languageChoice")]
[JsonDerivedType(typeof(WeaponMasteryChoiceGrant), "weaponMasteryChoice")]
[JsonDerivedType(typeof(RangedAttackBonusGrant), "rangedAttackBonus")]
[JsonDerivedType(typeof(GreatWeaponFightingGrant), "greatWeaponFighting")]
[JsonDerivedType(typeof(TwoWeaponFightingGrant), "twoWeaponFighting")]
[JsonDerivedType(typeof(SneakAttackGrant), "sneakAttack")]
[JsonDerivedType(typeof(SecondWindGrant), "secondWind")]
[JsonDerivedType(typeof(InitiativeProficiencyGrant), "initiativeProficiency")]
[JsonDerivedType(typeof(SavageAttackerGrant), "savageAttacker")]
public abstract record Grant;

public sealed record SkillProficiencyGrant(IReadOnlyList<Skill> Skills) : Grant;

public sealed record SavingThrowProficiencyGrant(IReadOnlyList<Ability> Abilities) : Grant;

public sealed record ArmorTrainingGrant(IReadOnlyList<ArmorCategory> Categories) : Grant;

/// <param name="Categories">Whole categories (simple, martial).</param>
/// <param name="Weapons">Specific weapon ids.</param>
/// <param name="MartialWithAnyProperty">Martial weapons having at least one of these properties (Rogue: Finesse or Light).</param>
public sealed record WeaponProficiencyGrant(
    IReadOnlyList<WeaponCategory>? Categories = null,
    IReadOnlyList<string>? Weapons = null,
    IReadOnlyList<WeaponProperty>? MartialWithAnyProperty = null) : Grant;

public sealed record ToolProficiencyGrant(IReadOnlyList<string> Tools) : Grant;

/// <summary>Sets the base walking speed in feet (the highest grant wins).</summary>
public sealed record SpeedGrant(int Feet) : Grant;

/// <summary>Darkvision range in feet (the highest grant wins).</summary>
public sealed record DarkvisionGrant(int Feet) : Grant;

public sealed record HitPointsPerLevelGrant(int Amount) : Grant;

public sealed record DamageResistanceGrant(DamageType DamageType) : Grant;

/// <summary>Advantage on saving throws made to avoid or end a condition (Dwarven Resilience, Fey Ancestry, Brave).</summary>
public sealed record SaveAdvantageAgainstConditionGrant(Condition Condition) : Grant;

/// <summary>Halfling Luck.</summary>
public sealed record RerollNaturalOnesGrant : Grant;

/// <summary>Fighting Style: Defense (+1 AC while wearing armor).</summary>
public sealed record ArmoredArmorClassBonusGrant(int Bonus) : Grant;

/// <summary>Adds an ability modifier (with a minimum) to checks with some skills (Cleric Thaumaturge).</summary>
public sealed record SkillBonusFromAbilityGrant(IReadOnlyList<Skill> Skills, Ability Ability, int Minimum = 1) : Grant;

public sealed record FeatGrant(string FeatId) : Grant;

/// <summary>Fighting Style: Archery (bonus to attack rolls with Ranged weapons).</summary>
public sealed record RangedAttackBonusGrant(int Bonus) : Grant;

/// <summary>Fighting Style: Great Weapon Fighting (1s and 2s on damage dice of two-handed melee attacks count as 3s).</summary>
public sealed record GreatWeaponFightingGrant : Grant;

/// <summary>Fighting Style: Two-Weapon Fighting (ability modifier added to the extra attack of the Light property).</summary>
public sealed record TwoWeaponFightingGrant : Grant;

/// <summary>Rogue Sneak Attack: extra d6s once per turn, ceil(Rogue level / 2) dice.</summary>
public sealed record SneakAttackGrant : Grant;

/// <summary>Alert: Proficiency Bonus added to Initiative rolls. (Initiative Swap needs an ally: not relevant in solo play.)</summary>
public sealed record InitiativeProficiencyGrant : Grant;

/// <summary>Savage Attacker: once per turn, on a weapon hit, roll the weapon's damage dice twice and use either roll (the engine keeps the higher).</summary>
public sealed record SavageAttackerGrant : Grant;

/// <summary>
/// Fighter Second Wind: Bonus Action, regain 1d10 + Fighter level HP; <see cref="Uses"/> per Long Rest,
/// <see cref="ShortRestRecovery"/> expended uses regained on a Short Rest.
/// </summary>
public sealed record SecondWindGrant(int Uses, int ShortRestRecovery = 0) : Grant;

/// <summary>Base for grants requiring a player decision, stored in the character sheet under <see cref="ChoiceId"/>.</summary>
public abstract record ChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count) : Grant;

/// <summary>Choose skill proficiencies. An empty <see cref="From"/> means any skill.</summary>
public sealed record SkillChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, IReadOnlyList<Skill> From) : ChoiceGrant(ChoiceId, Prompt, Count);

/// <summary>Choose skills (among those the character is proficient in) to gain Expertise.</summary>
public sealed record ExpertiseChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count) : ChoiceGrant(ChoiceId, Prompt, Count);

/// <summary>Choose a feat of a given category ("origin", "fightingStyle").</summary>
public sealed record FeatChoiceGrant(string ChoiceId, LocalizedText Prompt, string Category) : ChoiceGrant(ChoiceId, Prompt, 1);

/// <summary>Choose among named options, each bringing its own grants (Elven Lineage, Divine Order, gaming set…).</summary>
public sealed record OptionChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, IReadOnlyList<ChoiceOption> Options) : ChoiceGrant(ChoiceId, Prompt, Count);

public sealed record ChoiceOption(string Id, LocalizedText Name, LocalizedText? Description = null)
{
    public IReadOnlyList<Grant> Grants { get; init; } = [];
}
