using System.Text.Json.Serialization;
using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;

namespace Rpg.Systems.Srd521.Definitions;

public enum MonsterAttackKind
{
    /// <summary>Melee Attack Roll (reach).</summary>
    Melee,
    /// <summary>Ranged Attack Roll (range).</summary>
    Ranged,
    /// <summary>Melee or Ranged Attack Roll: a thrown weapon (dagger, spear).</summary>
    MeleeOrRanged,
}

/// <summary>A curse laid by a monster's attack (<see cref="Characters.Curses"/>).</summary>
public enum MonsterCurse
{
    /// <summary>The mummy's Rotting Fist: no Hit Points regained, the Hit Point maximum decreases every 24 hours, death and dust at 0 Hit Points.</summary>
    MummyRot,
    /// <summary>
    /// A lycanthrope's Bite: a Humanoid hit makes a Constitution save (<see cref="MonsterAttackDefinition.CurseDc"/>); failure: cursed,
    /// and if it then drops to 0 Hit Points it becomes a lycanthrope of the biter's kind under the GM's control, with 10 Hit Points;
    /// success: immune to this lycanthrope's curse for 24 hours.
    /// </summary>
    Lycanthropy,
}

/// <summary>One attack of a monster's stat block, e.g. "Scimitar. Melee Attack Roll: +4, reach 5 ft. Hit: 5 (1d6 + 2) Slashing damage".</summary>
public sealed record MonsterAttackDefinition
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public required MonsterAttackKind Kind { get; init; }
    /// <summary>Attack roll bonus as written in the stat block.</summary>
    public required int Bonus { get; init; }
    /// <summary>In feet, for melee attacks: beyond 5 feet the attack reaches farther than melee (the roper's Tentacle, 60 feet).</summary>
    public int Reach { get; init; } = 5;
    /// <summary>Normal / long range in feet, for ranged attacks.</summary>
    public int? RangeNormal { get; init; }
    public int? RangeLong { get; init; }
    /// <summary>Damage with its flat bonus, e.g. "1d6+2".</summary>
    public required string Damage { get; init; }
    public required DamageType DamageType { get; init; }
    /// <summary>Damage of another type added on a hit, e.g. "2d8" Necrotic for the ghast's Bite (dice doubled on a Critical Hit).</summary>
    public string? ExtraDamage { get; init; }
    public DamageType? ExtraDamageType { get; init; }
    /// <summary>Extra damage of the same type when the attack roll had Advantage (goblins).</summary>
    public string? ExtraDamageWithAdvantage { get; init; }
    /// <summary>Condition inflicted on a hit, e.g. Prone for the wolf's bite.</summary>
    public Condition? ConditionOnHit { get; init; }
    /// <summary>Largest size affected by <see cref="ConditionOnHit"/>.</summary>
    public Size? ConditionOnHitMaxSize { get; init; }
    /// <summary>When <see cref="ConditionOnHit"/> ends by itself ("until the start of the wyvern's next turn"); null: it lasts.</summary>
    public ConditionEnd? ConditionOnHitUntil { get; init; }
    /// <summary>The target's Hit Point maximum decreases by the damage of <see cref="ExtraDamage"/> it takes (the clay golem's Slam: Acid).</summary>
    public bool DrainsMaximum { get; init; }
    /// <summary>A hit grapples the target, e.g. the giant frog's Bite: "it has the Grappled condition (escape DC 11)".</summary>
    public MonsterGrapple? Grapple { get; init; }
    /// <summary>A saving throw the target of a hit makes, e.g. the ghast's Claw: "Constitution Saving Throw: DC 10. Failure: Paralyzed until the end of its next turn".</summary>
    public MonsterHitSave? SaveOnHit { get; init; }
    /// <summary>
    /// A party character this attack drops to 0 Hit Points becomes Stable and has these conditions (the phase spider's Bite:
    /// Poisoned for 1 hour, and Paralyzed while Poisoned).
    /// </summary>
    public IReadOnlyList<MonsterExtraCondition> OnDropToZero { get; init; } = [];
    /// <summary>A curse laid on a creature it hits (the mummy's Rotting Fist); a character it drops to 0 Hit Points dies.</summary>
    public MonsterCurse? Curse { get; init; }
    /// <summary>The Constitution saving throw DC against <see cref="Curse"/>, for a curse that allows one (lycanthropy); null: no save (the mummy's).</summary>
    public int? CurseDc { get; init; }
    /// <summary>"With Advantage if the target is Grappled by the monster" (the mimic's Bite).</summary>
    public bool AdvantageIfGrappled { get; init; }
    /// <summary>The damage that replaces <see cref="Damage"/> against a target the monster grapples (the mimic's Bite: "2d8+3").</summary>
    public string? DamageIfGrappled { get; init; }
    /// <summary>The forms of a shape-shifter in which it can make this attack ("Bite (Wolf or Hybrid Form Only)"); empty: every form.</summary>
    public IReadOnlyList<string> Forms { get; init; } = [];

    [JsonIgnore]
    public DiceExpression DamageExpression => DiceExpression.Parse(Damage);

    /// <summary>"0": a hit deals no damage, it only does what the attack says (the roper's Tentacle grapples and poisons).</summary>
    [JsonIgnore]
    public bool NoDamage => Damage == "0";

    public bool IsMelee => Kind is MonsterAttackKind.Melee or MonsterAttackKind.MeleeOrRanged;
    public bool IsRanged => Kind is MonsterAttackKind.Ranged or MonsterAttackKind.MeleeOrRanged;
}

/// <summary>
/// The grapple of a monster's attack that hits: a target of <see cref="MaxSize"/> or smaller has the Grappled condition,
/// escaped with a Strength (Athletics) or Dexterity (Acrobatics) check against <see cref="EscapeDc"/>. One creature at a time.
/// </summary>
public sealed record MonsterGrapple
{
    public required int EscapeDc { get; init; }
    public Size MaxSize { get; init; } = Size.Medium;
    /// <summary>Conditions the target has until the grapple ends (the shambling mound's Engulf: Blinded and Restrained).</summary>
    public IReadOnlyList<Condition> While { get; init; } = [];
    /// <summary>Damage the target takes at the start of each of its turns while grappled (the shambling mound's Engulf: 3d6 Lightning).</summary>
    public string? TurnDamage { get; init; }
    public DamageType? TurnDamageType { get; init; }
    /// <summary><see cref="TurnDamage"/> comes at the start of each of the monster's turns instead (the gelatinous cube's Engulf).</summary>
    public bool OnHolderTurn { get; init; }
    /// <summary>How many creatures the monster can hold at once (the gelatinous cube: four).</summary>
    public int Limit { get; init; } = 1;
    /// <summary>"Ability checks made to escape this grapple have Disadvantage" (the mimic).</summary>
    public bool EscapeDisadvantage { get; init; }
}

/// <summary>When a condition inflicted by a monster ends by itself ("until the end of its next turn").</summary>
public enum ConditionEnd
{
    /// <summary>Until the start of the target's next turn.</summary>
    TargetTurnStart,
    /// <summary>Until the end of the target's next turn.</summary>
    TargetTurnEnd,
    /// <summary>Until the start of the monster's next turn.</summary>
    SourceTurnStart,
    /// <summary>Until the end of the monster's next turn.</summary>
    SourceTurnEnd,
}

/// <summary>The saving throw a creature hit by a monster's attack makes against a condition (the ghast's Claw: Paralyzed).</summary>
public sealed record MonsterHitSave
{
    public required Ability Ability { get; init; }
    public required int Dc { get; init; }
    public required Condition Condition { get; init; }
    /// <summary>When the condition ends by itself; null: it lasts (until cured, a repeated save or the fight ends).</summary>
    public ConditionEnd? Until { get; init; }
    /// <summary>The target repeats the save at the end of each of its turns, ending the condition on a success.</summary>
    public bool RepeatSave { get; init; }
    /// <summary>With <see cref="RepeatSave"/>: the condition a failed repeated save turns it into (the cockatrice: Petrified).</summary>
    public Condition? Worsens { get; init; }
    /// <summary>How long the final condition (<see cref="Worsens"/>, else <see cref="Condition"/>) outlasts the fight (the cockatrice: 24 hours); null: it ends with the fight.</summary>
    public ConditionLasting? Lasting { get; init; }

    /// <summary>This save as the common primitive.</summary>
    [JsonIgnore]
    public SaveEffect Save => new(Ability, Dc)
    {
        Condition = new(Condition) { Until = Until, RepeatSave = RepeatSave, Worsens = Worsens, Lasting = Lasting },
    };
}

/// <summary>
/// A condition a monster inflicts that outlasts the fight: kept on the character's clock (<see cref="CharacterSheet.Effects"/>)
/// for <see cref="Minutes"/> or until <see cref="End"/> (the basilisk's Petrified: only a cure, Greater Restoration).
/// </summary>
public sealed record ConditionLasting
{
    /// <summary>Game time it lasts; null: no time limit (then <see cref="End"/> is not <see cref="EffectEnd.Timer"/>, or <see cref="While"/> holds it).</summary>
    public int? Minutes { get; init; }
    public EffectEnd End { get; init; } = EffectEnd.Timer;
    /// <summary>A sleep: the Unconscious condition ends when the character takes damage or is shaken awake (an action within 5 feet).</summary>
    public bool Wakes { get; init; }
    /// <summary>The condition lasts only while the character has this one ("while Poisoned, the target also has the Paralyzed condition").</summary>
    public Condition? While { get; init; }
}

/// <summary>
/// A condition a monster's action inflicts besides its main one (the lamia's curse: Charmed and Poisoned; the pseudodragon's
/// Sting: Unconscious on a failure by 5 or more), or on a target its attack drops to 0 Hit Points (the phase spider's Bite).
/// </summary>
public sealed record MonsterExtraCondition
{
    public required Condition Condition { get; init; }
    /// <summary>Only on a save failed by this much or more ("Failure by 5 or More"); 0: any failure.</summary>
    public int FailedBy { get; init; }
    /// <summary>How long it outlasts the fight; null: it ends with the fight.</summary>
    public ConditionLasting? Lasting { get; init; }
}

/// <summary>Which damage ends a Charmed condition a monster's action inflicts (<see cref="Combat.Combatant.CharmedBy"/>).</summary>
public enum CharmBreak
{
    /// <summary>Damage from the charmer or its allies (Charm Person, Charm Monster).</summary>
    Damage,
    /// <summary>Damage from the charmer's allies, not the charmer's own (the vampire's Charm: its Bite doesn't end the spell).</summary>
    NotByCharmer,
    /// <summary>No damage: the charm ends otherwise (a curse, a time, a repeated save).</summary>
    Never,
}

/// <summary>
/// A trait, bonus action or reaction of a stat block. The "kind" selects the rule applied by the combat engine;
/// <see cref="TextTrait"/> is shown but has no mechanical effect yet.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(TextTrait), "text")]
[JsonDerivedType(typeof(PackTacticsTrait), "packTactics")]
[JsonDerivedType(typeof(UndeadFortitudeTrait), "undeadFortitude")]
[JsonDerivedType(typeof(NimbleEscapeTrait), "nimbleEscape")]
[JsonDerivedType(typeof(MultiattackTrait), "multiattack")]
[JsonDerivedType(typeof(SwallowTrait), "swallow")]
[JsonDerivedType(typeof(MagicResistanceTrait), "magicResistance")]
[JsonDerivedType(typeof(LegendaryResistanceTrait), "legendaryResistance")]
[JsonDerivedType(typeof(ParryTrait), "parry")]
[JsonDerivedType(typeof(BloodiedAdvantageTrait), "bloodiedAdvantage")]
[JsonDerivedType(typeof(BloodFrenzyTrait), "bloodFrenzy")]
[JsonDerivedType(typeof(AuraOfAuthorityTrait), "auraOfAuthority")]
[JsonDerivedType(typeof(BlurredFormTrait), "blurredForm")]
[JsonDerivedType(typeof(NoOpportunityAttacksTrait), "noOpportunityAttacks")]
[JsonDerivedType(typeof(RegenerationTrait), "regeneration")]
[JsonDerivedType(typeof(DamageAbsorptionTrait), "damageAbsorption")]
[JsonDerivedType(typeof(DamageAuraTrait), "damageAura")]
[JsonDerivedType(typeof(TurnStartAuraTrait), "turnStartAura")]
[JsonDerivedType(typeof(DeathBurstTrait), "deathBurst")]
[JsonDerivedType(typeof(RampageTrait), "rampage")]
[JsonDerivedType(typeof(RedirectAttackTrait), "redirectAttack")]
[JsonDerivedType(typeof(BonusMoveTrait), "bonusMove")]
[JsonDerivedType(typeof(SplitTrait), "split")]
[JsonDerivedType(typeof(SunlightSensitivityTrait), "sunlightSensitivity")]
[JsonDerivedType(typeof(CorrosiveFormTrait), "corrosiveForm")]
[JsonDerivedType(typeof(ReactionOnHitTrait), "reactionOnHit")]
[JsonDerivedType(typeof(OozeCubeTrait), "oozeCube")]
[JsonDerivedType(typeof(ReelTrait), "reel")]
[JsonDerivedType(typeof(LoathsomeLimbsTrait), "loathsomeLimbs")]
[JsonDerivedType(typeof(ShapeShiftTrait), "shapeShift")]
[JsonDerivedType(typeof(TransparentTrait), "transparent")]
[JsonDerivedType(typeof(AdhesiveTrait), "adhesive")]
[JsonDerivedType(typeof(InnateConditionTrait), "innateCondition")]
[JsonDerivedType(typeof(DeflectMissileTrait), "deflectMissile")]
[JsonDerivedType(typeof(EvasionTrait), "evasion")]
[JsonDerivedType(typeof(MultipleHeadsTrait), "multipleHeads")]
[JsonDerivedType(typeof(LightSensitivityTrait), "lightSensitivity")]
[JsonDerivedType(typeof(ProtectiveMagicTrait), "protectiveMagic")]
public abstract record MonsterTrait
{
    public required LocalizedText Name { get; init; }
    public required LocalizedText Description { get; init; }
}

public sealed record TextTrait : MonsterTrait;

/// <summary>Advantage on attack rolls against a creature if an ally of the monster is within 5 feet of it.</summary>
public sealed record PackTacticsTrait : MonsterTrait;

/// <summary>Constitution save (DC 5 + damage) to drop to 1 HP instead of 0, unless Radiant damage or a Critical Hit.</summary>
public sealed record UndeadFortitudeTrait : MonsterTrait;

/// <summary>Bonus Action: Disengage or Hide (Nimble Escape, Cunning Action); Disengage only without <see cref="Hide"/> (Deathless Agility).</summary>
public sealed record NimbleEscapeTrait : MonsterTrait
{
    public bool Hide { get; init; } = true;
}

/// <summary>
/// The monster makes <see cref="Count"/> attacks with the Attack action, then uses each action of <see cref="With"/> (the
/// mummy's Dreadful Glare); it may replace one attack with an action of <see cref="Replace"/> (the wight's Life Drain).
/// </summary>
public sealed record MultiattackTrait : MonsterTrait
{
    public required int Count { get; init; }
    /// <summary>Ids of <see cref="MonsterDefinition.SaveAttacks"/> used as part of the Multiattack, after the attacks.</summary>
    public IReadOnlyList<string> With { get; init; } = [];
    /// <summary>Ids of <see cref="MonsterDefinition.SaveAttacks"/> that may replace one of the attacks.</summary>
    public IReadOnlyList<string> Replace { get; init; } = [];
    /// <summary>
    /// The most times an attack is made in one Multiattack ("two Tentacle attacks … and two Bite attacks"); an attack not
    /// listed is not limited.
    /// </summary>
    public IReadOnlyDictionary<string, int> Limits { get; init; } = new Dictionary<string, int>();
}

/// <summary>Advantage on saving throws against spells and other magical effects.</summary>
public sealed record MagicResistanceTrait : MonsterTrait;

/// <summary>"If the monster fails a saving throw, it can choose to succeed instead", <see cref="PerDay"/> times a day.</summary>
public sealed record LegendaryResistanceTrait : MonsterTrait
{
    public required int PerDay { get; init; }
    /// <summary>Uses a day while the fight is in the monster's lair (<see cref="Combat.Fight.Lair"/>); null: the same as <see cref="PerDay"/>.</summary>
    public int? PerDayInLair { get; init; }
}

/// <summary>Reaction when hit by a melee attack roll while holding a weapon: +<see cref="Bonus"/> AC against that attack.</summary>
public sealed record ParryTrait : MonsterTrait
{
    public required int Bonus { get; init; }
}

/// <summary>
/// Protective Magic (the mage, the archmage, the lich): with its Reaction, the monster casts Shield when an attack roll hits
/// it, or Counterspell when a creature of the party's side casts a spell, <see cref="PerDay"/> times a day between the two
/// (null: at will), with its spell save <see cref="Dc"/> (<c>Combat/FightProtectiveMagic.cs</c>).
/// </summary>
public sealed record ProtectiveMagicTrait : MonsterTrait
{
    public required int Dc { get; init; }
    public int? PerDay { get; init; }
}

/// <summary>While Bloodied: Advantage on attack rolls (melee ones only with <see cref="MeleeOnly"/>) and, with <see cref="Saves"/>, saving throws.</summary>
public sealed record BloodiedAdvantageTrait : MonsterTrait
{
    public bool MeleeOnly { get; init; }
    public bool Saves { get; init; }
}

/// <summary>Advantage on attack rolls against any creature that doesn't have all its Hit Points (Blood Frenzy).</summary>
public sealed record BloodFrenzyTrait : MonsterTrait;

/// <summary>
/// The monster and its allies within 10 feet of it have Advantage on attack rolls and saving throws,
/// unless it has the Incapacitated condition.
/// </summary>
public sealed record AuraOfAuthorityTrait : MonsterTrait;

/// <summary>Attack rolls against the monster have Disadvantage unless it has the Incapacitated condition.</summary>
public sealed record BlurredFormTrait : MonsterTrait;

/// <summary>The monster doesn't provoke Opportunity Attacks when it leaves an enemy's reach (Flyby, Agile).</summary>
public sealed record NoOpportunityAttacksTrait : MonsterTrait;

/// <summary>
/// Corrosive Form of oozes: the nonmagical weapon that damages the monster takes a cumulative -1 to attack rolls (destroyed at
/// -5), the ammunition is destroyed, and a creature hitting it in melee takes <see cref="Damage"/> (black pudding).
/// </summary>
public sealed record CorrosiveFormTrait : MonsterTrait
{
    public string? Damage { get; init; }
    public DamageType? DamageType { get; init; }
}

/// <summary>A Reaction when an attack roll hits the monster: it uses the save action <see cref="Action"/> on the attacker within 5 feet (Reflexive Antennae).</summary>
public sealed record ReactionOnHitTrait : MonsterTrait
{
    public required string Action { get; init; }
}

/// <summary>
/// Ooze Cube (the gelatinous cube): a creature that enters its space is subjected to its grappling save action
/// <see cref="Engulf"/> with Disadvantage; as an action, a creature within 5 feet pulls someone out of it with a Strength
/// (Athletics) check against <see cref="PullDc"/>, taking <see cref="PullDamage"/>.
/// </summary>
public sealed record OozeCubeTrait : MonsterTrait
{
    public required string Engulf { get; init; }
    public required int PullDc { get; init; }
    public required string PullDamage { get; init; }
    public required DamageType PullDamageType { get; init; }
}

/// <summary>
/// Reel (the roper), part of its Multiattack after its first attacks: each creature it grapples is pulled up to
/// <see cref="Feet"/> straight toward it.
/// </summary>
public sealed record ReelTrait : MonsterTrait
{
    public required int Feet { get; init; }
    /// <summary>Attacks of the Multiattack made before reeling ("two Tentacle attacks, uses Reel, and makes two Bite attacks").</summary>
    public int After { get; init; } = 2;
}

/// <summary>
/// Loathsome Limbs (the troll), <see cref="PerDay"/> times a day: when it ends any turn Bloodied after taking
/// <see cref="Threshold"/>+ damage of <see cref="DamageType"/> during that turn, a limb is severed and becomes the monster
/// <see cref="Limb"/>, acting right after the troll; the troll has 1 Exhaustion level per missing limb until it next regains
/// Hit Points (they grow back).
/// </summary>
public sealed record LoathsomeLimbsTrait : MonsterTrait
{
    public required int PerDay { get; init; }
    public required int Threshold { get; init; }
    public required DamageType DamageType { get; init; }
    public required string Limb { get; init; }
}

/// <summary>One form of a shape-shifter: its size and Speed when they differ from the stat block's.</summary>
public sealed record MonsterForm
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public Size? Size { get; init; }
    public int? Speed { get; init; }
}

/// <summary>
/// Shape-Shift (a lycanthrope, the mimic), a Bonus Action: it takes one of <see cref="Forms"/> — the first is the one it
/// starts a fight in (a lycanthrope's true form, the mimic's object form). The form sets its size, its Speed and the attacks it can make (<see cref="MonsterAttackDefinition.Forms"/>).
/// </summary>
public sealed record ShapeShiftTrait : MonsterTrait
{
    public required IReadOnlyList<MonsterForm> Forms { get; init; }
}

/// <summary>
/// Transparent (the gelatinous cube): until it has moved or acted, a creature notices it only with a Wisdom (Perception)
/// check against <see cref="Dc"/> — the game reads the passive Perception of whoever steps up to it.
/// </summary>
public sealed record TransparentTrait : MonsterTrait
{
    public required int Dc { get; init; }
}

/// <summary>
/// Adhesive (the mimic), while in its form <see cref="Form"/>: it adheres to anything that touches it — a creature of
/// <see cref="MaxSize"/> or smaller that hits it with a melee attack has the Grappled condition (escape DC <see cref="EscapeDc"/>,
/// checks to escape with Disadvantage). The game reads "touches" as a melee attack that hits it.
/// </summary>
public sealed record AdhesiveTrait : MonsterTrait
{
    public required int EscapeDc { get; init; }
    public Size MaxSize { get; init; } = Size.Huge;
    /// <summary>The <see cref="ShapeShiftTrait"/> form it adheres in; null: every form.</summary>
    public string? Form { get; init; }
}

/// <summary>
/// A condition the monster has from the start of a fight and keeps (the invisible stalker's Invisibility): unlike the spell, it
/// does not end when the monster attacks.
/// </summary>
public sealed record InnateConditionTrait : MonsterTrait
{
    public required Condition Condition { get; init; }
}

/// <summary>
/// Deflect Missile (the stone giant), a Reaction when a ranged attack roll hits it and deals Bludgeoning, Piercing or Slashing
/// damage: the damage is reduced by <see cref="Reduction"/>; when that leaves 0, it hurls the force back at the attacker —
/// <see cref="Ability"/> save against <see cref="Dc"/>, <see cref="Damage"/> Force on a failure. Usable again when a d6 at the
/// start of its turn rolls <see cref="Recharge"/> or more.
/// </summary>
public sealed record DeflectMissileTrait : MonsterTrait
{
    public required string Reduction { get; init; }
    public required Ability Ability { get; init; }
    public required int Dc { get; init; }
    public required string Damage { get; init; }
    public int Recharge { get; init; } = 5;
}

/// <summary>
/// Evasion (the assassin): a Dexterity saving throw for half damage deals no damage on a success and half on a failure, unless the
/// monster is Incapacitated (played against the party's save spells).
/// </summary>
public sealed record EvasionTrait : MonsterTrait;

/// <summary>
/// Multiple Heads (the hydra): it has <see cref="Heads"/> heads and makes as many Bite attacks as it has living heads
/// (its Multiattack count); whenever it takes <see cref="Threshold"/> damage or more in a single turn one head dies, and it dies
/// with its last one. At the end of each of its turns it grows <see cref="Regrow"/> heads for each head that died since its last
/// turn and regains <see cref="Heal"/> Hit Points, unless it took Fire damage since then.
/// </summary>
public sealed record MultipleHeadsTrait : MonsterTrait
{
    public required int Heads { get; init; }
    public required int Threshold { get; init; }
    public int Regrow { get; init; } = 2;
    public int Heal { get; init; }
}

/// <summary>"While in Bright Light, the monster has Disadvantage on attack rolls" (the cloaker; <see cref="Combat.Fight.LightAt"/>).</summary>
public sealed record LightSensitivityTrait : MonsterTrait;

/// <summary>"While in sunlight, the monster has Disadvantage on ability checks and attack rolls" (<see cref="Combat.Fight.Sunlight"/>).</summary>
public sealed record SunlightSensitivityTrait : MonsterTrait;

/// <summary>
/// Regains <see cref="HitPoints"/> at the start of each of its turns, except the turn after taking damage of a type of
/// <see cref="StoppedBy"/>; it dies only if it starts its turn with 0 Hit Points and doesn't regenerate.
/// </summary>
public sealed record RegenerationTrait : MonsterTrait
{
    public required int HitPoints { get; init; }
    public IReadOnlyList<DamageType> StoppedBy { get; init; } = [];
}

/// <summary>Damage of <see cref="DamageType"/> heals the monster instead (Lightning Absorption).</summary>
public sealed record DamageAbsorptionTrait : MonsterTrait
{
    public required DamageType DamageType { get; init; }
}

/// <summary>
/// At the end of each of the monster's turns, each enemy in melee with it takes <see cref="Damage"/> (Fire Aura), unless it
/// has the Incapacitated condition.
/// </summary>
public sealed record DamageAuraTrait : MonsterTrait
{
    public required string Damage { get; init; }
    public required DamageType DamageType { get; init; }
}

/// <summary>
/// A saving throw for each enemy that starts its turn near the monster (the ghast's Stench, the sea hag's Vile Appearance):
/// on a failure <see cref="Condition"/> until the start of its next turn, on a success immunity for 24 hours (the fight).
/// </summary>
public sealed record TurnStartAuraTrait : MonsterTrait
{
    public required Ability Ability { get; init; }
    public required int Dc { get; init; }
    public required Condition Condition { get; init; }
    /// <summary>5: in melee with the monster; more: within that distance.</summary>
    public int RangeFeet { get; init; } = 5;
    /// <summary>Only a creature that can see the monster is affected.</summary>
    public bool Sight { get; init; }
}

/// <summary>When the monster dies it explodes: a saving throw for every creature in melee with it (on a map, within <see cref="RangeFeet"/>), half damage on a success (mephits, magmin).</summary>
public sealed record DeathBurstTrait : MonsterTrait
{
    /// <summary>The distance of the Emanation, in feet.</summary>
    public int RangeFeet { get; init; } = 5;
    public required Ability Ability { get; init; }
    public required int Dc { get; init; }
    public required string Damage { get; init; }
    public required DamageType DamageType { get; init; }
}

/// <summary>
/// Bonus Action, <see cref="PerDay"/> times a day, right after the monster damages a creature that was already Bloodied: it
/// moves up to half its Speed and makes one <see cref="Attack"/> attack (the gnoll's and the hyena's Rampage).
/// </summary>
public sealed record RampageTrait : MonsterTrait
{
    /// <summary>Id of the attack of <see cref="MonsterDefinition.Attacks"/> it makes.</summary>
    public required string Attack { get; init; }
    public int PerDay { get; init; } = 1;
}

/// <summary>
/// Reaction when a creature it can see makes an attack roll against it: a Small or Medium ally within 5 feet
/// swaps places with it and becomes the target instead (the goblin boss's Redirect Attack).
/// </summary>
public sealed record RedirectAttackTrait : MonsterTrait;

/// <summary>
/// Bonus Action that brings the monster closer: <see cref="Feet"/> more movement this turn (the troll's Charge: half its Speed;
/// Leap: a 30-foot jump for 10 feet of movement, 20 feet gained). Used when no attack is within reach.
/// </summary>
public sealed record BonusMoveTrait : MonsterTrait
{
    public required int Feet { get; init; }
    /// <summary>Only in an underwater fight (the sahuagin's Aquatic Charge, the seahorse's Bubble Dash).</summary>
    public bool Underwater { get; init; }
}

/// <summary>
/// Reaction while Large or Medium with 10+ Hit Points, when it becomes Bloodied or is subjected to one of
/// <see cref="Triggers"/>: the monster splits into two, one size smaller, sharing its Hit Points (rounded down) and its
/// Initiative (the ochre jelly's and the black pudding's Split).
/// </summary>
public sealed record SplitTrait : MonsterTrait
{
    public IReadOnlyList<DamageType> Triggers { get; init; } = [DamageType.Lightning, DamageType.Slashing];
}

/// <summary>
/// Swallow (an action): the monster swallows a target of <see cref="MaxSize"/> or smaller it is grappling — Blinded and
/// Restrained, Total Cover against everything outside, <see cref="Damage"/> at the end of the monster's turns; with
/// <see cref="Disgorge"/> (the giant frog) only at the end of its next turn, then it spits the target out Prone if alive.
/// The monster can't use its attacks while it has a swallowed target; its death frees it (Prone).
/// </summary>
public sealed record SwallowTrait : MonsterTrait
{
    public required Size MaxSize { get; init; }
    public required string Damage { get; init; }
    public required DamageType DamageType { get; init; }
    public bool Disgorge { get; init; }
}

/// <summary>An effect of a monster's action that is not one of the conditions of the rules (a metallic dragon's breath).</summary>
public enum MonsterHindrance
{
    /// <summary>Slowing Breath: no Reactions, Speed halved, an action or a Bonus Action but not both, until the end of its next turn.</summary>
    Slowed,
    /// <summary>
    /// Weakening Breath: Disadvantage on Strength-based D20 Tests and 1d4 subtracted from its damage rolls; the target repeats
    /// the save at the end of each of its turns, ending the effect on a success.
    /// </summary>
    Weakened,
}

/// <summary>Who a monster's action forcing a saving throw reaches, measured from the monster on the line of zones.</summary>
public enum MonsterArea
{
    /// <summary>One creature within <see cref="MonsterSaveAttackDefinition.RangeFeet"/> that the monster can see.</summary>
    Single,
    /// <summary>Every party character in melee with the monster (a Cone of 15 feet or less, an Emanation).</summary>
    Melee,
    /// <summary>Every party character within 30 feet of the monster (a longer Cone, a Line).</summary>
    Near,
    /// <summary>Every party character at the distance of the one aimed at, within range (a Sphere or a Cube on a point).</summary>
    Group,
    /// <summary>Every party character within 60 feet of the monster (a 60-foot Cone).</summary>
    Far,
}

/// <summary>
/// An action of a stat block forcing a saving throw, e.g. the constrictor snake's Constrict: "Strength Saving Throw: DC 12,
/// one Medium or smaller creature… Failure: 7 (3d4) Bludgeoning damage, and the target has the Grappled condition (escape
/// DC 12)", or a dragon wyrmling's "Fire Breath (Recharge 5–6). Dexterity Saving Throw: DC 13, each creature in a 15-foot
/// Cone. Failure: 24 (7d6) Fire damage. Success: Half damage."
/// </summary>
public sealed record MonsterSaveAttackDefinition
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public required Ability Ability { get; init; }
    public required int Dc { get; init; }
    public Size MaxSize { get; init; } = Size.Gargantuan;
    /// <summary>Damage on a failure; null for an action that only inflicts a condition.</summary>
    public string? Damage { get; init; }
    public DamageType? DamageType { get; init; }
    /// <summary>A failed save also grapples the target (one creature only).</summary>
    public MonsterGrapple? Grapple { get; init; }
    public MonsterArea Area { get; init; } = MonsterArea.Single;
    /// <summary>The exact area of an action that has one, for fights on a map; null for one that is no area (a trample, creatures it holds).</summary>
    public AreaOfEffect? Shape { get; init; }
    /// <summary>The range of a <see cref="MonsterArea.Single"/> or <see cref="MonsterArea.Group"/> action, in feet.</summary>
    public int RangeFeet { get; init; } = 5;
    /// <summary>"Recharge 5–6": 5; usable again when a d6 at the start of the monster's turn rolls this or more.</summary>
    public int? Recharge { get; init; }
    /// <summary>"(1/Day)": uses per day (per fight).</summary>
    public int? PerDay { get; init; }
    /// <summary>"Success: Half damage."</summary>
    public bool HalfOnSuccess { get; init; }
    /// <summary>A condition inflicted on a failure.</summary>
    public Condition? Condition { get; init; }
    /// <summary>The target repeats the save at the end of each of its turns, ending the condition on a success.</summary>
    public bool RepeatSave { get; init; }
    /// <summary>
    /// With <see cref="RepeatSave"/>: the condition a failed repeated save turns <see cref="Condition"/> into, ending the
    /// repeats (the basilisk's Petrifying Gaze: Restrained, then Petrified).
    /// </summary>
    public Condition? Worsens { get; init; }
    /// <summary>How long the final condition (<see cref="Worsens"/>, else <see cref="Condition"/>) outlasts the fight; null: it ends with the fight.</summary>
    public ConditionLasting? Lasting { get; init; }
    /// <summary>When <see cref="Condition"/> ends by itself; null: it lasts (or until a repeated save).</summary>
    public ConditionEnd? Until { get; init; }
    /// <summary>A Bonus Action instead of an action (Trample, Quick Grapple).</summary>
    public bool BonusAction { get; init; }
    /// <summary>A target that succeeds is immune to this action of this monster for 24 hours (the fight).</summary>
    public bool ImmuneOnSuccess { get; init; }
    /// <summary>Only a target that has this condition (Trample: Prone; Death Glare: Frightened).</summary>
    public Condition? TargetCondition { get; init; }
    /// <summary>A target with this many Hit Points or fewer drops to 0 Hit Points on a failure instead of taking the damage (Death Glare: 20).</summary>
    public int? DropsToZeroAt { get; init; }
    /// <summary>The target's Hit Point maximum decreases by the damage it takes (Life Drain), until it finishes a Long Rest.</summary>
    public bool DrainsMaximum { get; init; }
    /// <summary>An effect inflicted on a failure besides the conditions (Slowing Breath, Weakening Breath); a target already under it is left out.</summary>
    public MonsterHindrance? Hindrance { get; init; }
    /// <summary>A failed save lets the monster possess the target (the ghost's Possession, <see cref="Combat.Fight.Absent"/>).</summary>
    public bool Possesses { get; init; }
    /// <summary>A failed save eats away a nonmagical metal item of the target (a rust monster's Antennae, <see cref="Characters.Corrosion"/>).</summary>
    public bool CorrodesMetal { get; init; }
    /// <summary>A magical effect (a spell cast by the monster): Magic Resistance applies to the save.</summary>
    public bool Magical { get; init; }
    /// <summary>The level a monster's spell is cast at, when this action stands for one (Globe of Invulnerability blocks levels 5 and lower); null: not a spell.</summary>
    public int? SpellLevel { get; init; }
    /// <summary>Damage the target takes at the start of each of its turns while it has <see cref="Condition"/> (the vrock's Spores: 1d10 Poison).</summary>
    public string? ConditionDamage { get; init; }
    public DamageType? ConditionDamageType { get; init; }
    /// <summary>The damage dice <see cref="MonsterHindrance.Weakened"/> subtracts from the target's damage rolls (default 1d4; the young gold dragon: 1d6).</summary>
    public string? HindranceDice { get; init; }
    /// <summary>A second damage of another type from the same action (Flame Strike: Fire and Radiant); half on a success unless <see cref="ExtraLater"/>.</summary>
    public string? ExtraDamage { get; init; }
    public DamageType? ExtraDamageType { get; init; }
    public bool ExtraLater { get; init; }
    /// <summary>A failed save leaves the target confused (Confusion): <see cref="Combat.Combatant.ConfusedDc"/>, a Wisdom save repeated at the end of its turns.</summary>
    public bool Confuses { get; init; }
    /// <summary>The Charmed condition is a domination (Dominate Person, Dominate Mind): the target obeys the monster and loses its turns (<see cref="Combat.Combatant.Dominated"/>).</summary>
    public bool Dominates { get; init; }
    /// <summary>The target has Advantage on the save because the caster is fighting it (Charm Person, Charm Monster).</summary>
    public bool TargetAdvantage { get; init; }
    /// <summary>Conditions inflicted on a failure besides <see cref="Condition"/> (the lamia's Corrupting Touch: Poisoned while Charmed).</summary>
    public IReadOnlyList<MonsterExtraCondition> Also { get; init; } = [];
    /// <summary>
    /// A failure inflicts <see cref="Condition"/> (and <see cref="Also"/>) only on a target with this many Hit Points or fewer,
    /// which then takes no damage; a target above takes the damage only (the incubus's Nightmare: 20).
    /// </summary>
    public int? ConditionUpTo { get; init; }
    /// <summary>Which damage ends a Charmed <see cref="Condition"/>; null: damage does when the action is <see cref="Magical"/> (a charm spell), never otherwise.</summary>
    public CharmBreak? CharmBreak { get; init; }

    /// <summary>
    /// This action's save as the common primitive: its damage, extra damage and condition (what follows a failure besides —
    /// grapple, charm, possession, hindrance… — stays the action's own).
    /// </summary>
    [JsonIgnore]
    public SaveEffect Save => new(Ability, Dc)
    {
        Damage = Damage is { } damage && DamageType is { } type ? new(damage, type) : null,
        HalfOnSuccess = HalfOnSuccess,
        ExtraDamage = ExtraDamage is { } extra && ExtraDamageType is { } extraType ? new(extra, extraType) : null,
        ExtraLater = ExtraLater,
        Condition = Condition is { } condition ? new(condition) { Until = Until, RepeatSave = RepeatSave, Worsens = Worsens, Lasting = Lasting } : null,
        Magical = Magical,
    };
}

/// <summary>
/// A spell of a stat block's "Spellcasting" (or of a trait casting spells, like Divine Aid) that the engine plays: a spell of
/// the catalog cast at <see cref="Level"/> (its slot level: the green hag's "Ray of Sickness (level 3 version)"), with the
/// stat block's save DC and spell attack bonus, <see cref="PerDay"/> times a day (null: at will). Its effect must be one the
/// engine resolves for a monster: a spell attack (Spiritual Weapon too), a saving throw (damage and/or a condition, any
/// area), Magic Missile's darts, healing, Command, Sleep, Invisibility (on itself), Spirit Guardians, Bless or Sanctuary.
/// </summary>
public sealed record MonsterSpellDefinition(string Spell, int Level, int Dc, int AttackBonus, int? PerDay = null)
{
    /// <summary>Cast as a Bonus Action (Divine Aid, the cultist's Spiritual Weapon, Unicorn’s Blessing).</summary>
    public bool BonusAction { get; init; }
    /// <summary>
    /// The daily uses are shared by every spell of the stat block with the same pool ("Divine Aid (3/Day). … casts Bless,
    /// Healing Word, or Sanctuary"); null: counted per spell ("2/Day Each").
    /// </summary>
    public string? Pool { get; init; }
    /// <summary>The spellcasting ability, for what adds its modifier (healing, Spiritual Weapon's damage).</summary>
    public Ability Ability { get; init; } = Ability.Wisdom;
    /// <summary>Only on another creature (Unicorn’s Blessing: "touches another creature").</summary>
    public bool OthersOnly { get; init; }
}

/// <summary>
/// One option of a stat block's "Legendary Actions" (<see cref="MonsterLegendaryActions.Options"/>): it always reuses an
/// attack, a save action, a heal or a move already in the stat block, never free text. The "kind" selects which.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(AttackLegendaryAction), "attack")]
[JsonDerivedType(typeof(SaveAttackLegendaryAction), "saveAttack")]
[JsonDerivedType(typeof(HealLegendaryAction), "heal")]
[JsonDerivedType(typeof(MoveLegendaryAction), "move")]
public abstract record LegendaryAction
{
    /// <summary>Unique among the stat block's legendary options (also a key of the state kept between rounds).</summary>
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public required LocalizedText Description { get; init; }
    /// <summary>Besides spending a use, this option itself can't be taken again until the start of the monster's next turn (the unicorn's Shimmering Shield).</summary>
    public bool OncePerRound { get; init; }
}

/// <summary>Makes one attack of <see cref="MonsterDefinition.Attacks"/> (the aboleth's Lash).</summary>
public sealed record AttackLegendaryAction : LegendaryAction
{
    public required string AttackId { get; init; }
}

/// <summary>
/// Uses one action of <see cref="MonsterDefinition.SaveAttacks"/> (its own target restriction, e.g. a Charmed or Grappled
/// target, still applies), then heals the monster by <see cref="Heal"/> regardless of the save's outcome (the aboleth's
/// Psychic Drain: Consume Memories, then regains 5 (1d10) Hit Points).
/// </summary>
public sealed record SaveAttackLegendaryAction : LegendaryAction
{
    public required string SaveAttackId { get; init; }
    public string? Heal { get; init; }

    /// <summary><see cref="Heal"/> as the common primitive.</summary>
    [JsonIgnore] public HealEffect? Healing => Heal is { } dice ? new(dice) : null;
}

/// <summary>
/// Heals the monster, or grants itself or an ally (<see cref="Ally"/>) Temporary Hit Points, without an attack or a save
/// (the unicorn's Shimmering Shield: Temporary Hit Points only — its +2 Armor Class until the unicorn's next turn is not
/// modeled, the game's simplification).
/// </summary>
public sealed record HealLegendaryAction : LegendaryAction
{
    public string? Heal { get; init; }
    public string? TemporaryHitPoints { get; init; }
    /// <summary><see cref="Heal"/> as the common primitive.</summary>
    [JsonIgnore] public HealEffect? Healing => Heal is { } dice ? new(dice) : null;
    /// <summary><see cref="TemporaryHitPoints"/> as the common primitive.</summary>
    [JsonIgnore] public TemporaryHitPointsEffect? TemporaryHitPointsGiven => TemporaryHitPoints is { } dice ? new(dice) : null;
    /// <summary>May target an ally (a monster, never a party character) instead of itself.</summary>
    public bool Ally { get; init; }
    public int RangeFeet { get; init; } = 5;
}

/// <summary>
/// Moves the monster toward a target without provoking Opportunity Attacks, then makes one attack of
/// <see cref="MonsterDefinition.Attacks"/> (the unicorn's Charging Horn).
/// </summary>
public sealed record MoveLegendaryAction : LegendaryAction
{
    public required string AttackId { get; init; }
    /// <summary>Feet of movement; null: half the monster's Speed.</summary>
    public int? Feet { get; init; }
}

/// <summary>
/// A stat block's "Legendary Actions" (SRD 5.2.1 has no separate lair actions: the lair variant only changes
/// <see cref="UsesInLair"/>, <see cref="LegendaryResistanceTrait.PerDayInLair"/> and <see cref="MonsterDefinition.ExperienceInLair"/>).
/// Immediately after another creature's turn, the monster may expend a use to take one of <see cref="Options"/>; it can't
/// while Incapacitated, and it regains every use at the start of its own turns.
/// </summary>
public sealed record MonsterLegendaryActions
{
    public required int Uses { get; init; }
    /// <summary>Uses while the fight is in the monster's lair (<see cref="Combat.Fight.Lair"/>); null: the same as <see cref="Uses"/>.</summary>
    public int? UsesInLair { get; init; }
    public required IReadOnlyList<LegendaryAction> Options { get; init; }
}

/// <summary>What a monster does best in a fight on a map, read from its stat block (<c>Combat/MonsterTactics.cs</c>).</summary>
public enum MonsterRole
{
    /// <summary>Large and strong: straight into the fray.</summary>
    Brute,
    Melee,
    /// <summary>Shoots at least as well as it strikes.</summary>
    Shooter,
    /// <summary>Strikes, then hides (Nimble Escape).</summary>
    Lurker,
    Caster,
    /// <summary>Hunts together (Pack Tactics): surrounds its prey.</summary>
    Pack,
}

/// <summary>How well a monster goes about a fight on a map, read from its Intelligence.</summary>
public enum MonsterDiscipline
{
    /// <summary>Intelligence 1–3: rushes at the nearest, through anything.</summary>
    Mindless,
    /// <summary>4–7: avoids visible dangers, changes target when it cannot reach it.</summary>
    Instinctive,
    /// <summary>8–11: cover, distance, no needless Opportunity Attack, attacks on the same target.</summary>
    Trained,
    /// <summary>12 and more: aims at spellcasters, keeps its areas off its own side.</summary>
    Cunning,
}

/// <summary>What a stat block says of its tactics when its figures would mislead: a role, a discipline; null: read from the stat block.</summary>
public sealed record MonsterTacticsDefinition(MonsterRole? Role = null, MonsterDiscipline? Discipline = null);

public sealed record MonsterDefinition
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    /// <summary>Size, type and alignment line, e.g. "Small Fey (Goblinoid), Chaotic Neutral".</summary>
    public required LocalizedText Type { get; init; }
    public required Size Size { get; init; }

    /// <summary>Whether the creature type of <see cref="Type"/> is <paramref name="type"/> (English name: "Undead", "Humanoid"…).</summary>
    public bool IsOfType(string type) => Type.English.Contains(type, StringComparison.OrdinalIgnoreCase);
    public required int ArmorClass { get; init; }
    public required int HitPoints { get; init; }
    /// <summary>E.g. "3d6", "2d8+2".</summary>
    public required string HitDice { get; init; }
    /// <summary>Walking speed in feet.</summary>
    public required int Speed { get; init; }
    /// <summary>Fly speed in feet (0: none). Fights use the better of the two speeds.</summary>
    public int FlySpeed { get; init; }

    /// <summary>It stays aloft even Incapacitated or Prone.</summary>
    public bool Hover { get; init; }
    /// <summary>Swim Speed in feet (0: none): the speed of an underwater fight, where its weapons are not impeded.</summary>
    public int SwimSpeed { get; init; }
    public required AbilityScores Abilities { get; init; }
    /// <summary>Saving throw bonuses differing from the ability modifier (e.g. the zombie's Wisdom +0).</summary>
    public IReadOnlyDictionary<Ability, int> SavingThrows { get; init; } = new Dictionary<Ability, int>();
    /// <summary>Skill bonuses of the stat block ("Skills Perception +5, Stealth +4"); other skills use the ability modifier.</summary>
    public IReadOnlyDictionary<Skill, int> Skills { get; init; } = new Dictionary<Skill, int>();
    /// <summary>Initiative modifier as written in the stat block.</summary>
    public required int Initiative { get; init; }
    /// <summary>"0", "1/8", "1/4", "1/2", "1", "2"…</summary>
    public required string ChallengeRating { get; init; }
    public required int Experience { get; init; }
    /// <summary>XP while the fight is in the monster's lair (<see cref="Combat.Fight.Lair"/>, e.g. "CR 10 (5,900 XP, or 7,200 in lair)"); null: the same as <see cref="Experience"/>.</summary>
    public int? ExperienceInLair { get; init; }
    public int ProficiencyBonus { get; init; } = 2;
    public IReadOnlyList<DamageType> Vulnerabilities { get; init; } = [];
    public IReadOnlyList<DamageType> Resistances { get; init; } = [];
    public IReadOnlyList<DamageType> Immunities { get; init; } = [];
    public IReadOnlyList<Condition> ConditionImmunities { get; init; } = [];
    public bool ExhaustionImmunity { get; init; }
    public int Darkvision { get; init; }
    public required IReadOnlyList<MonsterAttackDefinition> Attacks { get; init; }
    /// <summary>Actions forcing a saving throw instead of an attack roll (Constrict).</summary>
    public IReadOnlyList<MonsterSaveAttackDefinition> SaveAttacks { get; init; } = [];
    /// <summary>The spells of its "Spellcasting" the engine plays (a party character may Counterspell them).</summary>
    public IReadOnlyList<MonsterSpellDefinition> Spells { get; init; } = [];
    public IReadOnlyList<MonsterTrait> Traits { get; init; } = [];
    /// <summary>How it fights on a map, when its figures would mislead; null: read from them.</summary>
    public MonsterTacticsDefinition? Tactics { get; init; }
    /// <summary>The stat block's "Legendary Actions" (CR 11 and up); null for a monster without any.</summary>
    public MonsterLegendaryActions? LegendaryActions { get; init; }
    /// <summary>
    /// A stat block a spell summons (Find Steed's Otherworldly Steed, generated per spell level): no CR, never a foe the GM
    /// may start a fight against, left out of the GM's monster lists.
    /// </summary>
    public bool Summoned { get; init; }

    public bool Has<T>() where T : MonsterTrait => Traits.OfType<T>().Any();

    public int SavingThrow(Ability ability) =>
        SavingThrows.TryGetValue(ability, out var bonus) ? bonus : Abilities.Modifier(ability);

    /// <summary>The monster's bonus to an ability check with <paramref name="skill"/>.</summary>
    public int SkillModifier(Skill skill) =>
        Skills.TryGetValue(skill, out var bonus) ? bonus : Abilities.Modifier(Rpg.Systems.Srd521.Abilities.Skills.AbilityOf(skill));
}

/// <summary>Experience Points by Challenge Rating and XP budget per character (SRD 5.2.1, "Combat Encounters").</summary>
public static class ChallengeRatings
{
    private static readonly Dictionary<string, int> Xp = new()
    {
        ["0"] = 10, ["1/8"] = 25, ["1/4"] = 50, ["1/2"] = 100, ["1"] = 200, ["2"] = 450, ["3"] = 700, ["4"] = 1100,
        ["5"] = 1800, ["6"] = 2300, ["7"] = 2900, ["8"] = 3900, ["9"] = 5000, ["10"] = 5900, ["11"] = 7200, ["12"] = 8400,
        ["13"] = 10000, ["14"] = 11500, ["15"] = 13000, ["16"] = 15000, ["17"] = 18000, ["19"] = 22000, ["20"] = 25000, ["21"] = 33000, ["22"] = 41000, ["23"] = 50000, ["24"] = 62000, ["30"] = 155000,
    };

    /// <summary>The numeric value of a Challenge Rating ("1/4" → 0.25).</summary>
    public static decimal Value(string challengeRating) =>
        challengeRating.Split('/') is [var n, var d] ? decimal.Parse(n) / decimal.Parse(d) : decimal.Parse(challengeRating);

    /// <summary>XP of a creature of this CR (CR 0 is worth 0 or 10 XP), null if the CR is not in the table.</summary>
    public static int? ExperienceFor(string challengeRating) => Xp.TryGetValue(challengeRating, out var xp) ? xp : null;

    /// <summary>Low / Moderate / High XP budget per character for levels 1 to 20.</summary>
    public static IReadOnlyList<(int Low, int Moderate, int High)> BudgetPerCharacter { get; } =
    [
        (50, 75, 100), (100, 150, 200), (150, 225, 400), (250, 375, 500), (500, 750, 1100),
        (600, 1000, 1400), (750, 1300, 1700), (1000, 1700, 2100), (1300, 2000, 2600), (1600, 2300, 3100),
        (1900, 2900, 4100), (2200, 3700, 4700), (2600, 4200, 5400), (2900, 4900, 6200), (3300, 5400, 7800),
        (3800, 6100, 9800), (4500, 7200, 11700), (5000, 8700, 14200), (5500, 10700, 17200), (6400, 13200, 22000),
    ];
}
