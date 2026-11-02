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
[JsonDerivedType(typeof(SpellcastingGrant), "spellcasting")]
[JsonDerivedType(typeof(SpellChoiceGrant), "spellChoice")]
[JsonDerivedType(typeof(SpellcastingAbilityChoiceGrant), "spellcastingAbilityChoice")]
[JsonDerivedType(typeof(KnownSpellGrant), "knownSpell")]
[JsonDerivedType(typeof(RitualAdeptGrant), "ritualAdept")]
[JsonDerivedType(typeof(ArcaneRecoveryGrant), "arcaneRecovery")]
[JsonDerivedType(typeof(ActionSurgeGrant), "actionSurge")]
[JsonDerivedType(typeof(TacticalMindGrant), "tacticalMind")]
[JsonDerivedType(typeof(CunningActionGrant), "cunningAction")]
[JsonDerivedType(typeof(ChannelDivinityGrant), "channelDivinity")]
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

/// <summary>
/// Class Spellcasting: <see cref="Ability"/> for the spells of <see cref="List"/> chosen through <see cref="SpellChoiceGrant"/>s
/// of the same list, and spell slots by character level: <see cref="Slots"/>[level - 1][0] = level 1 slots (the last row
/// applies to higher levels).
/// </summary>
public sealed record SpellcastingGrant(Ability Ability, string List, IReadOnlyList<IReadOnlyList<int>> Slots) : Grant
{
    /// <summary>Spell slots per spell level at character level <paramref name="level"/>.</summary>
    public IReadOnlyList<int> SlotsAt(int level) => Slots.Count == 0 ? [] : Slots[Math.Clamp(level, 1, Slots.Count) - 1];
}

/// <summary>Fighter Action Surge: one additional action on the PC's turn (not a Magic action); <see cref="Uses"/> per Short or Long Rest.</summary>
public sealed record ActionSurgeGrant(int Uses = 1) : Grant;

/// <summary>Fighter Tactical Mind: on a failed ability check, expend a Second Wind use to add 1d10 (the use is kept if the check still fails).</summary>
public sealed record TacticalMindGrant : Grant;

/// <summary>Rogue Cunning Action: Dash, Disengage or Hide as a Bonus Action.</summary>
public sealed record CunningActionGrant : Grant;

/// <summary>Cleric Channel Divinity (Divine Spark, Turn Undead): <see cref="Uses"/> per Long Rest, <see cref="ShortRestRecovery"/> regained on a Short Rest.</summary>
public sealed record ChannelDivinityGrant(int Uses, int ShortRestRecovery = 1) : Grant;

/// <summary>Wizard Ritual Adept: ritual spells of the spellbook can be cast as rituals without being prepared.</summary>
public sealed record RitualAdeptGrant : Grant;

/// <summary>Wizard Arcane Recovery: once per Long Rest, on a Short Rest, recover expended spell slots (combined level up to half the Wizard level, rounded up).</summary>
public sealed record ArcaneRecoveryGrant : Grant;

/// <summary>A spell always known (Elven Lineage cantrip), cast with the ability chosen by <see cref="AbilityChoiceId"/>.</summary>
public sealed record KnownSpellGrant(string Spell, string AbilityChoiceId) : Grant;

/// <summary>Base for grants requiring a player decision, stored in the character sheet under <see cref="ChoiceId"/>.</summary>
public abstract record ChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count) : Grant;

/// <summary>Choose skill proficiencies. An empty <see cref="From"/> means any skill.</summary>
public sealed record SkillChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, IReadOnlyList<Skill> From) : ChoiceGrant(ChoiceId, Prompt, Count);

/// <summary>Choose skills (among those the character is proficient in, and in <see cref="From"/> when given) to gain Expertise.</summary>
public sealed record ExpertiseChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, IReadOnlyList<Skill>? From = null) : ChoiceGrant(ChoiceId, Prompt, Count);

/// <summary>Choose a feat of a given category ("origin", "fightingStyle").</summary>
public sealed record FeatChoiceGrant(string ChoiceId, LocalizedText Prompt, string Category) : ChoiceGrant(ChoiceId, Prompt, 1);

/// <summary>Choose among named options, each bringing its own grants (Elven Lineage, Divine Order, gaming set…).</summary>
public sealed record OptionChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, IReadOnlyList<ChoiceOption> Options) : ChoiceGrant(ChoiceId, Prompt, Count);

/// <summary>Choose the spellcasting ability for the spells of a trait or feat (Magic Initiate, Elven Lineage).</summary>
public sealed record SpellcastingAbilityChoiceGrant(string ChoiceId, LocalizedText Prompt, IReadOnlyList<Ability> From) : ChoiceGrant(ChoiceId, Prompt, 1);

/// <summary>
/// Choose spells of <see cref="List"/> and <see cref="Level"/> (0 = cantrips).
/// </summary>
/// <param name="Spellbook">Wizard: the spells go to the spellbook (not prepared by themselves).</param>
/// <param name="FromChoice">The spells are chosen among the selection of another spell choice (Wizard: prepared from the spellbook).</param>
/// <param name="AbilityChoiceId">Spellcasting ability chosen by a <see cref="SpellcastingAbilityChoiceGrant"/>; else the class's (<see cref="SpellcastingGrant"/> of the list).</param>
/// <param name="FreeCast">Magic Initiate: each chosen spell can also be cast once per Long Rest without a spell slot.</param>
/// <param name="FromSpellbook">The spells are chosen among the whole spellbook (every <see cref="Spellbook"/> choice), once it is complete.</param>
/// <param name="UpToLevel">Spells of levels 1 to <see cref="Level"/> (not cantrips), instead of exactly <see cref="Level"/>.</param>
public sealed record SpellChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, string List, int Level,
    bool Spellbook = false, string? FromChoice = null, string? AbilityChoiceId = null, bool FreeCast = false, bool FromSpellbook = false,
    bool UpToLevel = false) : ChoiceGrant(ChoiceId, Prompt, Count)
{
    /// <summary>Whether <paramref name="spell"/> has the list and level this choice offers (other conditions aside).</summary>
    public bool Offers(SpellDefinition spell) =>
        spell.Lists.Contains(List) && (UpToLevel ? spell.Level >= 1 && spell.Level <= Level : spell.Level == Level);
}

public sealed record ChoiceOption(string Id, LocalizedText Name, LocalizedText? Description = null)
{
    public IReadOnlyList<Grant> Grants { get; init; } = [];
}
