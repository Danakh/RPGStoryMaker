using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>A feature, trait or feat as displayed on the character sheet.</summary>
public sealed record FeatureEntry(LocalizedText Name, LocalizedText Description, LocalizedText Source);

/// <summary>A number of dice granted by a feature, e.g. Sneak Attack 1d6.</summary>
public sealed record FeatureDice(int Count, LocalizedText Source);

/// <summary>
/// A feature usable a limited number of times between rests. Expended uses are stored in <see cref="CharacterSheet.ExpendedUses"/>;
/// a Long Rest restores them all, a Short Rest <see cref="ShortRestRecovery"/> of them.
/// </summary>
public sealed record LimitedUse(string Id, LocalizedText Name, int Maximum, int ShortRestRecovery = 0);

/// <summary>A spell the character can cast: a cantrip, a prepared (or always prepared) spell.</summary>
/// <param name="FreeCastId">Limited use allowing one cast without a spell slot per Long Rest (Magic Initiate), if any.</param>
/// <param name="AtWill">Cast without a spell slot, at will (Eldritch Invocations such as Armor of Shadows).</param>
public sealed record CharacterSpell(SpellDefinition Spell, Ability Ability, LocalizedText Source, string? FreeCastId = null, bool AtWill = false)
{
    /// <summary>The spell attack bonus of the item casting it (Circlet of Blasting: +5); null: the caster's own.</summary>
    public int? FixedAttackBonus { get; init; }
}

public sealed record ArmorClassBreakdown(int Total, IReadOnlyList<D20Modifier> Parts);

/// <summary>Derived statistics of a character, computed by <see cref="CharacterEvaluator"/> from a sheet and the catalog.</summary>
public sealed partial class CharacterStats
{
    internal CharacterStats(CharacterSheet sheet, SpeciesDefinition species, BackgroundDefinition background, ClassDefinition @class)
    {
        Sheet = sheet;
        Species = species;
        Background = background;
        Class = @class;
        ProficiencyBonus = Proficiency.BonusForLevel(sheet.Level);
    }

    public CharacterSheet Sheet { get; }
    public SpeciesDefinition Species { get; }
    public BackgroundDefinition Background { get; }
    public ClassDefinition Class { get; }

    /// <summary>The character level (Proficiency Bonus, XP, cantrips): every class together.</summary>
    public int Level => Sheet.Level;

    /// <summary>The classes and their levels, the initial class first (one entry for a single-class character).</summary>
    public IReadOnlyList<(ClassDefinition Class, int Level)> Classes { get; internal set; } = [];

    /// <summary>The character's level in a class (0 when they have none): what class features count (Sneak Attack, Second Wind…).</summary>
    public int ClassLevel(string classId) => Classes.FirstOrDefault(c => c.Class.Id == classId).Level;

    /// <summary>Several classes.</summary>
    public bool Multiclassed => Classes.Count > 1;

    /// <summary>"Guerrier 3 / Magicien 2", or "Guerrier" for a single class (the level is told apart).</summary>
    public LocalizedText ClassLabel => Multiclassed
        ? LocalizedText.Create(l => string.Join(" / ", Classes.Select(c => $"{c.Class.Name[l]} {c.Level}")))
        : Class.Name;

    public int ProficiencyBonus { get; }
    public AbilityScores Abilities { get; internal set; } = null!;
    public Size Size { get; internal set; }
    public int Speed { get; internal set; }
    public int Darkvision { get; internal set; }
    public int MaxHitPoints { get; internal set; }
    /// <summary>Part of <see cref="MaxHitPoints"/> given by the Aid spell (lost when it ends).</summary>
    public int AidHitPoints { get; internal set; }
    public ArmorClassBreakdown ArmorClass { get; internal set; } = null!;

    public HashSet<Ability> SavingThrowProficiencies { get; } = [];
    public HashSet<Skill> SkillProficiencies { get; } = [];
    public HashSet<Skill> Expertise { get; } = [];
    public HashSet<ArmorCategory> ArmorTraining { get; } = [];
    public HashSet<WeaponCategory> WeaponCategories { get; } = [];
    public HashSet<string> WeaponIds { get; } = [];
    public HashSet<WeaponProperty> MartialWeaponsWithAnyProperty { get; } = [];
    /// <summary>Weapon kinds (see <see cref="WeaponDefinition.Kind"/>) whose mastery property the character can use.</summary>
    public HashSet<string> WeaponMasteries { get; } = [];
    public HashSet<string> ToolProficiencies { get; } = [];
    public HashSet<string> Languages { get; } = [];
    public HashSet<DamageType> Resistances { get; } = [];
    public Dictionary<Condition, LocalizedText> SaveAdvantageAgainst { get; } = [];
    public LocalizedText? RerollNaturalOnesSource { get; internal set; }
    public List<(SkillBonusFromAbilityGrant Grant, LocalizedText Source)> SkillBonuses { get; } = [];
    public List<string> Feats { get; } = [];

    /// <summary>Archery and similar bonuses to attack rolls with Ranged weapons.</summary>
    public List<D20Modifier> RangedAttackBonuses { get; } = [];
    public LocalizedText? GreatWeaponFightingSource { get; internal set; }
    public LocalizedText? TwoWeaponFightingSource { get; internal set; }
    public FeatureDice? SneakAttack { get; internal set; }
    public LocalizedText? SavageAttackerSource { get; internal set; }
    /// <summary>Grappler feat (Punch and Grab, Attack Advantage, Fast Wrestler).</summary>
    public LocalizedText? GrapplerSource { get; internal set; }
    /// <summary>Human Resourceful: Heroic Inspiration after each Long Rest.</summary>
    public LocalizedText? ResourcefulSource { get; internal set; }

    /// <summary>Bonuses to Initiative rolls besides Dexterity (Alert).</summary>
    public List<D20Modifier> InitiativeBonuses { get; } = [];

    /// <summary>Initiative modifier: Dexterity plus <see cref="InitiativeBonuses"/>.</summary>
    public int InitiativeModifier => AbilityModifier(Ability.Dexterity) + InitiativeBonuses.Sum(b => b.Value);

    public const string SecondWindId = "second-wind";
    public LimitedUse? SecondWind { get; internal set; }

    /// <summary>Every limited-use feature of the character: Second Wind, Action Surge, Channel Divinity, spell slots, free casts, Arcane Recovery.</summary>
    public IEnumerable<LimitedUse> LimitedUses =>
        new[] { SecondWind, ActionSurge, ChannelDivinity, Rage, LayOnHands, Indomitable, WholenessOfBody, Focus, UncannyMetabolism, InnateSorcery, SorceryPoints, SorcerousRestoration, BardicInspiration, WildShape,
            BreathWeapon, GiantAncestry, LargeForm, AdrenalineRush, RelentlessEndurance, PersistentRage, IntimidatingPresence, BoonOfFate }.Concat(SpellSlots).Concat(FreeCasts).Append(ArcaneRecovery)
            .Append(DarkOnesOwnLuck).Append(Tireless).Append(HurlThroughHell).Append(DragonWings).Append(StrokeOfLuck).OfType<LimitedUse>();

    public const string ActionSurgeId = "action-surge";
    /// <summary>Fighter Action Surge (level 2).</summary>
    public LimitedUse? ActionSurge { get; internal set; }

    /// <summary>Fighter Tactical Mind (level 2), when the character has it.</summary>
    public LocalizedText? TacticalMindSource { get; internal set; }

    /// <summary>Rogue Cunning Action (level 2), when the character has it.</summary>
    public LocalizedText? CunningActionSource { get; internal set; }

    /// <summary>Lowest natural d20 scoring a Critical Hit with weapons and Unarmed Strikes (20, or 19 with Improved Critical).</summary>
    public int CriticalMinimum { get; internal set; } = 20;

    /// <summary>Remarkable Athlete: Advantage on Initiative rolls and Strength (Athletics) checks.</summary>
    public LocalizedText? RemarkableAthleteSource { get; internal set; }

    /// <summary>Steady Aim (Bonus Action).</summary>
    public LocalizedText? SteadyAimSource { get; internal set; }

    /// <summary>Disciple of Life: healing spells cast with a slot restore 2 + the slot's level more.</summary>
    public LocalizedText? DiscipleOfLifeSource { get; internal set; }

    /// <summary>Preserve Life (Channel Divinity).</summary>
    public LocalizedText? PreserveLifeSource { get; internal set; }

    /// <summary>Potent Cantrip: half damage when a damaging cantrip misses or is saved against.</summary>
    public LocalizedText? PotentCantripSource { get; internal set; }

    /// <summary>Draconic Sorcery Elemental Affinity (Sorcerer level 6): the chosen damage type.</summary>
    public DamageType? ElementalAffinity { get; internal set; }

    /// <summary>Evoker Sculpt Spells (Wizard level 6).</summary>
    public LocalizedText? SculptSpellsSource { get; internal set; }

    /// <summary>Evoker Empowered Evocation (Wizard level 10).</summary>
    public LocalizedText? EmpoweredEvocationSource { get; internal set; }

    /// <summary>Sorcerer Sorcery Incarnate (level 7).</summary>
    public LocalizedText? SorceryIncarnateSource { get; internal set; }

    /// <summary>Sorcerer Arcane Apotheosis (level 20).</summary>
    public LocalizedText? ArcaneApotheosisSource { get; internal set; }

    /// <summary>Attacks made with the Attack action (2 with Extra Attack).</summary>
    public int AttacksPerAction { get; internal set; } = 1;

    /// <summary>Attacks of the Attack action made with the pact weapon (Thirsting Blade: 2); see <see cref="PactWeapon"/>.</summary>
    public int PactWeaponAttacks { get; internal set; } = 1;

    /// <summary>Attacks of the Attack action begun with <paramref name="weaponId"/>: Extra Attack, or Thirsting Blade with the pact weapon.</summary>
    public int AttacksWith(string? weaponId) => Characters.PactWeapon.IsPactWeapon(this, weaponId) ? Math.Max(AttacksPerAction, PactWeaponAttacks) : AttacksPerAction;

    /// <summary>Tactical Shift (Fighter level 5): a free move without Opportunity Attacks after Second Wind.</summary>
    public LocalizedText? TacticalShiftSource { get; internal set; }

    /// <summary>Cunning Strike (Rogue level 5).</summary>
    public LocalizedText? CunningStrikeSource { get; internal set; }

    /// <summary>Uncanny Dodge (Rogue level 5).</summary>
    public LocalizedText? UncannyDodgeSource { get; internal set; }

    /// <summary>Sear Undead (Cleric level 5).</summary>
    public LocalizedText? SearUndeadSource { get; internal set; }

    /// <summary>Memorize Spell (Wizard level 5).</summary>
    public LocalizedText? MemorizeSpellSource { get; internal set; }

    /// <summary>What can be replaced when a level is gained (union of the classes' <see cref="LevelUpReplacementGrant"/>s), or null.</summary>
    public LevelUpReplacementGrant? LevelUpReplacement { get; internal set; }

    public const string RageId = "rage";
    /// <summary>Barbarian Rage (uses) and its damage bonus.</summary>
    public LimitedUse? Rage { get; internal set; }
    public int RageDamage { get; internal set; }

    /// <summary>Unarmored Defense (Barbarian, Monk), with its source.</summary>
    public (UnarmoredDefenseGrant Grant, LocalizedText Source)? UnarmoredDefense { get; internal set; }

    /// <summary>The best base Armor Class an item gives while wearing no armor (Robe of the Archmagi: 15), with its source.</summary>
    public (int ArmorClass, LocalizedText Source)? UnarmoredBaseArmorClass { get; internal set; }

    /// <summary>Advantage on saving throws against spells and other magical effects (Spellguard Shield), with its source.</summary>
    public LocalizedText? MagicSaveAdvantageSource { get; internal set; }

    /// <summary>A bonus to Armor Class against ranged attacks only (Arrow-Catching Shield: +2), with its source.</summary>
    public (int Bonus, LocalizedText Source)? RangedArmorClassBonus { get; internal set; }

    /// <summary>Cloak of Displacement: attacks against the wearer have Disadvantage, with its source.</summary>
    public LocalizedText? DisplacementSource { get; internal set; }

    /// <summary>Bonuses to spell attack rolls (Wand of the War Mage, Staff of Power), with their sources.</summary>
    public List<D20Modifier> SpellAttackBonuses { get; } = [];

    /// <summary>A bonus to the spell save DC (Robe of the Archmagi).</summary>
    public int SpellSaveDcExtra { get; internal set; }

    /// <summary>Advantage on saving throws of an ability unless Incapacitated (Danger Sense).</summary>
    public Dictionary<Ability, LocalizedText> SaveAdvantages { get; } = [];

    /// <summary>Advantage on saving throws of an ability, always (Gnomish Cunning).</summary>
    public Dictionary<Ability, LocalizedText> AlwaysSaveAdvantages { get; } = [];

    /// <summary>Reckless Attack (Barbarian level 2).</summary>
    public LocalizedText? RecklessAttackSource { get; internal set; }

    /// <summary>Monk Martial Arts die ("1d6"), null without the feature; it applies only without armor nor Shield (<see cref="MartialArtsActive"/>).</summary>
    public string? MartialArtsDie { get; internal set; }
    public LocalizedText? MartialArtsSource { get; internal set; }
    public bool MartialArtsActive => MartialArtsDie is not null && EquippedArmor is null && EquippedShield is null;

    /// <summary>Whether Martial Arts applies to <paramref name="weapon"/> (a Monk weapon: Simple Melee, or Martial Melee with the Light property).</summary>
    public bool IsMonkWeapon(WeaponDefinition weapon) =>
        !weapon.Ranged && (weapon.Category == WeaponCategory.Simple || weapon.Has(WeaponProperty.Light));

    public const string FocusId = "focus";
    /// <summary>Monk Focus Points.</summary>
    public LimitedUse? Focus { get; internal set; }
    public const string UncannyMetabolismId = "uncanny-metabolism";
    public LimitedUse? UncannyMetabolism { get; internal set; }
    public LocalizedText? DeflectAttacksSource { get; internal set; }
    public LocalizedText? StunningStrikeSource { get; internal set; }
    public LocalizedText? OpenHandSource { get; internal set; }

    public const string InnateSorceryId = "innate-sorcery";
    public const string SorceryPointsId = "sorcery-points";
    public const string SorcerousRestorationId = "sorcerous-restoration";
    /// <summary>Sorcerer Innate Sorcery, Sorcery Points, Sorcerous Restoration.</summary>
    public LimitedUse? InnateSorcery { get; internal set; }
    public LimitedUse? SorceryPoints { get; internal set; }
    public LimitedUse? SorcerousRestoration { get; internal set; }
    /// <summary>Metamagic options known.</summary>
    public HashSet<string> Metamagic { get; } = [];

    public const string BardicInspirationId = "bardic-inspiration";
    /// <summary>Bard Bardic Inspiration (uses), its die, Font of Inspiration, Jack of All Trades, Cutting Words.</summary>
    public LimitedUse? BardicInspiration { get; internal set; }
    public string? BardicInspirationDie { get; internal set; }
    internal LocalizedText? BardicInspirationSource { get; set; }
    public bool FontOfInspiration { get; internal set; }
    public LocalizedText? JackOfAllTradesSource { get; internal set; }
    public LocalizedText? CuttingWordsSource { get; internal set; }

    public const string WildShapeId = "wild-shape";
    /// <summary>Druid Wild Shape (uses), known forms (monster ids), Wild Resurgence, Land's Aid.</summary>
    public LimitedUse? WildShape { get; internal set; }
    public List<string> WildShapeForms { get; } = [];
    public bool WildResurgence { get; internal set; }
    public LocalizedText? LandsAidSource { get; internal set; }

    /// <summary>Warlock invocations and patron features.</summary>
    public LocalizedText? AgonizingBlastSource { get; internal set; }
    public LocalizedText? RepellingBlastSource { get; internal set; }
    public LocalizedText? EldritchMindSource { get; internal set; }
    public LocalizedText? PactOfTheBladeSource { get; internal set; }
    public LocalizedText? DarkOnesBlessingSource { get; internal set; }
    /// <summary>Countercharm (Bard level 7).</summary>
    public LocalizedText? CountercharmSource { get; internal set; }
    /// <summary>Lifedrinker invocation (level 9).</summary>
    public LocalizedText? LifedrinkerSource { get; internal set; }
    public const string DarkOnesOwnLuckId = "dark-ones-own-luck";
    public LocalizedText? DarkOnesOwnLuckSource { get; internal set; }
    /// <summary>Dark One's Own Luck (Fiend Patron level 6): Charisma modifier (minimum 1) uses per Long Rest.</summary>
    public LimitedUse? DarkOnesOwnLuck { get; internal set; }
    /// <summary>Peerless Skill (College of Lore level 14): boosts a failed ability check or attack roll with the character's own Bardic Inspiration die; not spent when it still fails.</summary>
    public LocalizedText? PeerlessSkillSource { get; internal set; }
    public const string HurlThroughHellId = "hurl-through-hell";
    /// <summary>Hurl Through Hell (Fiend Patron level 14): once per turn (planned ahead of the hit), one use per Long Rest.</summary>
    public LimitedUse? HurlThroughHell { get; internal set; }
    /// <summary>Superior Inspiration (Bard level 18): when Initiative is rolled, Bardic Inspiration uses are regained up to 2 if fewer than that.</summary>
    public LocalizedText? SuperiorInspirationSource { get; internal set; }

    /// <summary>Hunter's Prey options (Hunter).</summary>
    public LocalizedText? ColossusSlayerSource { get; internal set; }
    public LocalizedText? HordeBreakerSource { get; internal set; }

    /// <summary>Instinctive Pounce (Barbarian level 7).</summary>
    public LocalizedText? InstinctivePounceSource { get; internal set; }
    /// <summary>Brutal Strike (Barbarian level 9) and the number of d10 it adds.</summary>
    public LocalizedText? BrutalStrikeSource { get; internal set; }
    public int BrutalStrikeDice { get; internal set; }
    /// <summary>Mindless Rage (Path of the Berserker level 6).</summary>
    public LocalizedText? MindlessRageSource { get; internal set; }
    /// <summary>Retaliation (Path of the Berserker level 10).</summary>
    public LocalizedText? RetaliationSource { get; internal set; }
    public const string IndomitableId = "indomitable";
    /// <summary>Indomitable (Fighter level 9): a failed saving throw rerolled with the Fighter level; once per Long Rest.</summary>
    public LimitedUse? Indomitable { get; internal set; }
    /// <summary>Tactical Master (Fighter level 9).</summary>
    public LocalizedText? TacticalMasterSource { get; internal set; }
    /// <summary>Heroic Warrior (Champion level 10).</summary>
    public LocalizedText? HeroicWarriorSource { get; internal set; }
    /// <summary>Empowered Strikes (Monk level 6).</summary>
    public LocalizedText? EmpoweredStrikesSource { get; internal set; }
    /// <summary>Evasion (Monk and Rogue level 7).</summary>
    public LocalizedText? EvasionSource { get; internal set; }
    /// <summary>Self-Restoration (Monk level 10).</summary>
    public LocalizedText? SelfRestorationSource { get; internal set; }
    /// <summary>Heightened Focus (Monk level 10).</summary>
    public LocalizedText? HeightenedFocusSource { get; internal set; }
    public const string WholenessOfBodyId = "wholeness-of-body";
    public LocalizedText? WholenessOfBodySource { get; internal set; }
    /// <summary>Wholeness of Body (Warrior of the Open Hand level 6): Wisdom modifier (minimum 1) uses per Long Rest.</summary>
    public LimitedUse? WholenessOfBody { get; internal set; }
    /// <summary>Reliable Talent (Rogue level 7).</summary>
    public LocalizedText? ReliableTalentSource { get; internal set; }

    /// <summary>Frenzy (Path of the Berserker).</summary>
    public LocalizedText? FrenzySource { get; internal set; }

    // ───────────── Martial levels 11 to 15 ─────────────

    public const string RelentlessRageId = "relentless-rage";
    /// <summary>Relentless Rage (Barbarian level 11).</summary>
    public LocalizedText? RelentlessRageSource { get; internal set; }
    /// <summary>Improved Brutal Strike (Barbarian level 13): Staggering Blow and Sundering Blow.</summary>
    public LocalizedText? ImprovedBrutalStrikeSource { get; internal set; }
    public const string PersistentRageId = "persistent-rage";
    /// <summary>Persistent Rage (Barbarian level 15): once per Long Rest, Initiative regains every Rage use.</summary>
    public LimitedUse? PersistentRage { get; internal set; }
    public const string IntimidatingPresenceId = "intimidating-presence";
    /// <summary>Intimidating Presence (Path of the Berserker level 14).</summary>
    public LimitedUse? IntimidatingPresence { get; internal set; }
    /// <summary>Studied Attacks (Fighter level 13).</summary>
    public LocalizedText? StudiedAttacksSource { get; internal set; }
    /// <summary>Fleet Step (Warrior of the Open Hand level 11).</summary>
    public LocalizedText? FleetStepSource { get; internal set; }
    /// <summary>Deflect Energy (Monk level 13).</summary>
    public LocalizedText? DeflectEnergySource { get; internal set; }
    /// <summary>Disciplined Survivor (Monk level 14).</summary>
    public LocalizedText? DisciplinedSurvivorSource { get; internal set; }
    /// <summary>Perfect Focus (Monk level 15).</summary>
    public LocalizedText? PerfectFocusSource { get; internal set; }
    /// <summary>Improved Cunning Strike (Rogue level 11).</summary>
    public LocalizedText? ImprovedCunningStrikeSource { get; internal set; }
    /// <summary>Devious Strikes (Rogue level 14): Daze, Knock Out, Obscure.</summary>
    public LocalizedText? DeviousStrikesSource { get; internal set; }

    // ───────────── Martial levels 16 to 20 ─────────────

    /// <summary>Improved Brutal Strike, Greater (Barbarian level 17): two different Brutal Strike effects at once.</summary>
    public LocalizedText? GreaterBrutalStrikeSource { get; internal set; }
    /// <summary>Indomitable Might (Barbarian level 18): the Strength score in place of a lower Strength check or save total.</summary>
    public LocalizedText? IndomitableMightSource { get; internal set; }
    /// <summary>Champion's Survivor (Fighter level 18): Advantage on Death Saving Throws (18–20 counts as a natural 20), and Heroic Rally heals a Bloodied character at the start of their turn.</summary>
    public LocalizedText? SurvivorSource { get; internal set; }
    public const string QuiveringPalmId = "quivering-palm";
    /// <summary>Quivering Palm (Warrior of the Open Hand level 17): 4 Focus Points on an Unarmed Strike hit; ended later for 10d12 Force damage (Constitution save for half).</summary>
    public LocalizedText? QuiveringPalmSource { get; internal set; }
    public const string SuperiorDefenseId = "superior-defense";
    /// <summary>Superior Defense (Monk level 18): 3 Focus Points for Resistance to all damage but Force, 1 minute or until Incapacitated.</summary>
    public LocalizedText? SuperiorDefenseSource { get; internal set; }
    /// <summary>Thief's Reflexes (Thief level 17): two turns during the first round of a fight.</summary>
    public LocalizedText? ThiefsReflexesSource { get; internal set; }
    /// <summary>Elusive (Rogue level 18): no attack roll can have Advantage against the character unless Incapacitated.</summary>
    public LocalizedText? ElusiveSource { get; internal set; }
    public const string StrokeOfLuckId = "stroke-of-luck";
    /// <summary>Stroke of Luck (Rogue level 20): once per Short or Long Rest, a failed D20 Test is turned into a natural 20.</summary>
    public LimitedUse? StrokeOfLuck { get; internal set; }

    // ───────────── Species ─────────────

    public const string BreathWeaponId = "breath-weapon";
    /// <summary>Dragonborn Breath Weapon (uses) and its damage type.</summary>
    public LimitedUse? BreathWeapon { get; internal set; }
    public DamageType BreathWeaponType { get; internal set; }
    /// <summary>The Breath Weapon's damage dice: 1d10, 2d10 from level 5 (3d10 at 11, 4d10 at 17).</summary>
    public string BreathWeaponDice => $"{(Level >= 17 ? 4 : Level >= 11 ? 3 : Level >= 5 ? 2 : 1)}d10";

    public const string GiantAncestryId = "giant-ancestry";
    /// <summary>Goliath Giant Ancestry (uses) and its boon: "cloud", "fire", "frost", "hill", "stone", "storm".</summary>
    public LimitedUse? GiantAncestry { get; internal set; }
    public string? GiantBoon { get; internal set; }

    public const string LargeFormId = "large-form";
    /// <summary>Goliath Large Form (level 5).</summary>
    public LimitedUse? LargeForm { get; internal set; }
    /// <summary>Large Form in effect (ability effect "large-form" on the sheet's clock): Large, Advantage on Strength checks, Speed +10 feet.</summary>
    public bool InLargeForm => Sheet.Effects.Any(e => e.Id == TimedEffect.OfAbility(LargeFormId));
    public static readonly LocalizedText LargeFormName = new("Forme de géant", "Large Form");

    /// <summary>
    /// What enlarges the character (Enlarge/Reduce, Potion of Growth), or null: one size larger, Advantage on Strength checks
    /// and saves, 1d4 more damage with weapons and Unarmed Strikes.
    /// </summary>
    public LocalizedText? EnlargedBy { get; internal set; }

    /// <summary>The extra damage die of an enlarged character's weapons and Unarmed Strikes.</summary>
    public const string EnlargeDamage = "1d4";

    // ───────────── Magic items ─────────────

    /// <summary>The magic items the character is attuned to: those equipped that ask for it, 3 at most.</summary>
    public List<ItemDefinition> Attuned { get; } = [];
    public const int MaxAttuned = 3;
    /// <summary>Bonuses of magic items to Armor Class, saving throws and ability checks.</summary>
    public List<D20Modifier> ArmorClassBonuses { get; } = [];
    public List<D20Modifier> SavingThrowBonuses { get; } = [];
    public List<D20Modifier> AbilityCheckBonuses { get; } = [];
    /// <summary>Scores an item sets (Gauntlets of Ogre Power: Strength 19), applied when higher.</summary>
    public Dictionary<Ability, int> AbilityMinimums { get; } = [];
    /// <summary>
    /// The cap of an ability score raised above <see cref="AbilityScores.CharacterMaximum"/> by an Epic Boon feat
    /// (<see cref="AbilityScoreIncreaseChoiceGrant.Maximum"/> 30); missing = the usual 20.
    /// </summary>
    public Dictionary<Ability, int> AbilityMaximums { get; } = [];
    /// <summary>Advantage on checks with a skill (Boots of Elvenkind).</summary>
    public Dictionary<Skill, LocalizedText> SkillAdvantages { get; } = [];
    /// <summary>Advantage on Initiative rolls (Sentinel Shield).</summary>
    public LocalizedText? InitiativeAdvantageSource { get; internal set; }
    /// <summary>Damage bonus with ranged weapons (Bracers of Archery).</summary>
    public int RangedWeaponDamageBonus { get; internal set; }
    /// <summary>Swim Speed in feet (Ring of Swimming, Cloak of the Manta Ray); 0: none (swimming costs double).</summary>
    public int SwimSpeed { get; internal set; }
    /// <summary>Climb Speed in feet (Slippers of Spider Climbing, Potion of Climbing); 0: none.</summary>
    public int ClimbSpeed { get; internal set; }
    /// <summary>Fly Speed in feet (Winged Boots, Broom of Flying, the Fly spell); 0: none. Fights use the better of Speed and Fly Speed.</summary>
    public int FlySpeed { get; internal set; }
    /// <summary>What gives the character the effect of Freedom of Movement (Oil of Slipperiness), or null.</summary>
    public LocalizedText? FreedomOfMovementSource { get; internal set; }
    /// <summary>What lets the character breathe underwater (Cloak of the Manta Ray, Potion of Water Breathing), or null.</summary>
    public LocalizedText? WaterBreathingSource { get; internal set; }
    /// <summary>What lets the character breathe normally in any environment (Necklace of Adaptation), or null.</summary>
    public LocalizedText? BreathAnywhereSource { get; internal set; }
    /// <summary>Spells whose damage the character is immune to (Brooch of Shielding: Magic Missile).</summary>
    public HashSet<string> SpellDamageImmunities { get; } = [];
    /// <summary>Gloves of Missile Snaring.</summary>
    public LocalizedText? MissileSnaringSource { get; internal set; }
    /// <summary>A Death Saving Throw below this counts as this (Periapt of Wound Closure: 10), with its source; null: none.</summary>
    public (int Minimum, LocalizedText Source)? DeathSaveMinimum { get; internal set; }
    /// <summary>Hit Point Dice restore twice as many Hit Points (Periapt of Wound Closure).</summary>
    public LocalizedText? DoubleHitDieHealingSource { get; internal set; }

    /// <summary>Goliath Powerful Build.</summary>
    public LocalizedText? PowerfulBuildSource { get; internal set; }

    public const string AdrenalineRushId = "adrenaline-rush";
    /// <summary>Orc Adrenaline Rush.</summary>
    public LimitedUse? AdrenalineRush { get; internal set; }

    public const string RelentlessEnduranceId = "relentless-endurance";
    /// <summary>Orc Relentless Endurance.</summary>
    public LimitedUse? RelentlessEndurance { get; internal set; }

    public const string ChannelDivinityId = "channel-divinity";
    /// <summary>Channel Divinity (Cleric level 2, Paladin level 3).</summary>
    public LimitedUse? ChannelDivinity { get; internal set; }

    /// <summary>Channel Divinity effects of the character: "divineSpark", "turnUndead", "divineSense", "sacredWeapon".</summary>
    public HashSet<string> ChannelDivinityEffects { get; } = [];

    public const string LayOnHandsId = "lay-on-hands";
    /// <summary>Paladin Lay On Hands: the pool of Hit Points (expended Hit Points are its expended uses).</summary>
    public LimitedUse? LayOnHands { get; internal set; }

    // ───────────── Spellcasting ─────────────

    /// <summary>Cantrips and prepared spells, ready to cast.</summary>
    public List<CharacterSpell> Spells { get; } = [];

    /// <summary>Wizard's spellbook (prepared ones are also in <see cref="Spells"/>).</summary>
    public List<SpellDefinition> Spellbook { get; } = [];

    /// <summary>Class spellcasting ability by spell list ("cleric" → Wisdom).</summary>
    public Dictionary<string, Ability> SpellcastingAbilities { get; } = [];

    /// <summary>Spell slots, one limited use per spell level (index 0 = level 1); ids <c>spell-slots-&lt;level&gt;</c>.</summary>
    public List<LimitedUse> SpellSlots { get; } = [];

    /// <summary>Casts without a spell slot (Magic Initiate), one per spell.</summary>
    public List<LimitedUse> FreeCasts { get; } = [];

    public LimitedUse? ArcaneRecovery { get; internal set; }

    /// <summary>Ritual Adept: ritual spells of the spellbook can be cast as rituals without being prepared.</summary>
    public bool RitualAdept { get; internal set; }

    public const string ArcaneRecoveryId = "arcane-recovery";

    public static string SpellSlotId(int level) => $"spell-slots-{level}";

    public static string FreeCastIdOf(string spellId) => $"free-cast:{spellId}";

    public int SpellSaveDc(Ability ability) => 8 + ProficiencyBonus + AbilityModifier(ability) + SpellSaveDcExtra;

    public int SpellAttackBonus(Ability ability) => ProficiencyBonus + AbilityModifier(ability) + SpellAttackBonuses.Sum(b => b.Value);

    /// <summary>
    /// A spell attack roll with <paramref name="ability"/>: the ability modifier, the Proficiency Bonus and the item bonuses
    /// (<see cref="SpellAttackBonuses"/>), or an item's own attack bonus in their place (<paramref name="fixedBonus"/>: Circlet
    /// of Blasting); with the character's own effects and conditions, like any of their d20 tests.
    /// </summary>
    public D20TestSetup BuildSpellAttack(Ability ability, D20Modifier? fixedBonus = null)
    {
        var spec = new D20TestSpec(D20TestKind.AttackRoll, ability);
        if (fixedBonus is not null)
            return BuildTest(spec, applyConditions: true, abilityModifier: false).AddModifier(fixedBonus.Source, fixedBonus.Value);
        var setup = BuildTest(spec).AddModifier(RulesText.ProficiencyBonus, ProficiencyBonus);
        foreach (var bonus in SpellAttackBonuses)
            setup.AddModifier(bonus.Source, bonus.Value);
        return setup;
    }

    /// <summary>Spell slots of <paramref name="level"/> left (0 when the character has none).</summary>
    public int RemainingSlots(int level) => level >= 1 && level <= SpellSlots.Count ? RemainingUses(SpellSlots[level - 1]) : 0;

    /// <summary>Hit Point Dice: one per level, of the class's die.</summary>
    public int HitDie => Class.HitDie;
    public int MaxHitDice => Level;
    public int RemainingHitDice => Math.Clamp(MaxHitDice - Sheet.ExpendedHitDice, 0, MaxHitDice);

    /// <summary>Uses left of a limited-use feature.</summary>
    public int RemainingUses(LimitedUse feature) =>
        Math.Max(0, feature.Maximum - Sheet.ExpendedUses.GetValueOrDefault(feature.Id));
    public List<FeatureEntry> Features { get; } = [];

    /// <summary>Equipped body armor the character is not trained with: disadvantage on Strength and Dexterity d20 tests.</summary>
    public ArmorDefinition? UntrainedArmor { get; internal set; }
    public ArmorDefinition? EquippedArmor { get; internal set; }
    public ArmorDefinition? EquippedShield { get; internal set; }
    public List<LocalizedText> Warnings { get; } = [];

    public decimal CarriedWeight { get; internal set; }
    /// <summary>Strength × 15 lb for Small and Medium creatures, twice as much for a Large one (Powerful Build counts one size larger).</summary>
    public int CarryingCapacity => Abilities.Strength * 15 * (PowerfulBuildSource is not null || InLargeForm ? 2 : 1);

    public int AbilityModifier(Ability ability) => Abilities.Modifier(ability);

    public bool IsProficient(Skill skill) => SkillProficiencies.Contains(skill);

    public bool IsProficientWith(WeaponDefinition weapon) =>
        WeaponCategories.Contains(weapon.Category)
        || WeaponIds.Contains(weapon.Id)
        || (weapon.Category == WeaponCategory.Martial && weapon.Properties.Any(MartialWeaponsWithAnyProperty.Contains));

    /// <summary>Static skill modifier (no conditions, no situational effects), as written on the sheet.</summary>
    public int SkillModifier(Skill skill) => BuildTest(D20TestSpec.Check(skill), applyConditions: false).TotalModifier;

    public int SavingThrowModifier(Ability ability) => BuildTest(D20TestSpec.Save(ability), applyConditions: false).TotalModifier;

    /// <summary>10 + Wisdom (Perception) modifier.</summary>
    public int PassivePerception => 10 + SkillModifier(Skill.Perception);

    /// <summary>Gathers every modifier and advantage source applying to a d20 test made by this character.</summary>
    public D20TestSetup BuildTest(D20TestSpec spec, bool applyConditions = true) => BuildTest(spec, applyConditions, abilityModifier: true);

    private D20TestSetup BuildTest(D20TestSpec spec, bool applyConditions, bool abilityModifier)
    {
        var setup = new D20TestSetup(spec);
        if (abilityModifier)
            setup.AddModifier(RulesText.Abbreviation(spec.Ability), AbilityModifier(spec.Ability));
        AddOwnEffects(setup);
        // Indomitable Might (Barbarian level 18): the Strength score in place of a lower total of a Strength check or save.
        if (spec.Ability == Ability.Strength && spec.Kind != D20TestKind.AttackRoll && IndomitableMightSource is { } indomitableMight)
        {
            setup.MinimumTotalSource = indomitableMight;
            setup.MinimumTotal = Abilities[Ability.Strength];
        }

        switch (spec.Kind)
        {
            case D20TestKind.AbilityCheck when spec.Skill is { } skill:
                if (Expertise.Contains(skill))
                    setup.AddModifier(RulesText.Expertise, ProficiencyBonus * 2);
                else if (SkillProficiencies.Contains(skill))
                    setup.AddModifier(RulesText.ProficiencyBonus, ProficiencyBonus);
                else if (JackOfAllTradesSource is { } jack)
                    setup.AddModifier(jack, ProficiencyBonus / 2);

                foreach (var (grant, source) in SkillBonuses.Where(b => b.Grant.Skills.Contains(skill)))
                    setup.AddModifier(source, Math.Max(grant.Minimum, AbilityModifier(grant.Ability)));

                if (ReliableTalentSource is { } talent && SkillProficiencies.Contains(skill))
                {
                    setup.MinimumNaturalSource = talent;
                    setup.MinimumNatural = 10;
                }
                if (skill == Skill.Stealth && EquippedArmor is { StealthDisadvantage: true } noisy)
                    setup.AddAdvantage(noisy.Name, RollMode.Disadvantage);
                if (skill == Skill.Stealth && Sheet.ActiveSpells.Contains("pass-without-trace"))
                    setup.AddModifier(new("Passage sans trace", "Pass without Trace"), 10);
                if (skill == Skill.Athletics && spec.Ability == Ability.Strength && RemarkableAthleteSource is { } athlete)
                    setup.AddAdvantage(athlete, RollMode.Advantage);
                break;

            // A check with a tool: the Proficiency Bonus with tool proficiency (else Jack of All Trades); proficient with the
            // tool and with a skill used with it, Advantage too ("Tool Proficiency").
            case D20TestKind.AbilityCheck when spec.Tool is { } tool:
                if (ToolProficiencies.Contains(tool))
                {
                    setup.AddModifier(RulesText.ProficiencyBonus, ProficiencyBonus);
                    if (ReliableTalentSource is { } toolTalent)
                    {
                        setup.MinimumNaturalSource = toolTalent;
                        setup.MinimumNatural = 10;
                    }
                    if (spec.ToolSkills.FirstOrDefault(SkillProficiencies.Contains) is var used && SkillProficiencies.Contains(used))
                        setup.AddAdvantage(LocalizedText.Create(l => l.Pick($"maîtrise {RulesText.Of(RulesText.Name(used).French)}", $"{RulesText.Name(used)[l]} proficiency")), RollMode.Advantage);
                }
                else if (JackOfAllTradesSource is { } jackOfTools)
                    setup.AddModifier(jackOfTools, ProficiencyBonus / 2);
                break;

            case D20TestKind.SavingThrow:
                if (SavingThrowProficiencies.Contains(spec.Ability))
                    setup.AddModifier(RulesText.ProficiencyBonus, ProficiencyBonus);
                foreach (var bonus in SavingThrowBonuses)
                    setup.AddModifier(bonus.Source, bonus.Value);
                if (Sheet.ActiveSpells.Contains("warding-bond"))
                    setup.AddModifier(new("Lien de protection", "Warding Bond"), 1);
                if (spec.Against is { } condition && SaveAdvantageAgainst.TryGetValue(condition, out var advantageSource))
                    setup.AddAdvantage(advantageSource, RollMode.Advantage);
                if (SaveAdvantages.TryGetValue(spec.Ability, out var saveAdvantage) && !Sheet.Conditions.Active.Any(c => c is Condition.Incapacitated
                        or Condition.Paralyzed or Condition.Petrified or Condition.Stunned or Condition.Unconscious))
                    setup.AddAdvantage(saveAdvantage, RollMode.Advantage);
                if (AlwaysSaveAdvantages.TryGetValue(spec.Ability, out var always))
                    setup.AddAdvantage(always, RollMode.Advantage);
                break;
        }

        if (spec.Kind == D20TestKind.AbilityCheck)
        {
            foreach (var bonus in AbilityCheckBonuses)
                setup.AddModifier(bonus.Source, bonus.Value);
            if (spec.Skill is { } advantaged && SkillAdvantages.TryGetValue(advantaged, out var item))
                setup.AddAdvantage(item, RollMode.Advantage);
        }

        if (Sheet.Raging && spec.Ability == Ability.Strength && spec.Kind is D20TestKind.AbilityCheck or D20TestKind.SavingThrow)
            setup.AddAdvantage(new("Rage", "Rage"), RollMode.Advantage);
        if (InLargeForm && spec.Ability == Ability.Strength && spec.Kind == D20TestKind.AbilityCheck)
            setup.AddAdvantage(LargeFormName, RollMode.Advantage);
        if (EnlargedBy is { } enlarged && spec.Ability == Ability.Strength && spec.Kind is D20TestKind.AbilityCheck or D20TestKind.SavingThrow)
            setup.AddAdvantage(enlarged, RollMode.Advantage);
        // Powerful Build: Advantage on a check to end the Grappled condition (Fight.Escape asks with D20TestSpec.Against).
        if (PowerfulBuildSource is { } build && spec.Kind == D20TestKind.AbilityCheck && spec.Against == Condition.Grappled)
            setup.AddAdvantage(build, RollMode.Advantage);

        if (UntrainedArmor is not null && spec.Ability is Ability.Strength or Ability.Dexterity)
            setup.AddAdvantage(LocalizedText.Create(l => $"{UntrainedArmor.Name[l]} ({l.Pick("non maîtrisée", "untrained")})"), RollMode.Disadvantage);

        setup.RerollNaturalOnesSource = RerollNaturalOnesSource;

        if (applyConditions)
            ConditionRules.ApplyToOwnTest(setup, Sheet.Conditions);

        return setup;
    }

    /// <summary>
    /// What weighs on every d20 test of the character whatever made it (a Wild Shape beast's attack too): Raise Dead's
    /// penalty, Foresight's Advantage.
    /// </summary>
    public D20TestSetup AddOwnEffects(D20TestSetup setup)
    {
        // Raise Dead: coming back from the dead is an ordeal (−4 to D20 Tests, 1 less per Long Rest).
        if (Sheet.D20Penalty > 0)
            setup.AddModifier(new("Retour d’entre les morts", "Back from the dead"), -Sheet.D20Penalty);
        // Foresight: Advantage on every D20 Test (attack rolls, saving throws, ability checks).
        if (Sheet.ActiveSpells.Contains("foresight"))
            setup.AddAdvantage(new("Prémonition", "Foresight"), RollMode.Advantage);
        return setup;
    }

    // ───────────── Epic Boons (level 19) ─────────────

    // Boon of Combat Prowess (boon-of-combat-prowess), Boon of Irresistible Offense (boon-of-irresistible-offense),
    // Boon of the Night Spirit (boon-of-the-night-spirit) and Boon of Truesight (boon-of-truesight) are read straight from
    // Feats by Combat/FightEpicBoons.cs and Combat/FightLight.cs; they carry no other state here. Boon of Dimensional
    // Travel is Misty Step cast at will (Content/Data/feats.json, no engine code).

    /// <summary>
    /// Boon of Irresistible Offense: the ability (Strength or Dexterity) its Ability Score Increase raised
    /// (<see cref="AbilityScoreIncreaseChoiceGrant.ForOverwhelmingStrike"/>), read by Overwhelming Strike's extra damage on a
    /// natural 20 (the current score, not the +1 alone).
    /// </summary>
    public Ability? IrresistibleOffenseAbility { get; internal set; }

    public const string BoonOfFateId = "boon-of-fate";
    /// <summary>Boon of Fate, Improve Fate: one use, regained when Initiative is rolled (<see cref="BoonOfFateGrant"/>).</summary>
    public LimitedUse? BoonOfFate { get; internal set; }

    // Boon of Spell Recall needs no state here: Magic/Spellcasting.Cast reads Feats directly and rolls its own 1d4.
}
