using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Spells of level 6 that need rules of their own: Chain Lightning's chained targets, Disintegrate's flat "+40" damage,
/// Flesh to Stone's escalation to Petrified, Harm's Hit Point maximum reduction, Heal's flat healing and condition
/// removal, Irresistible Dance's Charmed dancer, Globe of Invulnerability and True Seeing (lasting effects told and,
/// for True Seeing, read by <see cref="Fight.SeesInvisible"/>) (handlers registered in <see cref="Fight.SpecialSpells"/>
/// through <see cref="Level6Specials"/>). No character reaches a level 6 spell slot yet (level cap 10, highest slots at
/// 9): they are cast from Spell Scrolls, like the half-casters' level 4–5 spells.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Chain Lightning ─────────────

    /// <summary>
    /// The target, plus up to three (one more per spell slot level above 6) of the nearest other enemies: each makes its
    /// own Dexterity saving throw against the same rolled damage.
    /// </summary>
    private void ChainLightning(SpecialCast cast)
    {
        var target = cast.Target!;
        int extraBolts = 3 + (cast.Plan.Spell.Spell.Upcast?.Targets ?? 0) * cast.Plan.ExtraLevels;
        var targets = new List<Combatant> { target };
        targets.AddRange(Enemies.Where(e => e != target && !e.Dead && !Absent(e)).OrderBy(e => RangeOf(e).Feet()).Take(extraBolts));
        var (value, text) = RollDamage(DiceExpression.Parse("10d8"), critical: false, greatWeapon: false);
        foreach (var t in targets)
        {
            if (t.Dead)
                continue;
            var result = RollSave(t, Ability.Dexterity, cast.Dc, null, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(t, Ability.Dexterity))[l]));
            bool failed = result.Success != true;
            int amount = failed ? value : value / 2;
            if (amount > 0)
                Damage(cast.Caster, SpellSource(cast.Spell, DamageType.Lightning), t, amount, DamageType.Lightning, critical: false,
                    LocalizedText.Invariant(text + (failed ? "" : " / 2")));
        }
    }

    // ───────────── Disintegrate ─────────────

    /// <summary>
    /// A failed Dexterity save: 10d6 + 40 Force damage, no damage at all on a success (not half: a flat "+40" bonus, which
    /// <see cref="Fight.RollDamage"/>'s dice-only rolling cannot add on its own, hence the special handler).
    /// </summary>
    private void Disintegrate(SpecialCast cast)
    {
        var target = cast.Target!;
        var result = RollSave(target, Ability.Dexterity, cast.Dc, null, magical: true);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Dexterity))[l]));
        if (result.Success == true || target.Dead)
            return;
        string dice = SpellUpcast.AddDice("10d6", cast.Spell.Upcast?.Dice, cast.Plan.ExtraLevels);
        var (value, text) = RollDamage(DiceExpression.Parse(dice), critical: false, greatWeapon: false);
        Damage(cast.Caster, SpellSource(cast.Spell, DamageType.Force), target, value + 40, DamageType.Force, critical: false, LocalizedText.Invariant($"{text} + 40"));
    }

    // ───────────── Flesh to Stone ─────────────

    /// <summary>
    /// A failed Constitution save: Restrained, with a repeated save at the end of each of the target's turns (the game's
    /// simplification of the SRD's "three of a kind": here a single failed repeat turns it into Petrified, like the
    /// basilisk's and cockatrice's Petrifying Gaze already do).
    /// </summary>
    private void FleshToStone(SpecialCast cast)
    {
        var target = cast.Target!;
        var result = RollSave(target, Ability.Constitution, cast.Dc, Condition.Restrained, magical: true);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Constitution))[l]));
        if (result.Success == true || target.Dead)
            return;
        Inflict(target, Condition.Restrained, cast.Spell.Name);
        target.ConcentrationBy = cast.Caster.Id;
        target.SpellConditions = [.. target.SpellConditions, Condition.Restrained.ToString()];
        Hold(target, cast.Dc, Condition.Restrained, Ability.Constitution);
        target.HoldWorsens = Condition.Petrified;
    }

    // ───────────── Harm ─────────────

    /// <summary>A failed Constitution save: 14d6 Necrotic damage (half on a success), the Hit Point maximum reduced by the same amount, never below 1.</summary>
    private void Harm(SpecialCast cast)
    {
        var target = cast.Target!;
        var result = RollSave(target, Ability.Constitution, cast.Dc, null, magical: true);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Constitution))[l]));
        var (value, text) = RollDamage(DiceExpression.Parse("14d6"), critical: false, greatWeapon: false);
        bool failed = result.Success != true;
        int amount = failed ? value : value / 2;
        if (amount <= 0 || target.Dead)
            return;
        int dealt = Damage(cast.Caster, SpellSource(cast.Spell, DamageType.Necrotic), target, amount, DamageType.Necrotic, critical: false,
            LocalizedText.Invariant(text + (failed ? "" : " / 2")));
        if (target.Dead)
            return;
        int reduction = Math.Min(dealt, Math.Max(0, target.MaxHitPoints - 1));
        if (reduction <= 0)
            return;
        target.MaxHitPoints -= reduction;
        target.HitPoints = Math.Min(target.HitPoints, target.MaxHitPoints);
        Say(LocalizedText.Create(l => l.Pick($"  Maximum de points de vie de {target.Name[l]} réduit de {reduction} ({cast.Spell.Name[l]}) : {target.MaxHitPoints}.",
            $"  {target.Name[l]}’s Hit Point maximum decreases by {reduction} ({cast.Spell.Name[l]}): {target.MaxHitPoints}.")));
    }

    // ───────────── Heal ─────────────

    /// <summary>70 Hit Points (10 more per spell slot level above 6), and the Blinded, Deafened and Poisoned conditions end.</summary>
    private void HealSpell(SpecialCast cast)
    {
        var target = cast.Target ?? cast.Caster;
        int amount = 70 + (cast.Plan.Spell.Spell.Upcast?.HitPoints ?? 0) * cast.Plan.ExtraLevels;
        int healed = Heal(target, amount);
        foreach (var condition in new[] { Condition.Blinded, Condition.Deafened, Condition.Poisoned })
            target.Conditions = target.Conditions.Without(condition);
        Say(LocalizedText.Create(l => l.Pick($"  +{healed} PV ({target.HitPoints}/{target.MaxHitPoints}) ; fin des états Assourdi, Aveuglé et Empoisonné sur {target.Name[l]}.",
            $"  +{healed} HP ({target.HitPoints}/{target.MaxHitPoints}); the Blinded, Deafened and Poisoned conditions end on {target.Name[l]}.")));
    }

    // ───────────── Irresistible Dance ─────────────

    /// <summary>
    /// A failed Wisdom save: Charmed, outlined so attack rolls against the dancer have Advantage, until a repeated save
    /// (an action to collect itself) succeeds. A successful first save only costs the target its movement (not modeled: no
    /// combat effect follows from it).
    /// </summary>
    private void IrresistibleDance(SpecialCast cast)
    {
        var target = cast.Target!;
        var result = RollSave(target, Ability.Wisdom, cast.Dc, Condition.Charmed, magical: true);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Wisdom))[l]));
        if (result.Success == true || target.Dead)
            return;
        Inflict(target, Condition.Charmed, cast.Spell.Name);
        target.Shining = true;
        target.ConcentrationBy = cast.Caster.Id;
        target.SpellConditions = [.. target.SpellConditions, Condition.Charmed.ToString()];
        Hold(target, cast.Dc, Condition.Charmed, Ability.Wisdom);
    }

    /// <summary>The handlers of the level 6 special spells.</summary>
    internal static IReadOnlyList<SpecialSpell> Level6Specials { get; } =
    [
        new("chain-lightning")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) => fight.ChainLightning(cast),
        },
        new("disintegrate")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) => fight.Disintegrate(cast),
        },
        new("flesh-to-stone")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) => fight.FleshToStone(cast),
        },
        new("harm")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) => fight.Harm(cast),
        },
        new("heal")
        {
            TargetsAlly = true,
            Cast = (fight, cast) => fight.HealSpell(cast),
        },
        new("irresistible-dance")
        {
            NeedsEnemy = true,
            Cast = (fight, cast) => fight.IrresistibleDance(cast),
        },
        // Globe of Invulnerability: spells of level 5 or lower (every monster spell modeled so far) have no effect on the
        // caster while it holds (Fight.Immune, FightMonsterActions.cs); the higher-level nuance is not modeled.
        new("globe-of-invulnerability")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("un sort du 5e niveau ou inférieur lancé depuis l’extérieur n’a aucun effet sur vous (Concentration).",
                "a spell of level 5 or lower cast from outside has no effect on you (Concentration).")),
        },
        // True Seeing: Truesight (Fight.SeesInvisible reads the same lasting effect as See Invisibility); cast on oneself only (simplification).
        new("true-seeing")
        {
            Cast = (fight, cast) => fight.Say(cast.Line("Vision lucide sur 36 m : vous voyez les créatures et objets Invisibles comme s’ils étaient visibles (1 heure).",
                "Truesight with a range of 120 feet: you see Invisible creatures and objects as if they were visible (1 hour).")),
        },
    ];
}
