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
[JsonDerivedType(typeof(GrapplerGrant), "grappler")]
[JsonDerivedType(typeof(ResourcefulGrant), "resourceful")]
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
[JsonDerivedType(typeof(ImprovedCriticalGrant), "improvedCritical")]
[JsonDerivedType(typeof(RemarkableAthleteGrant), "remarkableAthlete")]
[JsonDerivedType(typeof(SteadyAimGrant), "steadyAim")]
[JsonDerivedType(typeof(DiscipleOfLifeGrant), "discipleOfLife")]
[JsonDerivedType(typeof(AlwaysPreparedSpellsGrant), "alwaysPreparedSpells")]
[JsonDerivedType(typeof(PreserveLifeGrant), "preserveLife")]
[JsonDerivedType(typeof(PotentCantripGrant), "potentCantrip")]
[JsonDerivedType(typeof(ElementalAffinityGrant), "elementalAffinity")]
[JsonDerivedType(typeof(EmpoweredEvocationGrant), "empoweredEvocation")]
[JsonDerivedType(typeof(SculptSpellsGrant), "sculptSpells")]
[JsonDerivedType(typeof(SorceryIncarnateGrant), "sorceryIncarnate")]
[JsonDerivedType(typeof(AbilityScoreIncreaseChoiceGrant), "abilityScoreIncreaseChoice")]
[JsonDerivedType(typeof(ExtraAttackGrant), "extraAttack")]
[JsonDerivedType(typeof(TacticalShiftGrant), "tacticalShift")]
[JsonDerivedType(typeof(CunningStrikeGrant), "cunningStrike")]
[JsonDerivedType(typeof(UncannyDodgeGrant), "uncannyDodge")]
[JsonDerivedType(typeof(SearUndeadGrant), "searUndead")]
[JsonDerivedType(typeof(MemorizeSpellGrant), "memorizeSpell")]
[JsonDerivedType(typeof(LevelUpReplacementGrant), "levelUpReplacement")]
[JsonDerivedType(typeof(RageGrant), "rage")]
[JsonDerivedType(typeof(UnarmoredDefenseGrant), "unarmoredDefense")]
[JsonDerivedType(typeof(SaveAdvantageGrant), "saveAdvantage")]
[JsonDerivedType(typeof(RecklessAttackGrant), "recklessAttack")]
[JsonDerivedType(typeof(SpeedBonusGrant), "speedBonus")]
[JsonDerivedType(typeof(FrenzyGrant), "frenzy")]
[JsonDerivedType(typeof(LayOnHandsGrant), "layOnHands")]
[JsonDerivedType(typeof(ChannelDivinityEffectGrant), "channelDivinityEffect")]
[JsonDerivedType(typeof(ColossusSlayerGrant), "colossusSlayer")]
[JsonDerivedType(typeof(HordeBreakerGrant), "hordeBreaker")]
[JsonDerivedType(typeof(AuraOfProtectionGrant), "auraOfProtection")]
[JsonDerivedType(typeof(AuraImmunityGrant), "auraImmunity")]
[JsonDerivedType(typeof(EscapeTheHordeGrant), "escapeTheHorde")]
[JsonDerivedType(typeof(MultiattackDefenseGrant), "multiattackDefense")]
[JsonDerivedType(typeof(TirelessGrant), "tireless")]
[JsonDerivedType(typeof(MartialArtsGrant), "martialArts")]
[JsonDerivedType(typeof(FocusPointsGrant), "focusPoints")]
[JsonDerivedType(typeof(UncannyMetabolismGrant), "uncannyMetabolism")]
[JsonDerivedType(typeof(DeflectAttacksGrant), "deflectAttacks")]
[JsonDerivedType(typeof(StunningStrikeGrant), "stunningStrike")]
[JsonDerivedType(typeof(OpenHandTechniqueGrant), "openHandTechnique")]
[JsonDerivedType(typeof(InnateSorceryGrant), "innateSorcery")]
[JsonDerivedType(typeof(SorceryPointsGrant), "sorceryPoints")]
[JsonDerivedType(typeof(MetamagicGrant), "metamagic")]
[JsonDerivedType(typeof(SorcerousRestorationGrant), "sorcerousRestoration")]
[JsonDerivedType(typeof(AgonizingBlastGrant), "agonizingBlast")]
[JsonDerivedType(typeof(RepellingBlastGrant), "repellingBlast")]
[JsonDerivedType(typeof(EldritchMindGrant), "eldritchMind")]
[JsonDerivedType(typeof(PactOfTheBladeGrant), "pactOfTheBlade")]
[JsonDerivedType(typeof(DarkOnesBlessingGrant), "darkOnesBlessing")]
[JsonDerivedType(typeof(BardicInspirationGrant), "bardicInspiration")]
[JsonDerivedType(typeof(FontOfInspirationGrant), "fontOfInspiration")]
[JsonDerivedType(typeof(JackOfAllTradesGrant), "jackOfAllTrades")]
[JsonDerivedType(typeof(CuttingWordsGrant), "cuttingWords")]
[JsonDerivedType(typeof(CountercharmGrant), "countercharm")]
[JsonDerivedType(typeof(LifedrinkerGrant), "lifedrinker")]
[JsonDerivedType(typeof(DarkOnesOwnLuckGrant), "darkOnesOwnLuck")]
[JsonDerivedType(typeof(PeerlessSkillGrant), "peerlessSkill")]
[JsonDerivedType(typeof(HurlThroughHellGrant), "hurlThroughHell")]
[JsonDerivedType(typeof(SuperiorInspirationGrant), "superiorInspiration")]
[JsonDerivedType(typeof(WildShapeGrant), "wildShape")]
[JsonDerivedType(typeof(WildShapeFormsChoiceGrant), "wildShapeForms")]
[JsonDerivedType(typeof(WildResurgenceGrant), "wildResurgence")]
[JsonDerivedType(typeof(LandsAidGrant), "landsAid")]
[JsonDerivedType(typeof(AtLevelGrant), "atLevel")]
[JsonDerivedType(typeof(BreathWeaponGrant), "breathWeapon")]
[JsonDerivedType(typeof(GiantAncestryGrant), "giantAncestry")]
[JsonDerivedType(typeof(LargeFormGrant), "largeForm")]
[JsonDerivedType(typeof(EnlargeGrant), "enlarge")]
[JsonDerivedType(typeof(PowerfulBuildGrant), "powerfulBuild")]
[JsonDerivedType(typeof(AdrenalineRushGrant), "adrenalineRush")]
[JsonDerivedType(typeof(RelentlessEnduranceGrant), "relentlessEndurance")]
[JsonDerivedType(typeof(ArmorClassBonusGrant), "armorClassBonus")]
[JsonDerivedType(typeof(UnarmoredArmorClassBonusGrant), "unarmoredArmorClassBonus")]
[JsonDerivedType(typeof(UnarmoredBaseArmorClassGrant), "unarmoredBaseArmorClass")]
[JsonDerivedType(typeof(MagicSaveAdvantageGrant), "magicSaveAdvantage")]
[JsonDerivedType(typeof(RangedArmorClassBonusGrant), "rangedArmorClassBonus")]
[JsonDerivedType(typeof(DisplacementGrant), "displacement")]
[JsonDerivedType(typeof(SpellcastingBonusGrant), "spellcastingBonus")]
[JsonDerivedType(typeof(SavingThrowBonusGrant), "savingThrowBonus")]
[JsonDerivedType(typeof(AbilityCheckBonusGrant), "abilityCheckBonus")]
[JsonDerivedType(typeof(AbilityScoreMinimumGrant), "abilityScoreMinimum")]
[JsonDerivedType(typeof(SkillAdvantageGrant), "skillAdvantage")]
[JsonDerivedType(typeof(InitiativeAdvantageGrant), "initiativeAdvantage")]
[JsonDerivedType(typeof(RangedWeaponDamageBonusGrant), "rangedWeaponDamageBonus")]
[JsonDerivedType(typeof(SwimSpeedGrant), "swimSpeed")]
[JsonDerivedType(typeof(ClimbSpeedGrant), "climbSpeed")]
[JsonDerivedType(typeof(FlySpeedGrant), "flySpeed")]
[JsonDerivedType(typeof(FreedomOfMovementGrant), "freedomOfMovement")]
[JsonDerivedType(typeof(BreathingGrant), "breathing")]
[JsonDerivedType(typeof(MinimumSpeedGrant), "minimumSpeed")]
[JsonDerivedType(typeof(SpellDamageImmunityGrant), "spellDamageImmunity")]
[JsonDerivedType(typeof(MissileSnaringGrant), "missileSnaring")]
[JsonDerivedType(typeof(DeathSaveMinimumGrant), "deathSaveMinimum")]
[JsonDerivedType(typeof(DoubleHitDieHealingGrant), "doubleHitDieHealing")]
[JsonDerivedType(typeof(InstinctivePounceGrant), "instinctivePounce")]
[JsonDerivedType(typeof(BrutalStrikeGrant), "brutalStrike")]
[JsonDerivedType(typeof(MindlessRageGrant), "mindlessRage")]
[JsonDerivedType(typeof(RetaliationGrant), "retaliation")]
[JsonDerivedType(typeof(IndomitableGrant), "indomitable")]
[JsonDerivedType(typeof(TacticalMasterGrant), "tacticalMaster")]
[JsonDerivedType(typeof(HeroicWarriorGrant), "heroicWarrior")]
[JsonDerivedType(typeof(EmpoweredStrikesGrant), "empoweredStrikes")]
[JsonDerivedType(typeof(EvasionGrant), "evasion")]
[JsonDerivedType(typeof(SelfRestorationGrant), "selfRestoration")]
[JsonDerivedType(typeof(HeightenedFocusGrant), "heightenedFocus")]
[JsonDerivedType(typeof(WholenessOfBodyGrant), "wholenessOfBody")]
[JsonDerivedType(typeof(ReliableTalentGrant), "reliableTalent")]
[JsonDerivedType(typeof(BlessedHealerGrant), "blessedHealer")]
[JsonDerivedType(typeof(DivineStrikeGrant), "divineStrike")]
[JsonDerivedType(typeof(PrimalStrikeGrant), "primalStrike")]
[JsonDerivedType(typeof(PotentSpellcastingGrant), "potentSpellcasting")]
[JsonDerivedType(typeof(DivineInterventionGrant), "divineIntervention")]
[JsonDerivedType(typeof(NaturalRecoveryGrant), "naturalRecovery")]
[JsonDerivedType(typeof(ConditionImmunityGrant), "conditionImmunity")]
[JsonDerivedType(typeof(ImprovedBlessedStrikesGrant), "improvedBlessedStrikes")]
[JsonDerivedType(typeof(ImprovedElementalFuryGrant), "improvedElementalFury")]
[JsonDerivedType(typeof(NaturesSanctuaryGrant), "naturesSanctuary")]
[JsonDerivedType(typeof(RadiantStrikesGrant), "radiantStrikes")]
[JsonDerivedType(typeof(RestoringTouchGrant), "restoringTouch")]
[JsonDerivedType(typeof(SmiteOfProtectionGrant), "smiteOfProtection")]
[JsonDerivedType(typeof(SuperiorHuntersPreyGrant), "superiorHuntersPrey")]
[JsonDerivedType(typeof(RelentlessHunterGrant), "relentlessHunter")]
[JsonDerivedType(typeof(NaturesVeilGrant), "naturesVeil")]
[JsonDerivedType(typeof(SuperiorHuntersDefenseGrant), "superiorHuntersDefense")]
[JsonDerivedType(typeof(AuraExpansionGrant), "auraExpansion")]
[JsonDerivedType(typeof(HolyNimbusGrant), "holyNimbus")]
[JsonDerivedType(typeof(PreciseHunterGrant), "preciseHunter")]
[JsonDerivedType(typeof(FeralSensesGrant), "feralSenses")]
[JsonDerivedType(typeof(FoeSlayerGrant), "foeSlayer")]
[JsonDerivedType(typeof(RelentlessRageGrant), "relentlessRage")]
[JsonDerivedType(typeof(ImprovedBrutalStrikeGrant), "improvedBrutalStrike")]
[JsonDerivedType(typeof(PersistentRageGrant), "persistentRage")]
[JsonDerivedType(typeof(IntimidatingPresenceGrant), "intimidatingPresence")]
[JsonDerivedType(typeof(StudiedAttacksGrant), "studiedAttacks")]
[JsonDerivedType(typeof(FleetStepGrant), "fleetStep")]
[JsonDerivedType(typeof(DeflectEnergyGrant), "deflectEnergy")]
[JsonDerivedType(typeof(DisciplinedSurvivorGrant), "disciplinedSurvivor")]
[JsonDerivedType(typeof(PerfectFocusGrant), "perfectFocus")]
[JsonDerivedType(typeof(ImprovedCunningStrikeGrant), "improvedCunningStrike")]
[JsonDerivedType(typeof(DeviousStrikesGrant), "deviousStrikes")]
[JsonDerivedType(typeof(OverchannelGrant), "overchannel")]
[JsonDerivedType(typeof(DragonWingsGrant), "dragonWings")]
[JsonDerivedType(typeof(BoonOfFateGrant), "boonOfFate")]
[JsonDerivedType(typeof(ArcaneApotheosisGrant), "arcaneApotheosis")]
[JsonDerivedType(typeof(SupremeHealingGrant), "supremeHealing")]
[JsonDerivedType(typeof(EvergreenWildShapeGrant), "evergreenWildShape")]
[JsonDerivedType(typeof(BeastSpellsGrant), "beastSpells")]
[JsonDerivedType(typeof(NatureMagicianGrant), "natureMagician")]
[JsonDerivedType(typeof(GreaterBrutalStrikeGrant), "greaterBrutalStrike")]
[JsonDerivedType(typeof(IndomitableMightGrant), "indomitableMight")]
[JsonDerivedType(typeof(AbilityScoreFlatIncreaseGrant), "abilityScoreFlatIncrease")]
[JsonDerivedType(typeof(SurvivorGrant), "survivor")]
[JsonDerivedType(typeof(QuiveringPalmGrant), "quiveringPalm")]
[JsonDerivedType(typeof(SuperiorDefenseGrant), "superiorDefense")]
[JsonDerivedType(typeof(ThiefsReflexesGrant), "thiefsReflexes")]
[JsonDerivedType(typeof(ElusiveGrant), "elusive")]
[JsonDerivedType(typeof(StrokeOfLuckGrant), "strokeOfLuck")]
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
/// Grappler: Punch and Grab (an Unarmed Strike that hits with the Attack action also grapples, once per turn), Advantage on
/// attack rolls against a creature it grapples, Fast Wrestler (dragging it costs no extra movement).
/// </summary>
public sealed record GrapplerGrant : Grant;

/// <summary>Human Resourceful: Heroic Inspiration whenever the character finishes a Long Rest.</summary>
public sealed record ResourcefulGrant : Grant;

/// <summary>
/// Fighter Second Wind: Bonus Action, regain 1d10 + Fighter level HP; <see cref="Uses"/> per Long Rest,
/// <see cref="ShortRestRecovery"/> expended uses regained on a Short Rest.
/// </summary>
/// <param name="UsesByLevel">Uses by character level ([level - 1], the last one applies to higher levels), instead of <see cref="Uses"/>.</param>
public sealed record SecondWindGrant(int Uses, int ShortRestRecovery = 0, IReadOnlyList<int>? UsesByLevel = null) : Grant
{
    public int UsesAt(int level) => UsesByLevel is { Count: > 0 } table ? table[Math.Clamp(level, 1, table.Count) - 1] : Uses;
}

/// <summary>
/// Class Spellcasting: <see cref="Ability"/> for the spells of <see cref="List"/> chosen through <see cref="SpellChoiceGrant"/>s
/// of the same list, and spell slots by character level: <see cref="Slots"/>[level - 1][0] = level 1 slots (the last row
/// applies to higher levels).
/// </summary>
/// <param name="ShortRest">Pact Magic: the spell slots are regained on a Short Rest too (kept apart from the multiclass table).</param>
/// <param name="Caster">How the class's levels count in the Multiclass Spellcaster table: all of them, or half (rounded up: Paladin, Ranger).</param>
public sealed record SpellcastingGrant(Ability Ability, string List, IReadOnlyList<IReadOnlyList<int>> Slots, bool ShortRest = false, CasterKind Caster = CasterKind.Full) : Grant
{
    /// <summary>The Multiclass Spellcaster table (SRD 5.2.1), spell slots per spell level by combined caster level 1 to 20.</summary>
    public static readonly IReadOnlyList<IReadOnlyList<int>> MulticlassSlots =
    [
        [2], [3], [4, 2], [4, 3], [4, 3, 2], [4, 3, 3], [4, 3, 3, 1], [4, 3, 3, 2], [4, 3, 3, 3, 1], [4, 3, 3, 3, 2],
        [4, 3, 3, 3, 2, 1], [4, 3, 3, 3, 2, 1], [4, 3, 3, 3, 2, 1, 1], [4, 3, 3, 3, 2, 1, 1], [4, 3, 3, 3, 2, 1, 1, 1], [4, 3, 3, 3, 2, 1, 1, 1],
        [4, 3, 3, 3, 2, 1, 1, 1, 1], [4, 3, 3, 3, 3, 1, 1, 1, 1], [4, 3, 3, 3, 3, 2, 1, 1, 1], [4, 3, 3, 3, 3, 2, 2, 1, 1],
    ];

    /// <summary>The class levels this class adds to the combined caster level.</summary>
    public int CasterLevels(int classLevel) => Caster == CasterKind.Half ? (classLevel + 1) / 2 : classLevel;

    /// <summary>Spell slots per spell level at character level <paramref name="level"/>.</summary>
    public IReadOnlyList<int> SlotsAt(int level) => Slots.Count == 0 ? [] : Slots[Math.Clamp(level, 1, Slots.Count) - 1];
}

/// <summary>Fighter Action Surge: one additional action on the PC's turn (not a Magic action); <see cref="Uses"/> per Short or Long Rest.</summary>
public sealed record ActionSurgeGrant(int Uses = 1) : Grant;

/// <summary>Fighter Tactical Mind: on a failed ability check, expend a Second Wind use to add 1d10 (the use is kept if the check still fails).</summary>
public sealed record TacticalMindGrant : Grant;

/// <summary>Rogue Cunning Action: Dash, Disengage or Hide as a Bonus Action.</summary>
public sealed record CunningActionGrant : Grant;

/// <summary>
/// Channel Divinity: <see cref="Uses"/> per Long Rest, <see cref="ShortRestRecovery"/> regained on a Short Rest, with the
/// class's <see cref="Effects"/> ("divineSpark", "turnUndead" for the Cleric; "divineSense" for the Paladin).
/// </summary>
public sealed record ChannelDivinityGrant(int Uses, int ShortRestRecovery = 1, IReadOnlyList<string>? Effects = null) : Grant;

/// <summary>One more Channel Divinity effect (Oath of Devotion: "sacredWeapon").</summary>
public sealed record ChannelDivinityEffectGrant(string Effect) : Grant;

/// <summary>Hunter's Prey, Colossus Slayer: once per turn, a weapon hit deals 1d8 more to a creature missing Hit Points.</summary>
public sealed record ColossusSlayerGrant : Grant;

/// <summary>Hunter's Prey, Horde Breaker: once per turn, after a weapon attack, another attack with it against a different creature next to the target.</summary>
public sealed record HordeBreakerGrant : Grant;

/// <summary>Paladin Aura of Protection: a 10-foot Emanation, the Charisma modifier (minimum +1) as a bonus to the saving throws of the Paladin and their allies in it.</summary>
public sealed record AuraOfProtectionGrant : Grant;

/// <summary>Aura of Devotion (Charmed), Aura of Courage (Frightened): Immunity to <see cref="Condition"/> for the Paladin and their allies in the Aura of Protection.</summary>
public sealed record AuraImmunityGrant(Condition Condition) : Grant;

/// <summary>Hunter's Defensive Tactics, Escape the Horde: Opportunity Attacks have Disadvantage against the character.</summary>
public sealed record EscapeTheHordeGrant : Grant;

/// <summary>Hunter's Defensive Tactics, Multiattack Defense: a creature that hits the character has Disadvantage on its other attack rolls against them this turn.</summary>
public sealed record MultiattackDefenseGrant : Grant;

/// <summary>Ranger Tireless: Temporary Hit Points (Magic action, Wisdom modifier uses per Long Rest), Exhaustion decreased by a Short Rest.</summary>
public sealed record TirelessGrant : Grant;

/// <summary>Paladin Radiant Strikes (level 11): a hit with a Melee weapon or an Unarmed Strike deals 1d8 more Radiant damage.</summary>
public sealed record RadiantStrikesGrant : Grant;

/// <summary>Paladin Restoring Touch (level 14): Lay On Hands can also remove a condition for 5 Hit Points of the pool each.</summary>
public sealed record RestoringTouchGrant : Grant;

/// <summary>Oath of Devotion Smite of Protection (level 15): casting Divine Smite gives the Aura of Protection Half Cover until the start of the Paladin's next turn.</summary>
public sealed record SmiteOfProtectionGrant : Grant;

/// <summary>Hunter Superior Hunter's Prey (level 11): once per turn, Hunter's Mark's extra damage also hits another creature near the marked one.</summary>
public sealed record SuperiorHuntersPreyGrant : Grant;

/// <summary>Ranger Relentless Hunter (level 13): taking damage can't break Concentration on Hunter's Mark.</summary>
public sealed record RelentlessHunterGrant : Grant;

/// <summary>Ranger Nature's Veil (level 14): Bonus Action, Invisible until the end of the next turn, Wisdom modifier uses per Long Rest.</summary>
public sealed record NaturesVeilGrant : Grant;

/// <summary>Hunter Superior Hunter's Defense (level 15): a Reaction to taking damage gives Resistance to that damage type until the end of the turn.</summary>
public sealed record SuperiorHuntersDefenseGrant : Grant;

// ───────────── Paladin and Ranger levels 16 to 20 ─────────────

/// <summary>Paladin Aura Expansion (level 18): the Aura of Protection is now a 30-foot Emanation instead of a 10-foot one.</summary>
public sealed record AuraExpansionGrant : Grant;

/// <summary>
/// Oath of Devotion Holy Nimbus (level 20): Bonus Action, once per Long Rest, for 10 minutes or until ended: Radiant damage
/// (Charisma modifier + Proficiency Bonus) to an enemy starting its turn in the Aura of Protection (<c>Combat/FightPaladinRanger16To20.cs</c>).
/// Not modeled: Advantage on a saving throw forced by a Fiend or Undead (the engine does not track who forces a save) and the
/// aura counting as sunlight (restoring the use by expending a level 5 spell slot is not modeled either).
/// </summary>
public sealed record HolyNimbusGrant : Grant;

/// <summary>Ranger Precise Hunter (level 17): Advantage on attack rolls against the creature marked by Hunter's Mark.</summary>
public sealed record PreciseHunterGrant : Grant;

/// <summary>Ranger Feral Senses (level 18): Blindsight with a range of 30 feet (light and Invisible creatures included).</summary>
public sealed record FeralSensesGrant : Grant;

/// <summary>Ranger Foe Slayer (level 20): Hunter's Mark's extra damage die is a d10 rather than a d6.</summary>
public sealed record FoeSlayerGrant : Grant;

/// <summary>Evoker Overchannel (level 14): deal maximum damage with a Wizard spell slot of levels 1–5 that deals damage; escalating Necrotic self-damage after the first use since the last Long Rest.</summary>
public sealed record OverchannelGrant : Grant;

/// <summary>Draconic Sorcery Dragon Wings (level 14): Bonus Action, a Fly Speed of 60 feet for 1 hour, once per Long Rest.</summary>
public sealed record DragonWingsGrant : Grant;

/// <summary>
/// Monk Martial Arts: without armor nor Shield, with Unarmed Strikes and Monk weapons (Simple Melee weapons, Martial Melee
/// weapons with the Light property): the Martial Arts die (by character level) in place of the normal damage, Dexterity
/// instead of Strength, and an Unarmed Strike as a Bonus Action.
/// </summary>
public sealed record MartialArtsGrant(IReadOnlyList<string> DieByLevel) : Grant
{
    public string DieAt(int level) => DieByLevel[Math.Clamp(level, 1, DieByLevel.Count) - 1];
}

/// <summary>Monk's Focus: as many Focus Points as the character level, all regained on a Short or Long Rest (Flurry of Blows, Patient Defense, Step of the Wind).</summary>
public sealed record FocusPointsGrant : Grant;

/// <summary>Monk Uncanny Metabolism: once per Long Rest, when rolling Initiative, regain every Focus Point and Martial Arts die + level Hit Points.</summary>
public sealed record UncannyMetabolismGrant : Grant;

/// <summary>Monk Deflect Attacks: a Reaction reduces the damage of an attack dealing Bludgeoning, Piercing or Slashing damage by 1d10 + Dexterity + level.</summary>
public sealed record DeflectAttacksGrant : Grant;

/// <summary>Monk Stunning Strike: once per turn, on a hit with a Monk weapon or an Unarmed Strike, 1 Focus Point: Constitution save or Stunned.</summary>
public sealed record StunningStrikeGrant : Grant;

/// <summary>Warrior of the Open Hand: Open Hand Technique on the hits of Flurry of Blows (Addle, Push, Topple).</summary>
public sealed record OpenHandTechniqueGrant : Grant;

/// <summary>Agonizing Blast: the Charisma modifier added to the damage of Eldritch Blast.</summary>
public sealed record AgonizingBlastGrant : Grant;

/// <summary>Repelling Blast: a Large or smaller creature hit by Eldritch Blast is pushed 10 feet away.</summary>
public sealed record RepellingBlastGrant : Grant;

/// <summary>Eldritch Mind: Advantage on Constitution saves to maintain Concentration.</summary>
public sealed record EldritchMindGrant : Grant;

/// <summary>Pact of the Blade: proficiency and Charisma for attacks with melee weapons (the bonded weapon: every melee weapon carried, simplification).</summary>
public sealed record PactOfTheBladeGrant : Grant;

/// <summary>Fiend Patron, Dark One's Blessing: reducing an enemy to 0 Hit Points gives Charisma modifier + Warlock level Temporary Hit Points.</summary>
public sealed record DarkOnesBlessingGrant : Grant;

/// <summary>Bard Bardic Inspiration: as many uses as the Charisma modifier (minimum 1) per Long Rest, the die by character level.</summary>
public sealed record BardicInspirationGrant(IReadOnlyList<string> DieByLevel) : Grant
{
    public string DieAt(int level) => DieByLevel[Math.Clamp(level, 1, DieByLevel.Count) - 1];
}

/// <summary>Bard Font of Inspiration: Bardic Inspiration is regained on a Short Rest too.</summary>
public sealed record FontOfInspirationGrant : Grant;

/// <summary>Bard Jack of All Trades: half the Proficiency Bonus on ability checks with a skill the character isn't proficient in.</summary>
public sealed record JackOfAllTradesGrant : Grant;

/// <summary>College of Lore Cutting Words: a Reaction and a Bardic Inspiration die subtracted from a creature's attack roll (the engine uses it when it can turn a hit into a miss).</summary>
public sealed record CuttingWordsGrant : Grant;

/// <summary>Bard Countercharm (level 7): a Reaction makes a failed save against a Charmed or Frightened effect be rerolled with Advantage (self or a creature within 30 feet).</summary>
public sealed record CountercharmGrant : Grant;

/// <summary>Lifedrinker invocation (Pact of the Blade, level 9): once per turn a pact weapon hit deals 1d6 more Necrotic damage and a Hit Point Die may be spent to heal.</summary>
public sealed record LifedrinkerGrant : Grant;

/// <summary>Fiend Patron Dark One's Own Luck (level 6): +1d10 to an ability check or saving throw, Charisma modifier (minimum 1) uses per Long Rest.</summary>
public sealed record DarkOnesOwnLuckGrant : Grant;

/// <summary>College of Lore Peerless Skill (level 14): a failed ability check or attack roll can be boosted with the Bardic Inspiration die, not spent when it still fails.</summary>
public sealed record PeerlessSkillGrant : Grant;

/// <summary>Fiend Patron Hurl Through Hell (level 14): once per turn, planned for the next hit, a failed Charisma save deals 8d10 Psychic damage (unless the target is a Fiend) and Incapacitates it until the end of the Warlock's next turn; one use per Long Rest.</summary>
public sealed record HurlThroughHellGrant : Grant;

/// <summary>Bard Superior Inspiration (level 18): when Initiative is rolled, Bardic Inspiration uses are regained up to 2 if fewer than that.</summary>
public sealed record SuperiorInspirationGrant : Grant;

/// <summary>Druid Wild Shape: <see cref="Uses"/> per Long Rest, <see cref="ShortRestRecovery"/> regained on a Short Rest.</summary>
public sealed record WildShapeGrant(int Uses = 2, int ShortRestRecovery = 1) : Grant;

/// <summary>Druid Wild Shape known forms: <see cref="ChoiceGrant.Count"/> Beasts of the catalog up to Challenge Rating <see cref="MaxChallenge"/>.</summary>
public sealed record WildShapeFormsChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, string MaxChallenge) : ChoiceGrant(ChoiceId, Prompt, Count);

/// <summary>Druid Wild Resurgence: with no Wild Shape use left, a spell slot gives one.</summary>
public sealed record WildResurgenceGrant : Grant;

/// <summary>Circle of the Land, Land's Aid: a Wild Shape use, a 10-foot Sphere within 60 feet: Constitution save, 2d6 Necrotic damage (half on a success), and 2d6 Hit Points to one creature.</summary>
public sealed record LandsAidGrant : Grant;

/// <summary>Sorcerer Innate Sorcery: <see cref="Uses"/> per Long Rest, a Bonus Action for 1 minute (+1 spell save DC, Advantage on spell attacks).</summary>
public sealed record InnateSorceryGrant(int Uses = 2) : Grant;

/// <summary>Sorcerer Font of Magic: as many Sorcery Points as the character level, regained on a Long Rest.</summary>
public sealed record SorceryPointsGrant : Grant;

/// <summary>A Metamagic option known (option of the Metamagic choice): "quickened", "empowered"…</summary>
public sealed record MetamagicGrant(string Option) : Grant;

/// <summary>Sorcerer Sorcerous Restoration: once per Long Rest, a Short Rest regains up to half the level in Sorcery Points.</summary>
public sealed record SorcerousRestorationGrant : Grant;

/// <summary>Paladin Lay On Hands: a pool of <see cref="PerLevel"/> × the level Hit Points, refilled by a Long Rest.</summary>
public sealed record LayOnHandsGrant(int PerLevel = 5) : Grant;

/// <summary>Champion Improved Critical: weapon attacks and Unarmed Strikes score a Critical Hit on <see cref="Minimum"/> or more on the d20.</summary>
public sealed record ImprovedCriticalGrant(int Minimum = 19) : Grant;

/// <summary>Champion Remarkable Athlete: Advantage on Initiative rolls and Strength (Athletics) checks.</summary>
public sealed record RemarkableAthleteGrant : Grant;

/// <summary>Rogue Steady Aim: as a Bonus Action, without having moved this turn, Advantage on the next attack roll this turn; Speed 0 until the end of the turn.</summary>
public sealed record SteadyAimGrant : Grant;

/// <summary>Life Domain Disciple of Life: a spell cast with a spell slot that restores Hit Points restores 2 + the slot's level more.</summary>
public sealed record DiscipleOfLifeGrant : Grant;

/// <summary>
/// Spells always prepared (domain spells), with the spellcasting ability of <see cref="List"/>, from character level
/// <see cref="Level"/>; a spell already known is not added twice.
/// </summary>
/// <param name="FreeCast">Each spell can also be cast once per Long Rest without a spell slot (Paladin's Smite, Faithful Steed).</param>
/// <param name="FreeCastsByLevel">Casts without a spell slot per Long Rest by character level, instead of one (Ranger's Favored Enemy).</param>
/// <param name="AtWill">The spells can be cast without a spell slot at will (Eldritch Invocations).</param>
public sealed record AlwaysPreparedSpellsGrant(string List, IReadOnlyList<string> Spells, int Level = 0, bool FreeCast = false, IReadOnlyList<int>? FreeCastsByLevel = null,
    bool AtWill = false, string? FreeCastPool = null, int FreeCastFromLevel = 0) : Grant
{
    public int FreeCastsAt(int level) => FreeCastsByLevel is { Count: > 0 } table ? table[Math.Clamp(level, 1, table.Count) - 1] : FreeCast ? 1 : 0;
}

/// <summary>Life Domain Preserve Life: a Channel Divinity use restores 5 × the Cleric level in Hit Points to Bloodied creatures, up to half their maximum.</summary>
public sealed record PreserveLifeGrant : Grant;

/// <summary>Evoker Potent Cantrip: a damaging cantrip that misses or is saved against still deals half its damage (no other effect).</summary>
public sealed record PotentCantripGrant : Grant;

/// <summary>Draconic Sorcery Elemental Affinity: Resistance to <see cref="DamageType"/>, and its Charisma modifier added to one damage roll of a spell that deals that type.</summary>
public sealed record ElementalAffinityGrant(DamageType DamageType) : Grant;

/// <summary>Evoker Empowered Evocation: the Intelligence modifier added to one damage roll of a Wizard spell of the Evocation school.</summary>
public sealed record EmpoweredEvocationGrant : Grant;

/// <summary>Evoker Sculpt Spells (Wizard level 6): 1 + the spell's level creatures are spared by an Evocation spell (<c>Combat/FightAreas.cs</c>).</summary>
public sealed record SculptSpellsGrant : Grant;

/// <summary>Sorcerer Sorcery Incarnate: Innate Sorcery for 2 Sorcery Points when no use is left, and two Metamagic options per spell while it is active.</summary>
public sealed record SorceryIncarnateGrant : Grant;

/// <summary>Sorcerer Arcane Apotheosis (level 20): while Innate Sorcery is active, one Metamagic option per turn costs no Sorcery Points.</summary>
public sealed record ArcaneApotheosisGrant : Grant;

/// <summary>Extra Attack: <see cref="Attacks"/> attacks instead of one whenever the character takes the Attack action.</summary>
public sealed record ExtraAttackGrant(int Attacks = 2) : Grant
{
    /// <summary>Only with the pact weapon (Thirsting Blade): both attacks of the Attack action with it.</summary>
    public bool PactWeapon { get; init; }
}

/// <summary>Fighter Tactical Shift: Second Wind used, the character can move up to half its Speed without provoking Opportunity Attacks.</summary>
public sealed record TacticalShiftGrant : Grant;

/// <summary>Rogue Cunning Strike: forgo Sneak Attack dice for an effect (Trip, Withdraw; Poison needs a Poisoner's Kit), save DC 8 + Dexterity + Proficiency Bonus.</summary>
public sealed record CunningStrikeGrant : Grant;

/// <summary>Rogue Uncanny Dodge: a Reaction halves the damage of an attack that hits (the engine uses it on the first hit).</summary>
public sealed record UncannyDodgeGrant : Grant;

/// <summary>Cleric Sear Undead: each Undead failing its save against Turn Undead takes (Wisdom modifier, minimum 1)d8 Radiant damage.</summary>
public sealed record SearUndeadGrant : Grant;

/// <summary>Wizard Memorize Spell: after a Short Rest, one prepared spell (level 1+) can be replaced by another one of the spellbook.</summary>
public sealed record MemorizeSpellGrant : Grant;

/// <summary>
/// Whenever the character gains a level, one prepared spell (<paramref name="Spells"/>: Bard, Sorcerer, Warlock), one cantrip of the
/// class (<paramref name="Cantrips"/>) and/or one Metamagic option (<paramref name="Metamagic"/>: Sorcerer) can be replaced.
/// </summary>
public sealed record LevelUpReplacementGrant(bool Spells = false, bool Cantrips = false, bool Metamagic = false) : Grant;

/// <summary>
/// Barbarian Rage: uses and Rage Damage bonus by character level ([level - 1], the last one applies to higher levels),
/// <see cref="ShortRestRecovery"/> use(s) regained on a Short Rest.
/// </summary>
public sealed record RageGrant(IReadOnlyList<int> UsesByLevel, IReadOnlyList<int> DamageByLevel, int ShortRestRecovery = 1) : Grant
{
    public int UsesAt(int level) => UsesByLevel[Math.Clamp(level, 1, UsesByLevel.Count) - 1];
    public int DamageAt(int level) => DamageByLevel[Math.Clamp(level, 1, DamageByLevel.Count) - 1];
}

/// <summary>Unarmored Defense: without armor, base AC 10 + Dexterity + <see cref="Ability"/> (Barbarian: Constitution, with a Shield allowed; Monk: Wisdom, no Shield).</summary>
public sealed record UnarmoredDefenseGrant(Ability Ability, bool Shield = true) : Grant;

/// <summary>Advantage on saving throws of <see cref="Ability"/> unless Incapacitated (Barbarian Danger Sense).</summary>
/// <param name="Always">Even while Incapacitated (Gnomish Cunning).</param>
public sealed record SaveAdvantageGrant(Ability Ability, bool Always = false) : Grant;

/// <summary>Barbarian Reckless Attack: Advantage on Strength attack rolls until the next turn, attacks against the character have Advantage.</summary>
public sealed record RecklessAttackGrant : Grant;

/// <summary>Speed increase (Barbarian Fast Movement: 10 feet without Heavy armor).</summary>
/// <param name="Unarmored">Only without armor nor Shield (Monk Unarmored Movement); <see cref="FeetByLevel"/> by character level.</param>
public sealed record SpeedBonusGrant(int Feet, bool NoHeavyArmor = false, bool Unarmored = false, IReadOnlyList<int>? FeetByLevel = null) : Grant
{
    public int FeetAt(int level) => FeetByLevel is { Count: > 0 } table ? table[Math.Clamp(level, 1, table.Count) - 1] : Feet;
}

/// <summary>Berserker Frenzy: Reckless Attack while raging, the first Strength hit of the turn deals (Rage Damage)d6 more.</summary>
public sealed record FrenzyGrant : Grant;

/// <summary>Barbarian Instinctive Pounce: entering a Rage also lets the character move up to half their Speed.</summary>
public sealed record InstinctivePounceGrant : Grant;

/// <summary>
/// Barbarian Brutal Strike: using Reckless Attack, one Strength attack roll forgoes its Advantage; on a hit it deals
/// <see cref="Dice"/>d10 more damage of the weapon's type and one Brutal Strike effect (Forceful Blow, Hamstring Blow).
/// </summary>
public sealed record BrutalStrikeGrant(int Dice = 1) : Grant;

/// <summary>Path of the Berserker Mindless Rage: Immunity to Charmed and Frightened while raging; entering the Rage ends them.</summary>
public sealed record MindlessRageGrant : Grant;

/// <summary>Path of the Berserker Retaliation: the Reaction answers damage from a creature within 5 feet with one melee attack.</summary>
public sealed record RetaliationGrant : Grant;

/// <summary>Fighter Indomitable: <see cref="Uses"/> per Long Rest, a failed saving throw is rerolled with a bonus equal to the Fighter level (the highest grant wins).</summary>
public sealed record IndomitableGrant(int Uses = 1) : Grant;

/// <summary>Fighter Tactical Master: an attack with a weapon whose mastery the character can use may swap it for Push, Sap or Slow.</summary>
public sealed record TacticalMasterGrant : Grant;

/// <summary>Champion Heroic Warrior: in a fight, Heroic Inspiration at the start of every turn begun without it.</summary>
public sealed record HeroicWarriorGrant : Grant;

/// <summary>Monk Empowered Strikes: an Unarmed Strike may deal Force damage in place of its normal type.</summary>
public sealed record EmpoweredStrikesGrant : Grant;

/// <summary>Evasion (Monk, Rogue): a Dexterity save against a half-damage effect gives no damage on a success and half on a failure (not Incapacitated).</summary>
public sealed record EvasionGrant : Grant;

/// <summary>Monk Self-Restoration: at the end of each turn, Charmed, Frightened or Poisoned ends; going without food and drink gives no Exhaustion.</summary>
public sealed record SelfRestorationGrant : Grant;

/// <summary>Monk Heightened Focus: Flurry of Blows makes three Unarmed Strikes, Patient Defense gives Temporary Hit Points, Step of the Wind carries a willing creature.</summary>
public sealed record HeightenedFocusGrant : Grant;

/// <summary>Warrior of the Open Hand Wholeness of Body: Bonus Action, a Martial Arts die + Wisdom modifier Hit Points, Wisdom modifier (minimum 1) uses per Long Rest.</summary>
public sealed record WholenessOfBodyGrant : Grant;

/// <summary>Rogue Reliable Talent: a d20 roll of 9 or lower counts as 10 on ability checks using a proficient skill or tool.</summary>
public sealed record ReliableTalentGrant : Grant;

/// <summary>
/// Barbarian Relentless Rage (level 11): dropping to 0 Hit Points while Raging, without dying outright, offers a DC 10
/// Constitution save (+5 each further use since the last rest) to set the Hit Points to twice the Barbarian level instead.
/// </summary>
public sealed record RelentlessRageGrant : Grant;

/// <summary>Barbarian Improved Brutal Strike (level 13): Staggering Blow and Sundering Blow join the Brutal Strike effect options.</summary>
public sealed record ImprovedBrutalStrikeGrant : Grant;

/// <summary>Barbarian Persistent Rage (level 15): once per Long Rest, rolling Initiative regains every Rage use; the Rage lasts 10 minutes without needing to be extended.</summary>
public sealed record PersistentRageGrant : Grant;

/// <summary>Path of the Berserker Intimidating Presence (level 14): a Bonus Action, once per Long Rest, frightens chosen creatures in a 30-foot Emanation (Wisdom save).</summary>
public sealed record IntimidatingPresenceGrant : Grant;

/// <summary>Fighter Studied Attacks (level 13): missing an attack against a creature gives Advantage on the next attack roll against it before the end of the Fighter's next turn.</summary>
public sealed record StudiedAttacksGrant : Grant;

/// <summary>Warrior of the Open Hand Fleet Step (level 11): a Bonus Action other than Step of the Wind lets the character also use Step of the Wind right after it.</summary>
public sealed record FleetStepGrant : Grant;

/// <summary>Monk Deflect Energy (level 13): Deflect Attacks works against an attack dealing any damage type, not only Bludgeoning, Piercing or Slashing.</summary>
public sealed record DeflectEnergyGrant : Grant;

/// <summary>Monk Disciplined Survivor (level 14): proficiency in every saving throw, and 1 Focus Point rerolls a failed save (the new roll stands).</summary>
public sealed record DisciplinedSurvivorGrant : Grant;

/// <summary>Monk Perfect Focus (level 15): rolling Initiative without using Uncanny Metabolism regains Focus Points up to 4 when at 3 or fewer.</summary>
public sealed record PerfectFocusGrant : Grant;

/// <summary>Rogue Improved Cunning Strike (level 11): up to two different Cunning Strike effects at once, each paying its own die cost.</summary>
public sealed record ImprovedCunningStrikeGrant : Grant;

/// <summary>Rogue Devious Strikes (level 14): Daze, Knock Out and Obscure join the Cunning Strike effect options.</summary>
public sealed record DeviousStrikesGrant : Grant;

// ───────────── Martial levels 16 to 20 ─────────────

/// <summary>Barbarian Improved Brutal Strike, greater (level 17): the extra damage becomes 2d10, and two different Brutal Strike effects can be used at once.</summary>
public sealed record GreaterBrutalStrikeGrant : Grant;

/// <summary>Barbarian Indomitable Might (level 18): the Strength score in place of a lower Strength check or saving throw total.</summary>
public sealed record IndomitableMightGrant : Grant;

/// <summary>
/// A flat, unconditional increase of named ability scores (not a player choice), each capped at <see cref="Maximum"/>: Barbarian
/// Primal Champion (Strength and Constitution +4, maximum 25), Monk Body and Mind (Dexterity and Wisdom +4, maximum 25).
/// </summary>
public sealed record AbilityScoreFlatIncreaseGrant(IReadOnlyList<Ability> Abilities, int Amount, int Maximum) : Grant;

/// <summary>Champion Survivor (Fighter level 18): Advantage on Death Saving Throws (18–20 counts as a natural 20), and Heroic Rally heals 5 plus the Constitution modifier at the start of a Bloodied turn.</summary>
public sealed record SurvivorGrant : Grant;

/// <summary>Warrior of the Open Hand Quivering Palm (level 17): 4 Focus Points on an Unarmed Strike hit start lethal vibrations, ended later (an action, or forgoing an attack) for 10d12 Force damage (Constitution save for half).</summary>
public sealed record QuiveringPalmGrant : Grant;

/// <summary>Monk Superior Defense (level 18): at the start of the turn, 3 Focus Points give Resistance to all damage but Force for 1 minute or until Incapacitated.</summary>
public sealed record SuperiorDefenseGrant : Grant;

/// <summary>Thief Thief's Reflexes (level 17): two turns during the first round of a fight, the second at Initiative minus 10.</summary>
public sealed record ThiefsReflexesGrant : Grant;

/// <summary>Rogue Elusive (level 18): no attack roll can have Advantage against the character unless they have the Incapacitated condition.</summary>
public sealed record ElusiveGrant : Grant;

/// <summary>Rogue Stroke of Luck (level 20): once per Short or Long Rest, a failed D20 Test is turned into a natural 20.</summary>
public sealed record StrokeOfLuckGrant : Grant;

/// <summary>Wizard Ritual Adept: ritual spells of the spellbook can be cast as rituals without being prepared.</summary>
public sealed record RitualAdeptGrant : Grant;

/// <summary>Wizard Arcane Recovery: once per Long Rest, on a Short Rest, recover expended spell slots (combined level up to half the Wizard level, rounded up).</summary>
public sealed record ArcaneRecoveryGrant : Grant;

/// <summary>A spell always known (Elven Lineage cantrip), cast with the ability chosen by <see cref="AbilityChoiceId"/>.</summary>
/// <param name="FreeCast">Cast once per Long Rest without a spell slot (Fiendish Legacy, Elven Lineage spells of levels 3 and 5); spell slots may be used too.</param>
/// <param name="ProficiencyUses">Cast without a spell slot as many times as the Proficiency Bonus per Long Rest instead of once (Forest Gnome).</param>
public sealed record KnownSpellGrant(string Spell, string AbilityChoiceId, bool FreeCast = false, bool ProficiencyUses = false) : Grant;

/// <summary>Grants that apply from character level <see cref="Level"/> (a species trait gaining a spell at levels 3 and 5, Large Form at level 5).</summary>
public sealed record AtLevelGrant(int Level, IReadOnlyList<Grant> Grants) : Grant;

/// <summary>
/// Dragonborn Breath Weapon: in place of one attack of the Attack action, a 15-foot Cone or a 30-foot Line, Dexterity save
/// (DC 8 + Constitution + Proficiency Bonus), 1d10 of <see cref="DamageType"/> (2d10 from level 5), half on a success;
/// as many uses as the Proficiency Bonus per Long Rest.
/// </summary>
public sealed record BreathWeaponGrant(DamageType DamageType) : Grant;

/// <summary>Goliath Giant Ancestry: the boon chosen ("cloud", "fire", "frost", "hill", "stone", "storm"), as many uses as the Proficiency Bonus per Long Rest.</summary>
public sealed record GiantAncestryGrant(string Boon) : Grant
{
    public static readonly IReadOnlyList<string> Boons = ["cloud", "fire", "frost", "hill", "stone", "storm"];
}

/// <summary>Goliath Large Form (level 5): a Bonus Action, once per Long Rest, Large for 10 minutes, Advantage on Strength checks, Speed +10 feet.</summary>
public sealed record LargeFormGrant : Grant;

/// <summary>
/// The "enlarge" effect of Enlarge/Reduce (Potion of Growth): one size category larger, Advantage on Strength checks and
/// Strength saving throws, 1d4 more damage with weapons and Unarmed Strikes.
/// </summary>
public sealed record EnlargeGrant : Grant;

/// <summary>Goliath Powerful Build: Advantage on checks to end the Grappled condition, carrying capacity as one size larger.</summary>
public sealed record PowerfulBuildGrant : Grant;

/// <summary>Orc Adrenaline Rush: Dash as a Bonus Action with Proficiency Bonus Temporary Hit Points; Proficiency Bonus uses per Short or Long Rest.</summary>
public sealed record AdrenalineRushGrant : Grant;

/// <summary>Orc Relentless Endurance: reduced to 0 Hit Points but not killed outright, drop to 1 instead; once per Long Rest.</summary>
public sealed record RelentlessEnduranceGrant : Grant;

/// <summary>A bonus to Armor Class (Cloak of Protection, Ring of Protection: +1).</summary>
public sealed record ArmorClassBonusGrant(int Bonus) : Grant;

/// <summary>A bonus to Armor Class while wearing no armor and using no Shield (Bracers of Defense: +2).</summary>
public sealed record UnarmoredArmorClassBonusGrant(int Bonus) : Grant;

/// <summary>
/// The base Armor Class while wearing no armor, the Dexterity modifier still added (Robe of the Archmagi: 15); the best
/// base of the character wins (Mage Armor, Unarmored Defense, this one).
/// </summary>
public sealed record UnarmoredBaseArmorClassGrant(int ArmorClass) : Grant;

/// <summary>
/// Advantage on saving throws against spells and other magical effects (Spellguard Shield, Mantle of Spell Resistance,
/// Robe of the Archmagi).
/// </summary>
public sealed record MagicSaveAdvantageGrant : Grant;

/// <summary>
/// A bonus to Armor Class against ranged attack rolls only (Arrow-Catching Shield: +2), played as a penalty on the
/// attacker's roll.
/// </summary>
public sealed record RangedArmorClassBonusGrant(int Bonus) : Grant;

/// <summary>
/// Cloak of Displacement: attack rolls against the wearer have Disadvantage; taking damage suppresses it until the start of
/// the wearer's next turn.
/// </summary>
public sealed record DisplacementGrant : Grant;

/// <summary>
/// A bonus to spell attack rolls and, with <paramref name="SaveDc"/>, to the spell save DC (Wand of the War Mage, Staff of
/// Power, Talisman of Pure Good: attack rolls only; Robe of the Archmagi: both).
/// </summary>
public sealed record SpellcastingBonusGrant(int Bonus, bool SaveDc = false) : Grant;

/// <summary>A bonus to every saving throw (Cloak of Protection, Stone of Good Luck: +1).</summary>
public sealed record SavingThrowBonusGrant(int Bonus) : Grant;

/// <summary>A bonus to every ability check (Stone of Good Luck: +1).</summary>
public sealed record AbilityCheckBonusGrant(int Bonus) : Grant;

/// <summary>An ability score of <see cref="Score"/> unless it is already higher (Gauntlets of Ogre Power: Strength 19).</summary>
public sealed record AbilityScoreMinimumGrant(Ability Ability, int Score) : Grant;

/// <summary>Advantage on ability checks with a skill (Boots of Elvenkind: Stealth).</summary>
public sealed record SkillAdvantageGrant(Skill Skill) : Grant;

/// <summary>Advantage on Initiative rolls (Sentinel Shield, Weapon of Warning).</summary>
public sealed record InitiativeAdvantageGrant : Grant;

/// <summary>A bonus to the damage of attacks with ranged weapons (Bracers of Archery: +2).</summary>
public sealed record RangedWeaponDamageBonusGrant(int Bonus) : Grant;

/// <summary>A Swim Speed of <see cref="Feet"/> (Ring of Swimming: 40), or equal to the Speed when null (Gloves of Swimming and Climbing); the highest wins.</summary>
public sealed record SwimSpeedGrant(int? Feet = null) : Grant;

/// <summary>A Climb Speed of <see cref="Feet"/>, or equal to the Speed when null (Slippers of Spider Climbing, Potion of Climbing); the highest wins.</summary>
public sealed record ClimbSpeedGrant(int? Feet = null) : Grant;

/// <summary>A Fly Speed of <see cref="Feet"/> (Winged Boots: 30, Broom of Flying: 50, the Fly spell: 60); the highest wins.</summary>
public sealed record FlySpeedGrant(int Feet) : Grant;

/// <summary>
/// The effect of the Freedom of Movement spell (Oil of Slipperiness): Difficult Terrain costs no extra movement, spells and
/// other magical effects can neither reduce the Speed nor give the Paralyzed or Restrained condition, and 5 feet of movement
/// end the Grappled condition (or nonmagical restraints) automatically.
/// </summary>
public sealed record FreedomOfMovementGrant : Grant;

/// <summary>
/// Breathing underwater (Cloak of the Manta Ray, Potion of Water Breathing), or normally in any environment when
/// <see cref="Anywhere"/> (Necklace of Adaptation): no suffocation hazard affects such a character.
/// </summary>
public sealed record BreathingGrant(bool Anywhere = false) : Grant;

/// <summary>
/// The Speed is at least <see cref="Feet"/> and is not reduced by Heavy armor nor by the carried weight (Boots of Striding
/// and Springing: 30 feet).
/// </summary>
public sealed record MinimumSpeedGrant(int Feet) : Grant;

/// <summary>Immunity to the damage of one spell (Brooch of Shielding: Magic Missile).</summary>
public sealed record SpellDamageImmunityGrant(string Spell) : Grant;

/// <summary>
/// Gloves of Missile Snaring: hit by a Ranged or Thrown weapon attack with a free hand, the Reaction reduces the damage by
/// 1d10 + the Dexterity modifier.
/// </summary>
public sealed record MissileSnaringGrant : Grant;

/// <summary>A Death Saving Throw of <see cref="Minimum"/> − 1 or lower counts as <see cref="Minimum"/> (Periapt of Wound Closure: 10).</summary>
public sealed record DeathSaveMinimumGrant(int Minimum) : Grant;

/// <summary>A Hit Point Die rolled to regain Hit Points restores twice as many (Periapt of Wound Closure).</summary>
public sealed record DoubleHitDieHealingGrant : Grant;

/// <summary>Base for grants requiring a player decision, stored in the character sheet under <see cref="ChoiceId"/>.</summary>
public abstract record ChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count) : Grant;

/// <summary>Choose skill proficiencies. An empty <see cref="From"/> means any skill.</summary>
public sealed record SkillChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, IReadOnlyList<Skill> From) : ChoiceGrant(ChoiceId, Prompt, Count);

/// <summary>Choose skills (among those the character is proficient in, and in <see cref="From"/> when given) to gain Expertise.</summary>
public sealed record ExpertiseChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, IReadOnlyList<Skill>? From = null) : ChoiceGrant(ChoiceId, Prompt, Count);

/// <summary>Choose a feat of a given category ("origin", "fightingStyle") or of several (<see cref="Categories"/>).</summary>
/// <param name="Scoped">
/// The choices of the chosen feat are stored under "<see cref="ChoiceGrant.ChoiceId"/>/&lt;the feat's choice id&gt;", so that a
/// repeatable feat (Ability Score Improvement, Skilled) can be taken again by another feat choice (Ability Score Improvement feature).
/// </param>
public sealed record FeatChoiceGrant(string ChoiceId, LocalizedText Prompt, string? Category = null, IReadOnlyList<string>? Categories = null, bool Scoped = false)
    : ChoiceGrant(ChoiceId, Prompt, 1)
{
    public IReadOnlyList<string> AllowedCategories => Categories ?? (Category is null ? [] : [Category]);
}

/// <summary>
/// Increase ability scores by <see cref="ChoiceGrant.Count"/> points in all (Ability Score Improvement: 2, as +2 to one or +1 to
/// two; Grappler: 1; the Epic Boon feats: 1, with <see cref="Maximum"/> 30), among <see cref="From"/> (null = any), without
/// going above <see cref="Maximum"/>. The selection lists one ability per point (the same ability twice = +2).
/// </summary>
/// <param name="ForOverwhelmingStrike">
/// Boon of Irresistible Offense: the ability this choice increases is also remembered as
/// <c>Characters.CharacterStats.IrresistibleOffenseAbility</c>, read by Overwhelming Strike's extra damage on a natural 20
/// (<c>Combat/FightEpicBoons.cs</c>).
/// </param>
public sealed record AbilityScoreIncreaseChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, IReadOnlyList<Ability>? From = null, int Maximum = 20,
    bool ForOverwhelmingStrike = false)
    : ChoiceGrant(ChoiceId, Prompt, Count)
{
    public IReadOnlyList<Ability> Abilities => From ?? AbilityScores.All;
}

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
/// <param name="School">Only spells of this school (Evocation Savant).</param>
/// <param name="Ability">Fixed spellcasting ability (Blessed Warrior: Cleric cantrips cast with Charisma).</param>
/// <param name="Ritual">Only spells with the Ritual tag (Pact of the Tome). <see cref="List"/> "any" = every class's list; several lists are separated by "|" ("cleric|druid|wizard": Magical Discoveries, Magical Secrets).</param>
/// <param name="IncludeCantrips">With <paramref name="UpToLevel"/>, cantrips too (Magical Discoveries: "a cantrip or a spell for which you have spell slots").</param>
/// <param name="AtWill">Wizard Spell Mastery: the chosen spell can be cast at its own level without a spell slot, at will.</param>
/// <param name="FreeCastShortRest">Wizard Signature Spells: like <see cref="FreeCast"/>, but the use also comes back on a Short Rest.</param>
/// <param name="ActionCastingTime">Only spells with a casting time of an action (Wizard Spell Mastery).</param>
public sealed record SpellChoiceGrant(string ChoiceId, LocalizedText Prompt, int Count, string List, int Level,
    bool Spellbook = false, string? FromChoice = null, string? AbilityChoiceId = null, bool FreeCast = false, bool FromSpellbook = false,
    bool UpToLevel = false, SpellSchool? School = null, Ability? Ability = null, bool Ritual = false, bool IncludeCantrips = false,
    bool AtWill = false, bool FreeCastShortRest = false, bool ActionCastingTime = false) : ChoiceGrant(ChoiceId, Prompt, Count)
{
    /// <summary>Whether <paramref name="spell"/> has the list, level and school this choice offers (other conditions aside).</summary>
    public bool Offers(SpellDefinition spell) =>
        (List == "any" || List.Split('|').Any(spell.Lists.Contains)) && (UpToLevel ? spell.Level >= (IncludeCantrips ? 0 : 1) && spell.Level <= Level : spell.Level == Level)
        && (School is null || spell.School == School) && (!Ritual || spell.Ritual) && (!ActionCastingTime || spell.CastingTime == SpellCastingTime.Action);
}

public enum CasterKind { Full, Half }

public sealed record ChoiceOption(string Id, LocalizedText Name, LocalizedText? Description = null)
{
    public IReadOnlyList<Grant> Grants { get; init; } = [];

    /// <summary>
    /// Features of the option gained at later levels (a subclass's features of levels 6 and up): walked once the option is
    /// chosen and the character's level reaches them. <see cref="Grants"/> are the ones of the level the option is chosen at.
    /// </summary>
    public IReadOnlyList<ClassFeatureDefinition> Features { get; init; } = [];
}

// ───────────── Epic Boons (level 19, Content/Data/feats.json category "epicBoon") ─────────────

/// <summary>
/// Boon of Fate, Improve Fate: 2d4 applied as a bonus to a party member's failed ability check or saving throw, or as a
/// penalty to an enemy's successful one, each within reach of turning it around; one use, regained when Initiative is
/// rolled (<c>Combat/Fight.cs</c>'s <c>Setup</c>, like Persistent Rage and Perfect Focus) or a Short or Long Rest ends
/// (<c>Combat/FightEpicBoons.cs</c>). The game's rule: not on attack rolls, and the SRD's 60-foot range is not enforced.
/// </summary>
public sealed record BoonOfFateGrant : Grant;

// Boon of Spell Recall is read straight from CharacterStats.Feats by Magic/Spellcasting.Cast (the SRD's 1d4 rolled whenever
// a level 1-4 spell slot is spent): it carries no grant of its own beyond the Ability Score Increase.
