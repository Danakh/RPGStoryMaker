using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Monster features of the stat blocks of Challenge Rating 6–7: Deflect Missile (the stone giant's Reaction against ranged
/// attack rolls, recharged on its turns) and the damage a condition inflicted by a save action deals at the start of each of
/// the target's turns (the vrock's Spores). Nothing here adds saved state: both live in <see cref="Combatant.SpellsCast"/>.
/// </summary>
public sealed partial class Fight
{
    private const string DeflectMissileKey = "trait:deflect-missile";
    private const string ConditionDamagePrefix = "dot:";

    // ───────────── Deflect Missile ─────────────

    /// <summary>Whether the monster's Deflect Missile has been used and waits for its recharge.</summary>
    private static bool DeflectMissileSpent(Combatant monster) => monster.SpellsCast.GetValueOrDefault(DeflectMissileKey) > 0;

    /// <summary>At the start of the monster's turn, a spent Deflect Missile rolls its recharge.</summary>
    private void RechargeTraits(Combatant monster)
    {
        if (monster.Monster?.Traits.OfType<DeflectMissileTrait>().FirstOrDefault() is not { } deflect || !DeflectMissileSpent(monster))
            return;
        int d6 = _random.NextInt(1, 6);
        if (d6 < deflect.Recharge)
            return;
        monster.SpellsCast = new Dictionary<string, int>(monster.SpellsCast) { [DeflectMissileKey] = 0 };
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} : {deflect.Name[l]} se recharge (1d6 [{d6}]).", $"{monster.Name[l]}: {deflect.Name[l]} recharges (1d6 [{d6}]).")));
    }

    private (Combatant Monster, Combatant Attacker)? _pendingMonsterRedirect;

    /// <summary>
    /// Deflect Missile: a ranged attack roll that hits the monster and deals Bludgeoning, Piercing or Slashing damage is
    /// reduced; if it falls to 0, the force is hurled back (<see cref="MonsterRedirect"/>).
    /// </summary>
    private int DeflectMissile(Combatant attacker, AttackOption option, Combatant target, int total, List<LocalizedText> parts)
    {
        if (target.IsPlayer || !attacker.OnPartySide || total <= 0 || option.Melee || target.ReactionUsed || target.Incapacitated
            || option.DamageType is not (DamageType.Bludgeoning or DamageType.Piercing or DamageType.Slashing)
            || target.Monster?.Traits.OfType<DeflectMissileTrait>().FirstOrDefault() is not { } deflect || DeflectMissileSpent(target))
            return total;
        target.ReactionUsed = true;
        target.SpellsCast = new Dictionary<string, int>(target.SpellsCast) { [DeflectMissileKey] = 1 };
        var (reduction, text) = RollDamage(DiceExpression.Parse(deflect.Reduction), critical: false, greatWeapon: false);
        parts.Add(LocalizedText.Create(l => $"− {deflect.Name[l]} {text}"));
        int left = Math.Max(0, total - reduction);
        if (left == 0 && !attacker.Dead)
            _pendingMonsterRedirect = (target, attacker);
        return left;
    }

    /// <summary>Deflect Missile reduced the damage to 0: the monster hurls the force at the attacker (a saving throw).</summary>
    private void MonsterRedirect()
    {
        if (_pendingMonsterRedirect is not var (monster, attacker))
            return;
        _pendingMonsterRedirect = null;
        var deflect = monster.Monster!.Traits.OfType<DeflectMissileTrait>().First();
        if (attacker.Dead || IsOver || RangeBetween(monster, attacker).Feet() > 60 || !CanSee(monster, attacker))
            return;
        var save = RollSave(attacker, deflect.Ability, deflect.Dc, null);
        Say(LocalizedText.Create(l => $"  {deflect.Name[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(attacker, deflect.Ability))[l]}"));
        if (save.Success == true)
            return;
        var (value, text) = RollDamage(DiceExpression.Parse(deflect.Damage), critical: false, greatWeapon: false);
        Damage(monster, MonsterActionSource("deflect-missile", deflect.Name, DamageType.Force, null), attacker, value, DamageType.Force, critical: false, LocalizedText.Invariant(text));
    }

    // ───────────── Damage of a condition at the start of the target's turns ─────────────

    /// <summary>The target failed a save action that burns it while it has the condition (Spores): remembered on the target.</summary>
    private static void StartConditionDamage(Combatant monster, MonsterSaveAttackDefinition action, Combatant target) =>
        target.SpellsCast = new Dictionary<string, int>(target.SpellsCast) { [ConditionDamagePrefix + monster.Id + ":" + action.Id] = 1 };

    /// <summary>Start of a turn: each condition-damage the creature suffers hurts it while it still has the condition, else is forgotten.</summary>
    private void ConditionTurnDamage(Combatant c)
    {
        foreach (var key in c.SpellsCast.Keys.Where(k => k.StartsWith(ConditionDamagePrefix, StringComparison.Ordinal)).ToList())
        {
            var ids = key[ConditionDamagePrefix.Length..].Split(':');
            var source = _order.FirstOrDefault(o => o.Id == ids[0]);
            var action = source?.Monster?.SaveAttacks.FirstOrDefault(a => a.Id == ids[1]);
            if (action?.Condition is not { } condition || action.ConditionDamage is not { } dice || action.ConditionDamageType is not { } type || !c.Conditions.Has(condition))
            {
                var kept = new Dictionary<string, int>(c.SpellsCast);
                kept.Remove(key);
                c.SpellsCast = kept;
                continue;
            }
            if (c.Dead || IsOver)
                return;
            var (value, text) = RollDamage(DiceExpression.Parse(dice), critical: false, greatWeapon: false);
            Damage(source!, MonsterActionSource(action.Id, action.Name, type, null), c, value, type, critical: false, LocalizedText.Invariant(text));
        }
    }
}
