using System.Text.Json.Serialization;
using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;

namespace Rpg.Systems.Srd521.Definitions;

public enum SpellSchool { Abjuration, Conjuration, Divination, Enchantment, Evocation, Illusion, Necromancy, Transmutation }

public enum SpellCastingTime { Action, BonusAction, Reaction, Minute, TenMinutes, Hour, EightHours, TwelveHours, TwentyFourHours }

/// <summary>A spell of the SRD (content: spells.json). Only the spells the game needs so far are in the catalog.</summary>
public sealed record SpellDefinition
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    /// <summary>0 for a cantrip.</summary>
    public required int Level { get; init; }
    public required SpellSchool School { get; init; }
    public required SpellCastingTime CastingTime { get; init; }
    public bool Ritual { get; init; }
    /// <summary>Range in feet; null for a spell on yourself ("Self"), 0 for "Touch".</summary>
    public int? RangeFeet { get; init; }
    /// <summary>E.g. "V, S, M".</summary>
    public required string Components { get; init; }
    public LocalizedText? Material { get; init; }

    /// <summary>
    /// The value in GP of a costly material component that the spell consumes (Revivify: a diamond of 300 GP); null when it has
    /// none worth counting. The game's rule: the party pays it in coins (<see cref="Magic.Resurrection"/>); a cast without that
    /// sum in the party's purses is refused.
    /// </summary>
    public int? MaterialCostGp { get; init; }
    public bool Concentration { get; init; }
    public required LocalizedText Duration { get; init; }

    /// <summary>
    /// The duration in game minutes (<see cref="Duration"/> read: "8 hours" = 480, "Concentration, up to 1 hour" = 60), for
    /// the effects counted down as time passes; null for instantaneous spells and those of a round.
    /// </summary>
    [JsonIgnore]
    public int? DurationMinutes => Rpg.Game.World.GameTime.Parse(Duration.English);
    /// <summary>Class spell lists the spell belongs to: "cleric", "wizard", "druid"…</summary>
    public required IReadOnlyList<string> Lists { get; init; }
    public required LocalizedText Description { get; init; }
    /// <summary>Mechanical effect resolved by the engine; null for a purely narrative spell (the GM describes it).</summary>
    public SpellEffect? Effect { get; init; }
    /// <summary>What a higher-level spell slot adds ("Using a Higher-Level Spell Slot"), per slot level above the spell's; null when nothing.</summary>
    public SpellUpcast? Upcast { get; init; }

    public bool IsCantrip => Level == 0;
}

/// <summary>
/// Bonus per spell slot level above the spell's level: extra <see cref="Dice"/> of damage or healing (e.g. "2d8"),
/// <see cref="Count"/> more darts or rays, <see cref="Targets"/> more creatures, <see cref="HitPoints"/> more Hit Points (Aid).
/// </summary>
public sealed record SpellUpcast(string? Dice = null, int Count = 0, int Targets = 0, int HitPoints = 0)
{
    /// <summary><paramref name="baseDice"/> increased for <paramref name="extraLevels"/> slot levels: "2d8" + 1 level of "2d8" = "4d8".</summary>
    public static string AddDice(string baseDice, string? perLevel, int extraLevels)
    {
        if (perLevel is null || extraLevels <= 0)
            return baseDice;
        var b = System.Text.RegularExpressions.Regex.Match(baseDice, @"^(\d+)d(\d+)(.*)$");
        var p = System.Text.RegularExpressions.Regex.Match(perLevel, @"^(\d+)d(\d+)$");
        if (b.Success && p.Success && b.Groups[2].Value == p.Groups[2].Value)
            return $"{int.Parse(b.Groups[1].Value) + extraLevels * int.Parse(p.Groups[1].Value)}d{b.Groups[2].Value}{b.Groups[3].Value}";
        return baseDice + string.Concat(Enumerable.Repeat("+" + perLevel, extraLevels));
    }
}

/// <summary>What the engine resolves when a spell is cast. Polymorphic (<c>"type"</c> discriminator) like grants.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SpellAttackEffect), "attack")]
[JsonDerivedType(typeof(SpellSaveEffect), "save")]
[JsonDerivedType(typeof(SpellHealEffect), "heal")]
[JsonDerivedType(typeof(SpellMissilesEffect), "missiles")]
[JsonDerivedType(typeof(SpellRaysEffect), "rays")]
[JsonDerivedType(typeof(SpellSpecialEffect), "special")]
[JsonDerivedType(typeof(SpellSmiteEffect), "smite")]
public abstract record SpellEffect
{
    /// <summary>The exact area of an effect that has one, for fights on a map.</summary>
    public AreaOfEffect? Shape { get; init; }
}

/// <summary>Who a spell with a saving throw affects.</summary>
public enum SpellArea
{
    /// <summary>One creature.</summary>
    Single,
    /// <summary>Every enemy in melee (cone or cube from the caster: Burning Hands, Thunderwave).</summary>
    Melee,
    /// <summary>A group of enemies at one distance (a sphere or square aimed at them: Sleep, Entangle).</summary>
    Group,
    /// <summary>Every enemy within 30 feet (melee and near: a 30-foot Cone from the caster, Fear).</summary>
    Near,
}

/// <summary>Spell attack roll (ranged or melee) dealing damage, with an optional rider on a hit.</summary>
/// <param name="Scaling">Cantrip damage dice increase at levels 5, 11 and 17.</param>
/// <param name="Rider">"advantageNextAttack" (Guiding Bolt), "noOpportunityAttacks" (Shocking Grasp), "slow10" (Ray of Frost),
/// "spiritualWeapon" (Spiritual Weapon: a force within the spell's range attacks, again as a Bonus Action on later turns),
/// "vampiricTouch" (Vampiric Touch: the caster regains half the damage dealt; the attack again as a Magic action on later turns),
/// "chromatic" (Chromatic Orb, Sorcerous Burst: the damage type chosen among Acid, Cold, Fire, Lightning, Poison, Thunder — the engine picks the best).</param>
/// <param name="AddModifier">The spellcasting ability modifier is added to the damage.</param>
public sealed record SpellAttackEffect(bool Melee, string Damage, DamageType DamageType, bool Scaling = false, string? Rider = null, bool AddModifier = false) : SpellEffect
{
    [JsonIgnore] public DiceExpression Dice => DiceExpression.Parse(Damage);

    /// <summary>A miss deals half the damage (Acid Arrow).</summary>
    public bool HalfOnMiss { get; init; }
    /// <summary>On a hit, these dice of the same type again at the end of the target's next turn (Acid Arrow).</summary>
    public string? LaterDamage { get; init; }
    /// <summary>
    /// Hit or miss, the target and each creature within 5 feet of it save or take this damage (Ice Knife). The dice a higher
    /// slot adds are then the burst's, not the attack's.
    /// </summary>
    public SpellBurst? Burst { get; init; }
}

/// <summary>The burst of a spell attack (Ice Knife): <see cref="Damage"/> dice of <see cref="DamageType"/> on a failed save, nothing on a success.</summary>
public sealed record SpellBurst(Ability Ability, string Damage, DamageType DamageType);

/// <summary>A saving throw against the caster's spell save DC: damage (half on a success if <see cref="HalfOnSuccess"/>) and/or a condition on a failure.</summary>
/// <param name="Push">Thunderwave: creatures failing the save are pushed away (melee → near).</param>
/// <param name="CreatureType">Only creatures of this type can be targeted (Hold Person: "Humanoid"), see <see cref="MonsterDefinition.IsOfType"/>.</param>
/// <param name="RepeatSave">The target repeats the save at the end of each of its turns, ending the condition on a success.</param>
/// <param name="FightAdvantage">The target has Advantage on the save when the caster is fighting it (Charm Person).</param>
/// <param name="ReachFeet">How far the area reaches for a spell with a range of Self aimed in a direction (Lightning Bolt's Line), or for a
/// <see cref="SpellArea.Near"/> area from the caster (Cone of Cold: 60 feet; 30 by default).</param>
/// <param name="Flee">Creatures failing the save flee on their turns (Fear), until the spell ends.</param>
/// <param name="Sap">A creature failing the save has Disadvantage on its next attack roll (Vicious Mockery).</param>
/// <param name="Outline">A creature failing the save is outlined: attack rolls against it have Advantage while the spell lasts (Faerie Fire).</param>
/// <param name="Lingers">The area stays on the ground (Grease, Black Tentacles) or on the spot (Wall of Fire): an enemy ending its turn there saves again (<c>Combat.LingeringArea</c>), taking the damage again when the spell has some (Cloudkill, Insect Plague: for as long as the Concentration lasts).</param>
/// <param name="ExtraDamage">A second damage roll of another type dealt by the same spell (Ice Storm's Cold with its Bludgeoning), halved on a success like the first when <see cref="HalfOnSuccess"/>.</param>
/// <param name="ExtraLater">The extra damage is dealt on a failed save only, at the end of the target's next turn (Vitriolic Sphere).</param>
/// <param name="RecurringDamage">A failed save: the damage again at the end of each of the target's turns while its repeated save fails (Phantasmal Killer, same dice as <see cref="Damage"/> unless <see cref="RecurringDamageDice"/> says otherwise); a successful first save ends the spell.</param>
/// <param name="RecurringDamageDice">The recurring damage's own dice, when they differ from the first failed save's (Weird: 10d10 then 5d10); null reuses <see cref="Damage"/> (Phantasmal Killer).</param>
/// <param name="Confuse">A creature failing the save is confused (Confusion): on its turns it does nothing on a 1d10 of 1 to 6, until a repeated save succeeds.</param>
public sealed record SpellSaveEffect(Ability Ability, SpellArea Area = SpellArea.Single, string? Damage = null, DamageType? DamageType = null,
    bool HalfOnSuccess = false, bool Scaling = false, Condition? Condition = null, bool Push = false, string? CreatureType = null, bool RepeatSave = false,
    bool FightAdvantage = false, int? ReachFeet = null, bool Flee = false, bool Sap = false, bool Outline = false, bool Lingers = false, string? ExtraDamage = null, DamageType? ExtraDamageType = null,
    bool ExtraLater = false, bool RecurringDamage = false, string? RecurringDamageDice = null, bool Confuse = false) : SpellEffect
{
    /// <summary>On a map only, its area stays with its condition while the caster concentrates (Web); on zones it catches those there when it is cast.</summary>
    public bool LingersOnMap { get; init; }

    /// <summary>The area it leaves is Heavily Obscured (Cloudkill), on a map.</summary>
    public bool Obscures { get; init; }

    /// <summary>The spell's save as the common primitive, at the caster's <paramref name="dc"/> with its damage dice as cast (upcast, scaled).</summary>
    public SaveEffect AsSave(int dc, string? damage, string? extraDamage) => new(Ability, dc)
    {
        Damage = damage is not null && DamageType is { } type ? new(damage, type) : null,
        HalfOnSuccess = HalfOnSuccess,
        ExtraDamage = extraDamage is not null && ExtraDamageType is { } extraType ? new(extraDamage, extraType) : null,
        ExtraLater = ExtraLater,
        Condition = Condition is { } condition ? new(condition) { RepeatSave = RepeatSave } : null,
        Magical = true,
    };
}

/// <summary>Healing: dice plus the spellcasting ability modifier. <paramref name="Mass"/>: every wounded character of the party (Mass Healing Word, Mass Cure Wounds), one roll.</summary>
public sealed record SpellHealEffect(string Dice, bool AddModifier = true, bool Mass = false) : SpellEffect
{
    /// <summary>The healing of the spell cast with <paramref name="plan"/>: its dice increased for the slot used.</summary>
    public HealEffect Healing(Magic.CastPlan plan) => new(plan.Dice(Dice));
}

/// <summary>Darts that hit automatically (Magic Missile).</summary>
public sealed record SpellMissilesEffect(int Count, string Damage, DamageType DamageType) : SpellEffect;

/// <summary>Rays, each with its own ranged spell attack (Scorching Ray); once the target is down, the next ones go to the nearest enemy in range.</summary>
/// <param name="Beams">Eldritch Blast: one beam more at levels 5, 11 and 17 (the damage of a beam doesn't increase).</param>
public sealed record SpellRaysEffect(int Count, string Damage, DamageType DamageType, bool Beams = false) : SpellEffect;

/// <summary>
/// An effect with its own rules in the engine, by id: "bless", "shield-of-faith", "mage-armor", "shield", "guidance", "sanctuary",
/// "shillelagh", "stabilize", "sleep", "command", "goodberry", "aid", "lesser-restoration", "invisibility", "misty-step",
/// "spirit-guardians", "haste", "divine-favor", "heroism", "protection-from-evil-and-good", "magic-weapon",
/// "hunters-mark", "barkskin", "longstrider", "pass-without-trace", "dragons-breath", "hex", "blur", "false-life", "remove-curse", "mending", "dispel-magic", "enlarge-reduce", "fly", "see-invisibility", "fog-cloud" (on a map only),
/// "death-ward", "freedom-of-movement", "greater-invisibility", "stoneskin", "fire-shield", "conjure-woodland-beings", "conjure-minor-elementals", "giant-insect", "dimension-door", "mislead", "dispel-evil-and-good", "greater-restoration", "summon-dragon", "animate-objects", "revive", "raise-dead", "reincarnate", "gentle-repose",
/// "animal-shapes", "antimagic-field", "holy-aura", "mind-blank", "earthquake", "maze", "power-word-stun",
/// "foresight", "mass-heal", "power-word-heal", "power-word-kill", "true-resurrection", "wish" (level 9; "gate", "imprisonment",
/// "prismatic-wall", "shapechange", "storm-of-vengeance", "time-stop", "true-polymorph" and "astral-projection" are purely narrative: no effect field, like Polymorph).
/// </summary>
public sealed record SpellSpecialEffect(string Id) : SpellEffect;

/// <summary>
/// A smite (Bonus Action right after hitting with a Melee weapon or an Unarmed Strike): <see cref="Damage"/> more, plus
/// <see cref="ExtraDamage"/> against creatures of <see cref="ExtraVsTypes"/> (Divine Smite: Fiends, Undead). In fights the
/// player prepares it, and it is cast on the next melee hit of the turn.
/// </summary>
/// <param name="Rider">"searing" (the damage again at the start of each of the target's turns until a Constitution save),
/// "shining" (attack rolls against the target have Advantage, Concentration), "ensnaring" (Strength save or Restrained, the damage
/// again at the start of each of its turns while Restrained, Concentration).</param>
/// <param name="AnyWeapon">After a hit with any weapon, ranged too (Ensnaring Strike); else Melee weapons and Unarmed Strikes.</param>
public sealed record SpellSmiteEffect(string Damage, DamageType DamageType, string? Rider = null, string? ExtraDamage = null, IReadOnlyList<string>? ExtraVsTypes = null,
    bool AnyWeapon = false) : SpellEffect;
