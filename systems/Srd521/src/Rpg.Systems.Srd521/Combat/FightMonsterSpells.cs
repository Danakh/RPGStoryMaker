using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Monsters that cast spells (<see cref="MonsterDefinition.Spells"/>): a spell attack, a saving throw that inflicts a condition
/// (Hold Person: repeated at the end of the target's turns) or Command, with the stat block's DC and attack bonus, a daily
/// limit counted on the combatant. A party character who has Counterspell prepared, a spell slot of level 3 or more, their
/// Reaction and the caster in sight answers it automatically (SRD "Counterspell": the caster's Constitution save, a failure
/// wastes the spell without using its daily cast).
/// </summary>
public sealed partial class Fight
{
    private const string CounterspellId = "counterspell";

    /// <summary>The casts of <paramref name="spell"/> left today for <paramref name="monster"/>; null: at will.</summary>
    private static int? CastsLeft(Combatant monster, MonsterSpellDefinition spell) =>
        spell.PerDay is { } perDay ? perDay - monster.SpellsCast.GetValueOrDefault(spell.Spell) : null;

    /// <summary>
    /// The spell the monster casts now, if any: a limited spell that hinders (a condition, Command) at the preferred standing
    /// party character not yet hindered, on its first chance; else an attack spell whose expected damage beats
    /// <paramref name="planScore"/> (its best attack).
    /// </summary>
    public (MonsterSpellDefinition Spell, Combatant Target)? BestMonsterSpell(Combatant monster, IReadOnlyList<Combatant> standing, Combatant preferred, double planScore)
    {
        if (monster.Monster is not { Spells.Count: > 0 } stats || monster.Incapacitated)
            return null;
        (MonsterSpellDefinition, Combatant, double)? best = null;
        foreach (var spell in stats.Spells.Where(s => CastsLeft(monster, s) is not 0))
        {
            var definition = _catalog.Spells[spell.Spell];
            int range = Math.Max(definition.RangeFeet ?? 5, 5);
            var targets = standing.Where(t => RangeBetween(monster, t).Feet() <= range && CanSee(monster, t)).ToList();
            if (targets.Count == 0)
                continue;
            switch (definition.Effect)
            {
                case SpellSaveEffect { Condition: { } condition } when spell.PerDay is not null:
                    if ((targets.Contains(preferred) ? preferred : targets.FirstOrDefault(t => !t.Conditions.Has(condition))) is { } held && !held.Conditions.Has(condition))
                        return (spell, held);
                    break;
                case SpellSpecialEffect { Id: "command" } when spell.PerDay is not null:
                    if ((targets.Contains(preferred) ? preferred : targets[0]) is { SkipTurn: false } commanded)
                        return (spell, commanded);
                    break;
                case SpellAttackEffect:
                    foreach (var target in targets)
                    {
                        var option = SpellAttackOf(monster, spell, definition);
                        double score = ExpectedDamage(monster, option, target, RangeBetween(monster, target));
                        if (score > planScore && (best is null || score > best.Value.Item3))
                            best = (spell, target, score);
                    }
                    break;
            }
        }
        return best is { } chosen ? (chosen.Item1, chosen.Item2) : null;
    }

    /// <summary>A monster's attack spell as an attack option (its bonus, the damage of the level it is cast at).</summary>
    private AttackOption SpellAttackOf(Combatant monster, MonsterSpellDefinition spell, SpellDefinition definition)
    {
        var attack = (SpellAttackEffect)definition.Effect!;
        var dice = SpellUpcast.AddDice(attack.Damage, definition.Upcast?.Dice, spell.Level - definition.Level);
        return new AttackOption
        {
            Id = "spell:" + spell.Spell,
            Name = definition.Name,
            Melee = attack.Melee,
            RangeNormal = attack.Melee ? null : definition.RangeFeet,
            BuildTest = () =>
            {
                var setup = new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Wisdom)).AddModifier(AttackOptions.AttackBonus, spell.AttackBonus);
                ConditionRules.ApplyToOwnTest(setup, monster.Conditions);
                return setup;
            },
            DamageDice = DiceExpression.Parse(dice),
            DamageBonus = 0,
            DamageType = attack.DamageType,
        };
    }

    /// <summary>The monster casts <paramref name="spell"/> at <paramref name="target"/> (its action), unless a party character counters it.</summary>
    public void MonsterCastSpell(Combatant monster, MonsterSpellDefinition spell, Combatant target)
    {
        var definition = _catalog.Spells[spell.Spell];
        monster.ActionUsed = true;
        monster.AttacksLeft = 0;
        EndHiding(monster, new("sort", "spell"));
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} lance {definition.Name[l]} sur {target.Name[l]}.", $"{monster.Name[l]} casts {definition.Name[l]} at {target.Name[l]}.")));
        if (Counterspell(monster, definition))
            return;
        if (spell.PerDay is not null)
            monster.SpellsCast = new Dictionary<string, int>(monster.SpellsCast) { [spell.Spell] = monster.SpellsCast.GetValueOrDefault(spell.Spell) + 1 };
        switch (definition.Effect)
        {
            case SpellAttackEffect:
                ResolveAttack(monster, SpellAttackOf(monster, spell, definition), target, AttackKind.Normal);
                break;
            case SpellSaveEffect { Condition: { } condition } save:
            {
                var result = RollSave(target, save.Ability, spell.Dc, condition);
                Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, save.Ability))[l]));
                if (result.Success != true)
                {
                    Inflict(target, condition, definition.Name);
                    // Repeated at the end of each of the target's turns (Hold Person).
                    if (save.RepeatSave)
                        Hold(target, spell.Dc, condition, save.Ability);
                }
                break;
            }
            case SpellSpecialEffect { Id: "command" }:
            {
                var result = RollSave(target, Ability.Wisdom, spell.Dc, null);
                Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(target, Ability.Wisdom))[l]));
                if (result.Success != true)
                {
                    target.SkipTurn = true;
                    Say(LocalizedText.Create(l => l.Pick($"  « Halte ! » : {target.Name[l]} ne fera rien à son prochain tour.", $"  \"Halt!\": {target.Name[l]} will do nothing on its next turn.")));
                }
                break;
            }
        }
        CheckOutcome();
        if (!IsOver)
            TriggerReadied(monster);
    }

    /// <summary>
    /// The first party character able to Counterspell <paramref name="spell"/> does (their Reaction and a spell slot of level 3
    /// or more): the caster's Constitution save against their spell save DC; whether the spell is countered.
    /// </summary>
    private bool Counterspell(Combatant caster, SpellDefinition spell)
    {
        if (spell.IsCantrip)
            return false;
        foreach (var member in Party.Where(p => !p.IsDown && !p.Incapacitated && !p.ReactionUsed && CanSee(p, caster)))
        {
            var stats = StatsOf(member);
            if (stats.Spells.FirstOrDefault(s => s.Spell.Id == CounterspellId) is not { } known)
                continue;
            CastPlan plan;
            try
            {
                plan = Spellcasting.Plan(stats, known.Spell, ritual: false);
            }
            catch (LocalizedException)
            {
                continue;
            }
            member.ReactionUsed = true;
            As(member, () => ActorSheet = Spellcasting.Cast(ActorSheet, plan));
            int dc = stats.SpellSaveDc(known.Ability);
            Say(LocalizedText.Create(l => l.Pick($"  {member.Name[l]} lance {known.Spell.Name[l]} (Réaction, {plan.CostText[l]}).",
                $"  {member.Name[l]} casts {known.Spell.Name[l]} (Reaction, {plan.CostText[l]}).")));
            var save = RollSave(caster, Ability.Constitution, dc, null);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(caster, Ability.Constitution))[l]));
            if (save.Success == true)
                return false;
            Say(LocalizedText.Create(l => l.Pick($"  {spell.Name[l]} se dissipe sans effet.", $"  {spell.Name[l]} dissipates with no effect.")));
            return true;
        }
        return false;
    }
}
