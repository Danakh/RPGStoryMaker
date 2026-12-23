using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// The common effect vocabulary in fights (<see cref="SaveEffect"/>, <see cref="ConditionEffect"/>): what a failed or
/// successful save does to one target, whoever forces it — a party character's spell, a monster's action or spell, a magic
/// item, an area left on the ground. Each caller rolls the saves and the damage (once for every target) and keeps what is
/// its own (a spell's Concentration, a monster's charm or grapple); the damage taken and the condition given are decided here.
/// Healing (<see cref="HealEffect"/>) and Temporary Hit Points (<see cref="TemporaryHitPointsEffect"/>) are rolled and given here too.
/// </summary>
public sealed partial class Fight
{
    /// <summary>
    /// The name of <paramref name="c"/>'s Evasion when it applies now — a party character's class feature, a stat block's
    /// trait —, null while it is Incapacitated or has none.
    /// </summary>
    private LocalizedText? EvasionOf(Combatant c) =>
        c.Incapacitated ? null
        : c.IsPlayer ? StatsOf(c).EvasionSource
        : c.Monster?.Traits.OfType<EvasionTrait>().FirstOrDefault()?.Name;

    /// <summary>
    /// The damage of <paramref name="save"/> on <paramref name="target"/>, rolled as <paramref name="rolled"/>: all of it on a
    /// failure, half or none on a success, as the target's Evasion changes it. Returns the damage dealt.
    /// </summary>
    /// <param name="extra">The roll is <see cref="SaveEffect.ExtraDamage"/>, not <see cref="SaveEffect.Damage"/>.</param>
    /// <param name="halfOnSuccess">Half damage on a success for this caster even when the effect deals none (Potent Cantrip).</param>
    private int SaveDamage(Combatant source, AttackOption option, Combatant target, SaveEffect save, (int Value, string Text) rolled, DamageType type,
        bool failed, bool extra = false, bool halfOnSuccess = false)
    {
        if (extra && save.ExtraLater)
        {
            if (failed)
                DealLater(source, target, rolled, type, option.Name);
            return 0;
        }
        var evasion = EvasionOf(target);
        if (!extra && evasion is not null && save.Evaded(true))
            Say(LocalizedText.Create(l => $"  {target.Name[l]} — {evasion[l]}"));
        int amount = extra ? save.ExtraDamageTaken(rolled.Value, failed, evasion is not null) : save.DamageTaken(rolled.Value, failed, evasion is not null, halfOnSuccess);
        if (amount <= 0)
            return 0;
        return Damage(source, option, target, amount, type, critical: false, LocalizedText.Invariant(rolled.Text + (amount < rolled.Value ? " / 2" : "")));
    }

    /// <summary>
    /// The condition of a failed <paramref name="save"/> (<see cref="SaveEffect.Condition"/>) given to <paramref name="target"/>
    /// by <paramref name="name"/>: ending by itself as its data says (measured from <paramref name="source"/>'s turns for the
    /// source's own), held by the repeated save, outlasting the fight. Nothing when the target already has it or is immune.
    /// Returns whether this effect gave it the condition.
    /// </summary>
    private bool ApplyCondition(Combatant target, SaveEffect save, LocalizedText name, Combatant source)
    {
        if (save.Condition is not { } effect || target.Dead || target.Conditions.Has(effect.Condition))
            return false;
        InflictUntil(target, effect.Condition, name, effect.Until, source);
        if (!target.Conditions.Has(effect.Condition))
            return false;
        if (effect.RepeatSave)
        {
            Hold(target, save.Dc, effect.Condition, save.Ability);
            target.HoldWorsens = effect.Worsens;
        }
        Outlasts(target, effect.Worsens ?? effect.Condition, effect.Lasting);
        return true;
    }

    /// <summary><paramref name="heal"/> rolled (plus <paramref name="bonus"/>): <paramref name="target"/> regains that many Hit Points. Returns those regained and the roll.</summary>
    private (int Healed, DiceRollResult Roll) RegainHitPoints(Combatant target, HealEffect heal, int bonus = 0)
    {
        var roll = heal.Roll(_random);
        return (Heal(target, HealEffect.Amount(roll.Total, bonus)), roll);
    }

    /// <summary>A monster's healing told: "  Gobelin récupère 5 PV (1d10 : [5] = 5) : 12/15."</summary>
    private void SayRegained(Combatant target, int healed, DiceRollResult roll, int bonus = 0) =>
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} récupère {healed} PV", $"  {target.Name[l]} regains {healed} HP")
            + $" ({roll.Describe(l)}{(bonus == 0 ? "" : " " + Text.RulesText.Signed(bonus))})" + l.Pick(" : ", ": ") + $"{target.HitPoints}/{target.MaxHitPoints}."));

    /// <summary><paramref name="effect"/> rolled: <paramref name="target"/> keeps those Temporary Hit Points or its own, the higher. Returns the roll.</summary>
    private DiceRollResult GainTemporaryHitPoints(Combatant target, TemporaryHitPointsEffect effect)
    {
        var roll = new DiceRoller(_random).Roll(effect.Expression);
        GiveTemporaryHitPoints(target, Math.Max(0, roll.Total));
        return roll;
    }

    /// <summary><paramref name="c"/> receives <paramref name="amount"/> Temporary Hit Points: it keeps the higher (<see cref="TemporaryHitPointsEffect.Keep"/>).</summary>
    internal void GiveTemporaryHitPoints(Combatant c, int amount) => c.TemporaryHitPoints = TemporaryHitPointsEffect.Keep(c.TemporaryHitPoints, amount);
}
