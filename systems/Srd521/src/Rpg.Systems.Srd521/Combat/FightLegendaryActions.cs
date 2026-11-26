using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Legendary Actions (SRD 5.2.1, CR 11 and up): immediately after another creature's turn, a monster with
/// <see cref="Definitions.MonsterDefinition.LegendaryActions"/> may expend a use to take one of its options
/// (<see cref="CombatTactics.BestLegendaryAction"/> picks the most useful); it regains every use at the start of its own
/// turns. The SRD 5.2.1 has no separate lair actions: <see cref="Fight.Lair"/> only raises the uses, Legendary Resistance's
/// uses a day and the victory XP.
/// </summary>
public sealed partial class Fight
{
    private const string LegendaryActionKey = "legendary-action";

    private static string LegendaryOptionKey(LegendaryAction option) => LegendaryActionKey + ":" + option.Id;

    /// <summary>Whether <paramref name="option"/> (<see cref="LegendaryAction.OncePerRound"/>) was already taken this round.</summary>
    internal bool LegendaryOptionSpent(Combatant monster, LegendaryAction option) => monster.SpellsCast.GetValueOrDefault(LegendaryOptionKey(option)) > 0;

    /// <summary>Legendary Action uses left this round (<see cref="Lair"/> raises the total); 0 without the trait.</summary>
    public int LegendaryActionsLeft(Combatant monster)
    {
        if (monster.Monster?.LegendaryActions is not { } legendary)
            return 0;
        int uses = Lair ? legendary.UsesInLair ?? legendary.Uses : legendary.Uses;
        return Math.Max(0, uses - monster.SpellsCast.GetValueOrDefault(LegendaryActionKey));
    }

    private bool CanTakeLegendaryAction(Combatant monster) =>
        monster.Monster?.LegendaryActions is not null && !monster.Dead && !monster.Incapacitated && LegendaryActionsLeft(monster) > 0;

    /// <summary>Start of a monster's turn: every Legendary Action use (and once-per-round option) it expended is regained.</summary>
    private void RegainLegendaryActions(Combatant c)
    {
        if (c.Monster?.LegendaryActions is null)
            return;
        c.SpellsCast = c.SpellsCast.Where(kv => !kv.Key.StartsWith(LegendaryActionKey, StringComparison.Ordinal)).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    /// <summary>
    /// Right after <paramref name="turnEnded"/>'s turn: every other monster with Legendary Actions left may take one
    /// (<see cref="CombatTactics.BestLegendaryAction"/>), in their order of the fight.
    /// </summary>
    private void ResolveLegendaryActions(Combatant turnEnded)
    {
        foreach (var monster in _order.Where(m => m != turnEnded && !m.Dead && m.Monster?.LegendaryActions is not null).ToList())
        {
            if (IsOver)
                return;
            TakeLegendaryAction(monster);
        }
    }

    /// <summary>
    /// <paramref name="monster"/> takes its most useful Legendary Action, if any is worth taking: spends a use, announces it,
    /// then resolves it (an attack, a save action with its own heal, a heal or Temporary Hit Points, or a move and an attack).
    /// </summary>
    internal void TakeLegendaryAction(Combatant monster)
    {
        if (!CanTakeLegendaryAction(monster))
            return;
        if (CombatTactics.BestLegendaryAction(this, monster) is not { } plan)
            return;
        var updated = new Dictionary<string, int>(monster.SpellsCast) { [LegendaryActionKey] = monster.SpellsCast.GetValueOrDefault(LegendaryActionKey) + 1 };
        if (plan.Option.OncePerRound)
            updated[LegendaryOptionKey(plan.Option)] = 1;
        monster.SpellsCast = updated;
        int left = LegendaryActionsLeft(monster);
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} — action Légendaire : {plan.Option.Name[l]} ({left} restante(s)).",
            $"{monster.Name[l]} — Legendary Action: {plan.Option.Name[l]} ({left} left).")));
        switch (plan.Option)
        {
            case AttackLegendaryAction attack:
                ExecuteLegendaryAttack(monster, attack, plan.Target);
                break;
            case SaveAttackLegendaryAction save:
                ExecuteLegendarySaveAttack(monster, save, plan.Target);
                break;
            case HealLegendaryAction heal:
                ExecuteLegendaryHeal(heal, plan.Target);
                break;
            case MoveLegendaryAction move:
                ExecuteLegendaryMove(monster, move, plan.Target);
                break;
        }
        CheckOutcome();
    }

    /// <summary>Lash (the aboleth): one attack of the stat block, spent as part of the Legendary Action rather than the turn's action.</summary>
    private void ExecuteLegendaryAttack(Combatant monster, AttackLegendaryAction attack, Combatant target)
    {
        var option = AttacksOf(monster).First(o => o.Id == attack.AttackId);
        ResolveAttack(monster, option, target, AttackKind.Legendary);
    }

    /// <summary>Psychic Drain (the aboleth): a save action of the stat block, then a heal regardless of its outcome.</summary>
    private void ExecuteLegendarySaveAttack(Combatant monster, SaveAttackLegendaryAction save, Combatant target)
    {
        var action = monster.Monster!.SaveAttacks.First(a => a.Id == save.SaveAttackId);
        MonsterSaveAttack(monster, action, target, partOfAttack: true);
        if (save.Heal is not { } dice || monster.Dead || IsOver)
            return;
        var (value, text) = RollDamage(DiceExpression.Parse(dice), critical: false, greatWeapon: false);
        int before = monster.HitPoints;
        int healed = Heal(monster, value);
        Say(LocalizedText.Create(l => l.Pick($"  {monster.Name[l]} récupère {healed} point(s) de vie ({text}) : {before} → {monster.HitPoints} PV.",
            $"  {monster.Name[l]} regains {healed} Hit Point(s) ({text}): {before} → {monster.HitPoints} HP.")));
    }

    /// <summary>Shimmering Shield (the unicorn): healing and/or Temporary Hit Points on <paramref name="target"/> (itself, or an ally for a future monster), no attack roll or save.</summary>
    private void ExecuteLegendaryHeal(HealLegendaryAction heal, Combatant target)
    {
        if (heal.Heal is { } healDice)
        {
            var (value, text) = RollDamage(DiceExpression.Parse(healDice), critical: false, greatWeapon: false);
            int before = target.HitPoints;
            int healed = Heal(target, value);
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} récupère {healed} point(s) de vie ({text}) : {before} → {target.HitPoints} PV.",
                $"  {target.Name[l]} regains {healed} Hit Point(s) ({text}): {before} → {target.HitPoints} HP.")));
        }
        if (heal.TemporaryHitPoints is { } tempDice)
        {
            var (value, text) = RollDamage(DiceExpression.Parse(tempDice), critical: false, greatWeapon: false);
            GiveTemporaryHitPoints(target, value);
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} gagne {target.TemporaryHitPoints} point(s) de vie temporaires ({text}).",
                $"  {target.Name[l]} gains {target.TemporaryHitPoints} Temporary Hit Point(s) ({text}).")));
        }
    }

    /// <summary>Charging Horn (the unicorn): moves toward the target without provoking Opportunity Attacks, then one attack.</summary>
    private void ExecuteLegendaryMove(Combatant monster, MoveLegendaryAction move, Combatant target)
    {
        var option = AttacksOf(monster).First(o => o.Id == move.AttackId);
        int feet = move.Feet ?? Speed(monster) / 2;
        int savedMovement = monster.MovementLeft;
        bool wasDisengaged = monster.Disengaged;
        monster.MovementLeft = feet;
        monster.Disengaged = true;
        while (!IsOver && !monster.IsDown && !target.Dead && !option.CanReach(RangeBetween(monster, target))
            && monster.MovementLeft >= StepCostFor(monster, RangeBetween(monster, target), RangeBetween(monster, target) - 1))
            Step(monster, target);
        monster.MovementLeft = savedMovement;
        monster.Disengaged = wasDisengaged;
        if (!IsOver && !monster.IsDown && !target.Dead && option.CanReach(RangeBetween(monster, target)))
            ResolveAttack(monster, option, target, AttackKind.Legendary);
    }
}
