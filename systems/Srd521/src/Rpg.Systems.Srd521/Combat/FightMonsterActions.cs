using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Monster actions besides attack rolls: actions forcing a saving throw (the constrictor snake's Constrict) and Swallow
/// (giant frog, giant toad). A swallowed party character is Blinded and Restrained, has Total Cover against everything
/// outside (monsters leave them, they can only strike their swallower) and keeps the party from moving away.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Save attacks ─────────────

    /// <summary>The key of a monster's limited action in <see cref="Combatant.SpellsCast"/> (uses, or 1 while waiting for its recharge).</summary>
    private static string ActionKey(MonsterSaveAttackDefinition action) => "action:" + action.Id;

    /// <summary>Whether a monster's action is available now: not spent waiting for its recharge, uses left for a day.</summary>
    internal static bool ActionAvailable(Combatant monster, MonsterSaveAttackDefinition action)
    {
        int used = monster.SpellsCast.GetValueOrDefault(ActionKey(action));
        return action.PerDay is { } perDay ? used < perDay : action.Recharge is null || used == 0;
    }

    /// <summary>At the start of a monster's turn, each action waiting for its recharge rolls a d6 ("Recharge 5–6").</summary>
    internal void RechargeActions(Combatant monster)
    {
        foreach (var action in monster.Monster?.SaveAttacks ?? [])
        {
            if (action.Recharge is not { } recharge || action.PerDay is not null || monster.SpellsCast.GetValueOrDefault(ActionKey(action)) == 0)
                continue;
            int d6 = _random.NextInt(1, 6);
            if (d6 < recharge)
                continue;
            monster.SpellsCast = new Dictionary<string, int>(monster.SpellsCast) { [ActionKey(action)] = 0 };
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} : {action.Name[l]} se recharge (1d6 [{d6}]).", $"{monster.Name[l]}: {action.Name[l]} recharges (1d6 [{d6}]).")));
        }
    }

    /// <summary>
    /// The party characters a monster's save attack can be aimed at now (available, seen, small enough): within its range
    /// for one creature or a group, in melee for a short Cone, within 30 feet for a longer one.
    /// </summary>
    internal IReadOnlyList<Combatant> SaveAttackTargets(Combatant monster, MonsterSaveAttackDefinition action)
    {
        if (!ActionAvailable(monster, action))
            return [];
        return Party.Where(p => !p.IsDown && !Hidden(p) && p.SwallowedBy is null && !Holds(monster, action, p) && CanSee(monster, p) && Size(p) <= action.MaxSize && Reaches(monster, action, p)
            && (action.TargetCondition is not { } needed || p.Conditions.Has(needed)) && !Immune(monster, action, p) && !Hindered(action, p)).ToList();
    }

    /// <summary>A creature that succeeded on its save against an action of this monster that grants immunity (Dreadful Glare).</summary>
    private static bool Immune(Combatant monster, MonsterSaveAttackDefinition action, Combatant p) =>
        action.ImmuneOnSuccess && ImmuneTo(p, monster, action.Id);

    /// <summary>A creature already under the hindrance of the action (Weakening Breath: "each creature that isn't currently affected").</summary>
    private static bool Hindered(MonsterSaveAttackDefinition action, Combatant p) => action.Hindrance is { } kind && p.Has(kind);

    private bool Reaches(Combatant monster, MonsterSaveAttackDefinition action, Combatant p) => action.Area switch
    {
        MonsterArea.Melee => RangeBetween(monster, p) == CombatRange.Melee,
        MonsterArea.Near => RangeBetween(monster, p) != CombatRange.Far,
        MonsterArea.Far => RangeBetween(monster, p).Feet() <= 60,
        _ when action.RangeFeet <= 5 => RangeBetween(monster, p) == CombatRange.Melee,
        _ => RangeBetween(monster, p).Feet() <= action.RangeFeet,
    };

    /// <summary>Every party character the action reaches when aimed at <paramref name="target"/>.</summary>
    private List<Combatant> SaveAttackArea(Combatant monster, MonsterSaveAttackDefinition action, Combatant target) => action.Area switch
    {
        MonsterArea.Single => [target],
        MonsterArea.Group => [.. Party.Where(p => !p.Dead && p.SwallowedBy is null && !Holds(monster, action, p) && RangeBetween(monster, p) == RangeBetween(monster, target) && Size(p) <= action.MaxSize && !Immune(monster, action, p) && !Hindered(action, p))],
        _ => [.. Party.Where(p => !p.Dead && p.SwallowedBy is null && !Holds(monster, action, p) && Size(p) <= action.MaxSize && Reaches(monster, action, p) && !Immune(monster, action, p) && !Hindered(action, p))],
    };

    /// <summary>A creature the monster already holds is not caught again by its grappling action (an engulfed creature).</summary>
    private static bool Holds(Combatant monster, MonsterSaveAttackDefinition action, Combatant p) => action.Grapple is not null && p.GrappledBy == monster.Id;

    /// <summary>
    /// Chance × average damage of a monster's save attack aimed at <paramref name="target"/>, over every character it reaches
    /// (half the damage on a success when the action says so; a grapple counts a quarter more; a condition the target lacks
    /// counts as 5 damage).
    /// </summary>
    internal double ExpectedSaveAttack(Combatant monster, MonsterSaveAttackDefinition action, Combatant target)
    {
        double total = 0;
        foreach (var p in SaveAttackArea(monster, action, target))
        {
            int bonus = StatsOf(p).SavingThrowModifier(action.Ability);
            double fails = Math.Clamp((action.Dc - 1 - bonus) / 20.0, 0.05, 0.95);
            double damage = action.Damage is { } dice && action.DamageType is { } type ? AttackOption.Average(DiceExpression.Parse(dice)) * DefenseFactor(p, type) : 0;
            // Death Glare: a target with few Hit Points drops to 0; Life Drain also lowers the maximum.
            if (action.DropsToZeroAt is { } threshold && p.HitPoints <= threshold)
                damage = p.HitPoints + 5;
            if (action.DrainsMaximum)
                damage *= 1.25;
            double expected = fails * damage + (action.HalfOnSuccess ? (1 - fails) * damage / 2 : 0);
            if (action.Condition is { } condition && !p.Conditions.Has(condition))
                expected += fails * 5;
            if (action.Hindrance is not null && !p.IsDown)
                expected += fails * 5;
            if (action.CorrodesMetal && MetalTarget(p) is not null)
                expected += fails * 4;
            bool grapples = action.Grapple is { } held && p.GrappledBy is null && Party.Count(x => x.GrappledBy == monster.Id) < held.Limit;
            // A grapple that blinds, restrains or burns (Engulf): its conditions and one turn of its damage.
            if (grapples && action.Grapple is { } hold && Size(p) <= hold.MaxSize)
                expected += fails * (5 * hold.While.Count(c => !p.Conditions.Has(c))
                    + (hold.TurnDamage is { } turn && hold.TurnDamageType is { } turnType ? AttackOption.Average(DiceExpression.Parse(turn)) * DefenseFactor(p, turnType) : 0));
            total += expected * (grapples ? 1.25 : 1);
        }
        return total;
    }

    /// <summary>
    /// A monster's action forcing a saving throw (its action) on the party characters it reaches: damage rolled once, on a
    /// failure (half on a success when the action says so), its condition, and the Grappled condition when the action
    /// grapples (one creature per monster). A limited action is spent (recharge, uses per day).
    /// </summary>
    /// <param name="partOfAttack">Used as part of the Multiattack (it costs nothing more).</param>
    internal void MonsterSaveAttack(Combatant monster, MonsterSaveAttackDefinition action, Combatant target, bool partOfAttack = false)
    {
        if (action.BonusAction)
        {
            monster.BonusActionUsed = true;
        }
        else if (!partOfAttack)
        {
            monster.ActionUsed = true;
            monster.AttacksLeft = 0;
        }
        EndHiding(monster, new("attaque", "attacks"));
        if (action.Recharge is not null || action.PerDay is not null)
            monster.SpellsCast = new Dictionary<string, int>(monster.SpellsCast) { [ActionKey(action)] = monster.SpellsCast.GetValueOrDefault(ActionKey(action)) + 1 };
        ResolveSaveAction(monster, action, target);
        CheckOutcome();
        if (!IsOver)
            TriggerReadied(monster);
    }

    /// <summary>
    /// What a monster's action forcing a save does to everyone it reaches when aimed at <paramref name="target"/> (its cost
    /// already paid). <paramref name="concentration"/>: the Concentration spell it comes from — the conditions it inflicts
    /// end with the monster's Concentration.
    /// </summary>
    private void ResolveSaveAction(Combatant monster, MonsterSaveAttackDefinition action, Combatant target, string? concentration = null)
    {
        var targets = SaveAttackArea(monster, action, target);
        if (action.Area != MonsterArea.Single)
            Say(LocalizedText.Create(l => $"{monster.Name[l]} — {action.Name[l]}" + l.Pick(" : ", ": ") + string.Join(", ", targets.Select(t => t.Name[l])) + "."));
        // The damage is rolled once, when first needed (after the first save: one target's save comes before its damage).
        (int Value, string Text)? damage = null;
        var source = MonsterActionSource(action.Id, action.Name, action.DamageType ?? DamageType.Bludgeoning, action.Grapple);
        foreach (var t in targets)
        {
            if (t.Dead || IsOver)
                continue;
            var save = RollSave(t, action.Ability, action.Dc, action.Condition ?? (action.Grapple is null ? null : Condition.Grappled), magical: action.Magical);
            var described = D20TestText.Describe(save, SaveLabel(t, action.Ability));
            Say(action.Area == MonsterArea.Single
                ? LocalizedText.Create(l => $"{monster.Name[l]} → {t.Name[l]}, {action.Name[l]}{l.Pick(" : ", ": ")}{described[l]}")
                : LocalizedText.Create(l => "  " + described[l]));
            bool failed = save.Success != true;
            if (!failed && action.ImmuneOnSuccess)
            {
                MakeImmune(t, monster, action.Id);
                Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} est immunisé contre {action.Name[l]} de {monster.Name[l]} pour 24 heures.",
                    $"  {t.Name[l]} is immune to {monster.Name[l]}’s {action.Name[l]} for 24 hours.")));
            }
            if (failed && action.DropsToZeroAt is { } threshold && t.HitPoints <= threshold && !t.IsDown)
            {
                DropToZero(monster, t, action.Name);
                continue;
            }
            if (action.Damage is { } dice && action.DamageType is { } type && (failed || action.HalfOnSuccess))
            {
                var rolled = damage ??= RollDamage(DiceExpression.Parse(dice), critical: false, greatWeapon: false);
                int amount = failed ? rolled.Value : rolled.Value / 2;
                if (amount > 0)
                {
                    int dealt = Damage(monster, source, t, amount, type, critical: false, LocalizedText.Invariant(rolled.Text + (failed ? "" : " / 2")));
                    if (action.DrainsMaximum && t.IsPlayer)
                        DrainMaximum(t, dealt, action.Name);
                }
            }
            if (!failed || IsOver || t.Dead)
                continue;
            if (action.CorrodesMetal)
                CorrodeMetal(t, action);
            if (action.Condition is { } condition && !t.IsDown && !t.Conditions.Has(condition))
            {
                InflictUntil(t, condition, action.Name, action.Until, monster);
                if (action.RepeatSave && t.Conditions.Has(condition))
                {
                    Hold(t, action.Dc, condition, action.Ability);
                    t.HoldWorsens = action.Worsens;
                }
                if (concentration is not null && t.Conditions.Has(condition))
                {
                    t.ConcentrationBy = monster.Id;
                    t.SpellConditions = [.. t.SpellConditions, condition.ToString()];
                }
            }
            if (action.Grapple is not null && !t.IsDown)
                MonsterGrapple(monster, source, t);
            if (action.Hindrance is { } hindrance && !t.IsDown)
                Hinder(t, monster, action, hindrance);
        }
    }

    /// <summary>An option standing for a monster's action in damage logs (no attack roll).</summary>
    private static AttackOption MonsterActionSource(string id, LocalizedText name, DamageType type, MonsterGrapple? grapple) => new()
    {
        Id = "action:" + id,
        Name = name,
        Melee = true,
        BuildTest = () => new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Strength)),
        DamageBonus = 0,
        DamageType = type,
        Grapple = grapple,
    };

    // ───────────── Swallow ─────────────

    /// <summary>The party character a monster has swallowed, or null.</summary>
    public Combatant? SwallowedOf(Combatant monster) => Party.FirstOrDefault(p => p.SwallowedBy == monster.Id);

    /// <summary>The party character a monster can swallow now (its action): one it grapples, small enough.</summary>
    internal Combatant? SwallowPrey(Combatant monster) =>
        monster.Monster?.Traits.OfType<SwallowTrait>().FirstOrDefault() is { } swallow && !monster.ActionUsed && SwallowedOf(monster) is null
            ? Party.FirstOrDefault(p => p.GrappledBy == monster.Id && !p.Dead && Size(p) <= swallow.MaxSize)
            : null;

    /// <summary>Swallow (an action): the grappled target is no longer Grappled but Blinded and Restrained, inside the monster.</summary>
    internal void Swallow(Combatant monster, Combatant prey)
    {
        var swallow = monster.Monster!.Traits.OfType<SwallowTrait>().First();
        monster.ActionUsed = true;
        monster.AttacksLeft = 0;
        prey.GrappledBy = null;
        prey.GrappleDc = 0;
        prey.SwallowedBy = monster.Id;
        prey.SwallowedRound = Round;
        prey.MovementLeft = 0;
        prey.Conditions = prey.Conditions.Without(Condition.Grappled).With(Condition.Blinded).With(Condition.Restrained);
        Say(LocalizedText.Create(l => l.Pick(
                $"{monster.Name[l]} engloutit {prey.Name[l]} ({swallow.Name[l]}) : Aveuglé et Entravé, à l’abri de tout ce qui est hors de {monster.Name[l]} ; {swallow.Damage} dégâts d’acide à la fin de ses tours.",
                $"{monster.Name[l]} swallows {prey.Name[l]} ({swallow.Name[l]}): Blinded and Restrained, sheltered from everything outside {monster.Name[l]}; {swallow.Damage} Acid damage at the end of its turns.")),
            LocalizedText.Create(l => l.Pick($"{monster.Name[l]} engloutit {prey.Name[l]} !", $"{monster.Name[l]} swallows {prey.Name[l]}!")));
    }

    /// <summary>End of a swallowing monster's turn: the swallowed target takes its damage (the giant frog then spits it out).</summary>
    private void Digest(Combatant monster)
    {
        if (monster.Dead || SwallowedOf(monster) is not { } prey || monster.Monster?.Traits.OfType<SwallowTrait>().FirstOrDefault() is not { } swallow)
            return;
        // The giant frog digests at the end of its next turn, not of the one it swallowed in.
        if (swallow.Disgorge && prey.SwallowedRound == Round)
            return;
        var (value, text) = RollDamage(DiceExpression.Parse(swallow.Damage), critical: false, greatWeapon: false);
        Damage(monster, MonsterActionSource("swallow", swallow.Name, swallow.DamageType, null), prey, value, swallow.DamageType, critical: false, LocalizedText.Invariant(text));
        if (swallow.Disgorge && !prey.Dead && prey.HitPoints > 0 && prey.SwallowedBy == monster.Id)
            FreeSwallowed(prey, LocalizedText.Create(l => l.Pick($"{monster.Name[l]} le recrache", $"{monster.Name[l]} disgorges them")));
        CheckOutcome();
    }

    /// <summary>A swallowed character comes out (spat out, or the swallower is down): Prone, no longer Blinded nor Restrained.</summary>
    private void FreeSwallowed(Combatant prey, LocalizedText why)
    {
        prey.SwallowedBy = null;
        prey.Conditions = prey.Conditions.Without(Condition.Blinded).Without(Condition.Restrained).With(Condition.Prone);
        if (prey == Current && !IsOver)
            prey.MovementLeft = Math.Max(0, Speed(prey) - 5);
        Say(LocalizedText.Create(l => l.Pick($"  {prey.Name[l]} sort de l’estomac ({why[l]}) et tombe À terre.", $"  {prey.Name[l]} comes out ({why[l]}), Prone.")));
    }

    /// <summary>Swallowed characters whose swallower is out of the fight crawl out of it.</summary>
    private void CheckSwallowed()
    {
        foreach (var prey in Party.Where(p => p.SwallowedBy is not null).ToList())
            if (_order.FirstOrDefault(c => c.Id == prey.SwallowedBy) is not { Dead: false })
                FreeSwallowed(prey, new("l’engloutisseur est hors de combat", "the swallower is out of the fight"));
    }

    /// <summary>Why <paramref name="attacker"/> can't strike <paramref name="target"/> through a swallowing, or null.</summary>
    private LocalizedText? SwallowBlocks(Combatant attacker, Combatant target)
    {
        if (attacker.SwallowedBy is { } inside && target.Id != inside)
            return LocalizedText.Create(l => l.Pick($"{attacker.Name[l]}, englouti, ne peut atteindre que {Find(inside).Name[l]}.", $"{attacker.Name[l]}, swallowed, can only reach {Find(inside).Name[l]}."));
        if (target.SwallowedBy is { } holder && attacker.Id != holder)
            return LocalizedText.Create(l => l.Pick($"{target.Name[l]} est englouti : hors d’atteinte.", $"{target.Name[l]} is swallowed: out of reach."));
        return null;
    }
}
