using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Monsters that cast spells (<see cref="MonsterDefinition.Spells"/>), with the stat block's DC and attack bonus and a daily
/// limit counted on the combatant (per spell, or per pool: Divine Aid): a spell attack, a saving throw (damage and/or a
/// condition, on one creature or an area — played as a monster action, <see cref="MonsterSaveAttackDefinition"/>), Magic
/// Missile's darts, Command; as a Bonus Action, healing on a Bloodied ally (Divine Aid's Healing Word, Unicorn’s Blessing) or
/// Spiritual Weapon, which strikes again as a Bonus Action on later turns. A monster keeps one Concentration spell
/// (<see cref="Combatant.Concentration"/>): the conditions it inflicted end when the monster is out of the fight, fails a
/// Constitution save after taking damage, or casts another Concentration spell. A party character who has Counterspell
/// prepared, a spell slot of level 3 or more, their Reaction and the caster in sight answers it automatically (SRD
/// "Counterspell": the caster's Constitution save, a failure wastes the spell without using its daily cast).
/// </summary>
public sealed partial class Fight
{
    private const string CounterspellId = "counterspell";

    /// <summary>The key of a spell's daily casts in <see cref="Combatant.SpellsCast"/>: its pool, or the spell itself.</summary>
    private static string CastKey(MonsterSpellDefinition spell) => spell.Pool is { } pool ? "pool:" + pool : spell.Spell;

    /// <summary>The casts of <paramref name="spell"/> left today for <paramref name="monster"/>; null: at will.</summary>
    private static int? CastsLeft(Combatant monster, MonsterSpellDefinition spell) =>
        spell.PerDay is { } perDay ? perDay - monster.SpellsCast.GetValueOrDefault(CastKey(spell)) : null;

    /// <summary>The modifier of the monster's spellcasting ability.</summary>
    private static int SpellcastingModifier(Combatant monster, MonsterSpellDefinition spell) => monster.Monster!.Abilities.Modifier(spell.Ability);

    /// <summary>
    /// The spell the monster casts now with its action, if any: a limited spell that hinders one creature (a condition,
    /// Command) at the preferred standing party character not yet hindered, on its first chance; else the spell whose
    /// expected damage beats <paramref name="planScore"/> (its best attack). A Concentration spell waits while the monster
    /// keeps one up.
    /// </summary>
    public (MonsterSpellDefinition Spell, Combatant Target)? BestMonsterSpell(Combatant monster, IReadOnlyList<Combatant> standing, Combatant preferred, double planScore)
    {
        if (monster.Monster is not { Spells.Count: > 0 } stats || monster.Incapacitated)
            return null;
        (MonsterSpellDefinition, Combatant, double)? best = null;
        void Consider(MonsterSpellDefinition spell, Combatant target, double score)
        {
            if (score > planScore && (best is null || score > best.Value.Item3))
                best = (spell, target, score);
        }
        foreach (var spell in stats.Spells.Where(s => !s.BonusAction && CastsLeft(monster, s) is not 0))
        {
            var definition = _catalog.Spells[spell.Spell];
            if (definition.Concentration && monster.Concentration is not null)
                continue;
            var targets = SpellTargets(monster, definition, standing);
            if (targets.Count == 0)
                continue;
            switch (definition.Effect)
            {
                case SpellSaveEffect { Condition: { } condition, Damage: null, Area: SpellArea.Single } when spell.PerDay is not null:
                    if ((targets.Contains(preferred) ? preferred : targets.FirstOrDefault(t => !t.Conditions.Has(condition))) is { } held && !held.Conditions.Has(condition))
                        return (spell, held);
                    break;
                case SpellSpecialEffect { Id: "command" } when spell.PerDay is not null:
                    if ((targets.Contains(preferred) ? preferred : targets[0]) is { SkipTurn: false } commanded)
                        return (spell, commanded);
                    break;
                case SpellSaveEffect:
                {
                    var action = SaveActionOf(spell, definition);
                    foreach (var target in SaveAttackTargets(monster, action).Where(standing.Contains))
                        Consider(spell, target, ExpectedSaveAttack(monster, action, target));
                    break;
                }
                case SpellMissilesEffect missiles:
                    foreach (var target in targets)
                        Consider(spell, target, MissileCount(spell, definition, missiles) * AttackOption.Average(DiceExpression.Parse(missiles.Damage)) * DefenseFactor(target, missiles.DamageType));
                    break;
                case SpellAttackEffect { Rider: not "spiritualWeapon" }:
                    foreach (var target in targets)
                        Consider(spell, target, ExpectedDamage(monster, SpellAttackOf(monster, spell, definition), target, RangeBetween(monster, target)));
                    break;
            }
        }
        return best is { } chosen ? (chosen.Item1, chosen.Item2) : null;
    }

    /// <summary>The creatures among <paramref name="candidates"/> within the spell's range that the monster can see.</summary>
    private List<Combatant> SpellTargets(Combatant monster, SpellDefinition definition, IEnumerable<Combatant> candidates)
    {
        int range = Math.Max(definition.RangeFeet ?? 5, 5);
        return [.. candidates.Where(t => !t.Dead && RangeBetween(monster, t).Feet() <= range && CanSee(monster, t))];
    }

    /// <summary>Magic Missile's darts at the level it is cast at.</summary>
    private static int MissileCount(MonsterSpellDefinition spell, SpellDefinition definition, SpellMissilesEffect missiles) =>
        missiles.Count + (definition.Upcast?.Count ?? 0) * (spell.Level - definition.Level);

    /// <summary>
    /// A spell with a saving throw as a monster's action: its area seen from the monster (a Cube or Cone from it → those in
    /// melee, a Sphere on a point → those at one distance), its damage at the level it is cast at, a magical effect.
    /// </summary>
    private static MonsterSaveAttackDefinition SaveActionOf(MonsterSpellDefinition spell, SpellDefinition definition)
    {
        var save = (SpellSaveEffect)definition.Effect!;
        return new MonsterSaveAttackDefinition
        {
            Id = "spell:" + spell.Spell,
            Name = definition.Name,
            Ability = save.Ability,
            Dc = spell.Dc,
            Damage = save.Damage is { } damage ? SpellUpcast.AddDice(damage, definition.Upcast?.Dice, spell.Level - definition.Level) : null,
            DamageType = save.DamageType,
            HalfOnSuccess = save.HalfOnSuccess,
            Condition = save.Condition,
            RepeatSave = save.RepeatSave,
            Area = save.Area switch
            {
                SpellArea.Melee => MonsterArea.Melee,
                SpellArea.Group => MonsterArea.Group,
                SpellArea.Near => MonsterArea.Near,
                _ => MonsterArea.Single,
            },
            RangeFeet = Math.Max(definition.RangeFeet ?? 5, 5),
            Magical = true,
        };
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
                var setup = new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, spell.Ability)).AddModifier(AttackOptions.AttackBonus, spell.AttackBonus);
                ConditionRules.ApplyToOwnTest(setup, monster.Conditions);
                return setup;
            },
            DamageDice = DiceExpression.Parse(dice),
            DamageBonus = attack.AddModifier ? SpellcastingModifier(monster, spell) : 0,
            DamageType = attack.DamageType,
        };
    }

    /// <summary>The monster casts <paramref name="spell"/> at <paramref name="target"/> (its action or Bonus Action), unless a party character counters it.</summary>
    public void MonsterCastSpell(Combatant monster, MonsterSpellDefinition spell, Combatant target)
    {
        var definition = _catalog.Spells[spell.Spell];
        if (spell.BonusAction)
        {
            monster.BonusActionUsed = true;
        }
        else
        {
            monster.ActionUsed = true;
            monster.AttacksLeft = 0;
        }
        EndHiding(monster, new("sort", "spell"));
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} lance {definition.Name[l]} sur {target.Name[l]}", $"{monster.Name[l]} casts {definition.Name[l]} at {target.Name[l]}")
            + (spell.BonusAction ? l.Pick(" (action Bonus).", " (Bonus Action).") : ".")));
        if (Counterspell(monster, definition))
            return;
        if (spell.PerDay is not null)
            monster.SpellsCast = new Dictionary<string, int>(monster.SpellsCast) { [CastKey(spell)] = monster.SpellsCast.GetValueOrDefault(CastKey(spell)) + 1 };
        if (definition.Concentration)
            EndMonsterConcentration(monster, LocalizedText.Create(l => l.Pick($"nouveau sort : {definition.Name[l]}", $"new spell: {definition.Name[l]}")));
        switch (definition.Effect)
        {
            case SpellAttackEffect attack:
                ResolveAttack(monster, SpellAttackOf(monster, spell, definition), target, AttackKind.Normal);
                if (attack.Rider == "spiritualWeapon" && !monster.Dead)
                {
                    monster.Concentration = spell.Spell;
                    Say(LocalizedText.Create(l => l.Pick($"  {definition.Name[l]} : par une action Bonus aux tours suivants, l’arme attaque de nouveau (Concentration).",
                        $"  {definition.Name[l]}: as a Bonus Action on later turns, the weapon attacks again (Concentration).")));
                }
                break;
            case SpellSaveEffect:
                ResolveSaveAction(monster, SaveActionOf(spell, definition), target, definition.Concentration ? spell.Spell : null);
                if (definition.Concentration && Party.Any(p => p.ConcentrationBy == monster.Id))
                    monster.Concentration = spell.Spell;
                break;
            case SpellMissilesEffect missiles:
            {
                var dice = DiceExpression.Parse(missiles.Damage);
                var rolls = Enumerable.Range(0, MissileCount(spell, definition, missiles)).Select(_ => new DiceRoller(_random).Roll(dice)).ToList();
                var detail = LocalizedText.Invariant(string.Join(" + ", rolls.Select(r => $"{dice}[{string.Join(", ", r.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}]")));
                Damage(monster, MonsterActionSource("spell:" + spell.Spell, definition.Name, missiles.DamageType, null), target, rolls.Sum(r => r.Total), missiles.DamageType, critical: false, detail);
                break;
            }
            case SpellHealEffect heal:
            {
                var dice = DiceExpression.Parse(SpellUpcast.AddDice(heal.Dice, definition.Upcast?.Dice, spell.Level - definition.Level));
                var roll = new DiceRoller(_random).Roll(dice);
                int modifier = heal.AddModifier ? SpellcastingModifier(monster, spell) : 0;
                int healed = Heal(target, Math.Max(0, roll.Total + modifier));
                string rolled = $"{dice}[{string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}]" + (modifier != 0 ? $" {modifier:+0;-0}" : "");
                Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} récupère {healed} PV ({rolled}) : {target.HitPoints}/{target.MaxHitPoints}.",
                    $"  {target.Name[l]} regains {healed} HP ({rolled}): {target.HitPoints}/{target.MaxHitPoints}.")));
                break;
            }
            case SpellSpecialEffect { Id: "command" }:
            {
                var result = RollSave(target, Ability.Wisdom, spell.Dc, null, magical: true);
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
    /// The monster's Bonus Action spell, if it has one to use now: its Spiritual Weapon strikes again (the best target within
    /// the spell's range); a healing spell on the Bloodied ally (or itself) missing the most Hit Points; Spiritual Weapon cast
    /// when it keeps no other Concentration spell. Whether it used its Bonus Action.
    /// </summary>
    internal bool MonsterBonusSpell(Combatant monster, IReadOnlyList<Combatant> standing)
    {
        if (IsOver || monster.IsDown || monster.Incapacitated || monster.BonusActionUsed || monster.Monster is not { Spells.Count: > 0 } stats)
            return false;
        if (monster.Concentration is { } kept && stats.Spells.FirstOrDefault(s => s.Spell == kept) is { } weapon
            && _catalog.Spells[kept] is { Effect: SpellAttackEffect { Rider: "spiritualWeapon" } } weaponSpell
            && BestWeaponTarget(monster, weapon, weaponSpell, standing) is { } struck)
        {
            monster.BonusActionUsed = true;
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} : {weaponSpell.Name[l]} attaque de nouveau (action Bonus).", $"{monster.Name[l]}: {weaponSpell.Name[l]} attacks again (Bonus Action).")));
            ResolveAttack(monster, SpellAttackOf(monster, weapon, weaponSpell), struck, AttackKind.Normal);
            CheckOutcome();
            return true;
        }
        foreach (var spell in stats.Spells.Where(s => s.BonusAction && CastsLeft(monster, s) is not 0))
        {
            var definition = _catalog.Spells[spell.Spell];
            switch (definition.Effect)
            {
                case SpellHealEffect:
                    var wounded = SpellTargets(monster, definition, Enemies.Where(e => e.Bloodied && e.HitPoints > 0 && (!spell.OthersOnly || e != monster)))
                        .OrderByDescending(e => e.MaxHitPoints - e.HitPoints).FirstOrDefault();
                    if (wounded is null)
                        continue;
                    MonsterCastSpell(monster, spell, wounded);
                    return true;
                case SpellAttackEffect { Rider: "spiritualWeapon" } when monster.Concentration is null:
                    if (BestWeaponTarget(monster, spell, definition, standing) is not { } target)
                        continue;
                    MonsterCastSpell(monster, spell, target);
                    return true;
            }
        }
        return false;
    }

    /// <summary>The standing party character within the spell's range the Spiritual Weapon does the most damage to (it appears next to its target).</summary>
    private Combatant? BestWeaponTarget(Combatant monster, MonsterSpellDefinition spell, SpellDefinition definition, IReadOnlyList<Combatant> standing)
    {
        var option = SpellAttackOf(monster, spell, definition);
        return SpellTargets(monster, definition, standing).OrderByDescending(t => ExpectedDamage(monster, option, t, CombatRange.Melee)).FirstOrDefault();
    }

    /// <summary>
    /// A monster's Concentration spell ends (<paramref name="why"/>): the conditions it inflicted on party characters end
    /// with it, Spiritual Weapon vanishes.
    /// </summary>
    private void EndMonsterConcentration(Combatant monster, LocalizedText why)
    {
        if (monster.Concentration is not { } spellId)
            return;
        monster.Concentration = null;
        foreach (var held in Party.Where(p => p.ConcentrationBy == monster.Id))
        {
            foreach (var condition in held.SpellConditions)
                held.Conditions = held.Conditions.Without(Enum.Parse<Condition>(condition));
            held.SpellConditions = [];
            held.ConcentrationBy = null;
            held.HoldDc = 0;
            held.HoldCondition = null;
            held.HoldAbility = null;
            held.HoldWorsens = null;
        }
        var name = _catalog.Spells.GetValueOrDefault(spellId)?.Name ?? LocalizedText.Invariant(spellId);
        Say(LocalizedText.Create(l => l.Pick($"  {monster.Name[l]} perd sa concentration ({why[l]}) : {name[l]} prend fin.",
            $"  {monster.Name[l]} loses concentration ({why[l]}): {name[l]} ends.")));
    }

    /// <summary>A monster keeping a Concentration spell takes damage: a Constitution save (DC 10 or half the damage, up to 30) or the spell ends.</summary>
    private void MonsterConcentrationCheck(Combatant monster, int damage)
    {
        if (damage <= 0 || monster.Concentration is null)
            return;
        if (monster.Dead)
        {
            EndMonsterConcentration(monster, new("hors de combat", "out of the fight"));
            return;
        }
        int dc = Math.Min(30, Math.Max(10, damage / 2));
        var save = RollSave(monster, Ability.Constitution, dc, null);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(monster, Ability.Constitution))[l] + " (Concentration)"));
        if (save.Success != true)
            EndMonsterConcentration(monster, new("dégâts", "damage"));
    }

    /// <summary>Monsters out of the fight lose their Concentration spells.</summary>
    private void CheckMonsterConcentration()
    {
        foreach (var monster in _order.Where(c => c.Dead && c.Concentration is not null).ToList())
            EndMonsterConcentration(monster, new("hors de combat", "out of the fight"));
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
