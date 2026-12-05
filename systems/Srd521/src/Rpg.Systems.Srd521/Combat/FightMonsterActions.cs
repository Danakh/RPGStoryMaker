using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Monster actions besides attack rolls: actions forcing a saving throw (the constrictor snake's Constrict) and Swallow
/// (giant frog, giant toad). A swallowed member of the party's side (a character or an ally) is Blinded and Restrained, has
/// Total Cover against everything outside (monsters leave them, they can only strike their swallower) and keeps the party
/// from moving away.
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
        RechargeTraits(monster);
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
        return Party.Where(p => !p.IsDown && !Hidden(p) && p.SwallowedBy is null && p.PossessedBy is null && !Holds(monster, action, p)
            && (!action.Possesses || Possessable(monster, p)) && CanSee(monster, p) && Size(p) <= action.MaxSize && Reaches(monster, action, p)
            && (action.TargetCondition is not { } needed || p.Conditions.Has(needed)) && !Immune(monster, action, p) && !Hindered(action, p)).ToList();
    }

    /// <summary>
    /// A creature that succeeded on its save against an action of this monster that grants immunity (Dreadful Glare), or a
    /// creature warded by Globe of Invulnerability against a magical action: a spell of level 5 or lower, or a magical
    /// action that is not a spell.
    /// </summary>
    private static bool Immune(Combatant monster, MonsterSaveAttackDefinition action, Combatant p) =>
        (action.ImmuneOnSuccess && ImmuneTo(p, monster, action.Id))
        || (action.Magical && action.SpellLevel is null or <= GlobeMaximumLevel && HasEffect(p, "globe-of-invulnerability"));

    /// <summary>Globe of Invulnerability: "any spell of level 5 or lower cast from outside the barrier can't affect anything within it".</summary>
    private const int GlobeMaximumLevel = 5;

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
                expected += fails * (condition is Condition.Stunned or Condition.Paralyzed or Condition.Incapacitated or Condition.Unconscious or Condition.Petrified ? 15 : 5);
            // A condition that burns each turn (Spores): about two turns of it.
            if (action.ConditionDamage is { } burning && action.ConditionDamageType is { } burningType && action.Condition is { } burnt && !p.Conditions.Has(burnt))
                expected += fails * 2 * AttackOption.Average(DiceExpression.Parse(burning)) * DefenseFactor(p, burningType);
            if (action.Hindrance is not null && !p.IsDown)
                expected += fails * 5;
            if (action.CorrodesMetal && MetalTarget(p) is not null)
                expected += fails * 4;
            // Possession: a character taken out of the fight and turned against the party (the game's valuation).
            if (action.Possesses && Possessable(monster, p))
                expected += fails * 40;
            bool grapples = action.Grapple is { } held && p.GrappledBy is null && PartySide.Count(x => x.GrappledBy == monster.Id) < held.Limit;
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
    /// end with the monster's Concentration. <paramref name="entering"/>: only <paramref name="target"/> is subjected to it,
    /// with Disadvantage — it walked into the monster (Ooze Cube).
    /// </summary>
    private void ResolveSaveAction(Combatant monster, MonsterSaveAttackDefinition action, Combatant target, string? concentration = null, bool entering = false)
    {
        var targets = entering ? [target] : SaveAttackArea(monster, action, target);
        if (action.Area != MonsterArea.Single && !entering)
            Say(LocalizedText.Create(l => $"{monster.Name[l]} — {action.Name[l]}" + l.Pick(" : ", ": ") + string.Join(", ", targets.Select(t => t.Name[l])) + "."));
        // The damage is rolled once, when first needed (after the first save: one target's save comes before its damage).
        (int Value, string Text)? damage = null, extra = null;
        var source = MonsterActionSource(action.Id, action.Name, action.DamageType ?? DamageType.Bludgeoning, action.Grapple);
        foreach (var t in targets)
        {
            if (t.Dead || IsOver)
                continue;
            var save = RollSave(t, action.Ability, action.Dc, action.Condition ?? (action.Grapple is null ? null : Condition.Grappled),
                entering ? RollMode.Disadvantage : action.TargetAdvantage && t.IsPlayer ? RollMode.Advantage : RollMode.Normal,
                action.Magical, entering ? LocalizedText.Create(l => l.Pick($"entré dans {monster.Name[l]}", $"entered {monster.Name[l]}")) : null);
            var described = D20TestText.Describe(save, SaveLabel(t, action.Ability));
            Say(action.Area == MonsterArea.Single || entering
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
            // Nightmare: a target with few enough Hit Points has the condition instead of the damage; the others only the damage.
            bool overwhelmed = failed && action.ConditionUpTo is { } upTo && t.HitPoints <= upTo;
            if (action.Damage is { } dice && action.DamageType is { } type && (failed || action.HalfOnSuccess) && !overwhelmed)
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
            if (action.ExtraDamage is { } extraDice && action.ExtraDamageType is { } extraType && !t.Dead)
            {
                var more = extra ??= RollDamage(DiceExpression.Parse(extraDice), critical: false, greatWeapon: false);
                int extraAmount = failed ? more.Value : action.HalfOnSuccess && !action.ExtraOnFailOnly ? more.Value / 2 : 0;
                if (extraAmount > 0)
                    Damage(monster, MonsterActionSource(action.Id, action.Name, extraType, null), t, extraAmount, extraType, critical: false, LocalizedText.Invariant(more.Text + (failed ? "" : " / 2")));
            }
            if (!failed || IsOver || t.Dead)
                continue;
            if (action.Confuses && t.IsPlayer)
            {
                t.ConfusedDc = action.Dc;
                if (concentration is not null)
                    t.ConcentrationBy = monster.Id;
                Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} est confus : à ses tours, 1d10 de 1 à 6 = aucune action.", $"  {t.Name[l]} is confused: on its turns a 1d10 of 1 to 6 means no action.")));
            }
            if (action.CorrodesMetal)
                CorrodeMetal(t, action);
            if (action.Possesses && !t.IsDown && Possessable(monster, t))
                Possess(monster, t, action.Name);
            // Freedom of Movement: no Paralyzed nor Restrained condition from a spell or another magical effect.
            if (action.Condition is Condition.Paralyzed or Condition.Restrained && action.Magical && FreedomOfMovement(t) is { } free)
                Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} ne subit pas l’état {RulesText.Name(action.Condition!.Value)[l]} ({free[l]}).",
                    $"  {t.Name[l]} doesn’t have the {RulesText.Name(action.Condition!.Value)[l]} condition ({free[l]}).")));
            else if (action.Condition is { } condition && !t.IsDown && !t.Conditions.Has(condition) && (action.ConditionUpTo is null || overwhelmed))
            {
                InflictUntil(t, condition, action.Name, action.Until, monster);
                if (condition == Condition.Charmed && t.IsPlayer && t.Conditions.Has(condition))
                {
                    t.CharmedBy = monster.Id;
                    t.Dominated = action.Dominates;
                    t.CharmBreak = action.CharmBreak ?? (action.Magical ? CharmBreak.Damage : CharmBreak.Never);
                    Say(LocalizedText.Create(l => action.Dominates
                        ? l.Pick($"  {t.Name[l]} est dominé : il obéit à {monster.Name[l]} et ne fera rien à ses tours.", $"  {t.Name[l]} is dominated: it obeys {monster.Name[l]} and does nothing on its turns.")
                        : l.Pick($"  {t.Name[l]} ne peut pas attaquer {monster.Name[l]} ni le viser d’un sort nuisible.", $"  {t.Name[l]} can’t attack {monster.Name[l]} nor target it with a harmful spell.")));
                }
                if (action.RepeatSave && t.Conditions.Has(condition))
                {
                    Hold(t, action.Dc, condition, action.Ability);
                    t.HoldWorsens = action.Worsens;
                }
                if (t.Conditions.Has(condition))
                {
                    Outlasts(t, action.Worsens ?? condition, action.Lasting);
                    InflictAlso(t, action.Also, action.Dc - save.Total, action.Name);
                }
                if (action.ConditionDamage is not null && t.Conditions.Has(condition))
                    StartConditionDamage(monster, action, t);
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

    /// <summary>The member of the party's side a monster has swallowed, or null.</summary>
    public Combatant? SwallowedOf(Combatant monster) => PartySide.FirstOrDefault(p => p.SwallowedBy == monster.Id);

    /// <summary>The member of the party's side a monster can swallow now (its action): one it grapples, small enough.</summary>
    internal Combatant? SwallowPrey(Combatant monster) =>
        monster.Monster?.Traits.OfType<SwallowTrait>().FirstOrDefault() is { } swallow && !monster.ActionUsed && SwallowedOf(monster) is null
            ? PartySide.FirstOrDefault(p => p.GrappledBy == monster.Id && !p.Dead && Size(p) <= swallow.MaxSize)
            : null;

    /// <summary>Swallow (an action): the grappled target is no longer Grappled but Blinded and Restrained, inside the monster.</summary>
    internal void Swallow(Combatant monster, Combatant prey)
    {
        var swallow = monster.Monster!.Traits.OfType<SwallowTrait>().First();
        monster.ActionUsed = true;
        monster.AttacksLeft = 0;
        prey.GrappledBy = null;
        prey.GrappleDc = 0;
        prey.GrappleEscapeDisadvantage = false;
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
        foreach (var prey in PartySide.Where(p => p.SwallowedBy is not null).ToList())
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

    // ───────────── Ooze Cube ─────────────

    private static OozeCubeTrait? OozeCube(Combatant monster) => monster.Monster?.Traits.OfType<OozeCubeTrait>().FirstOrDefault();

    /// <summary>
    /// A member of the party's side has just come within 5 feet of a Transparent Ooze Cube nobody has noticed (it has not
    /// moved nor acted yet): unless their passive Perception reaches the Transparent DC, they walk into it — its Engulf, with
    /// Disadvantage on the save.
    /// </summary>
    private void WalkIntoCube(Combatant cube, Combatant walker)
    {
        if (cube.Dead || walker.IsDown || IsOver || OozeCube(cube) is not { } ooze
            || cube.Monster!.Traits.OfType<TransparentTrait>().FirstOrDefault() is not { } transparent)
            return;
        int passive = walker.IsPlayer ? StatsOf(walker).PassivePerception : 10 + walker.Monster!.SkillModifier(Skill.Perception);
        if (passive >= transparent.Dc)
        {
            Say(LocalizedText.Create(l => l.Pick($"{walker.Name[l]} remarque à temps {cube.Name[l]}, presque invisible (Perception passive {passive}, DD {transparent.Dc}).",
                $"{walker.Name[l]} notices the nearly invisible {cube.Name[l]} in time (passive Perception {passive}, DC {transparent.Dc}).")));
            return;
        }
        Say(LocalizedText.Create(l => l.Pick($"{walker.Name[l]} ne voit pas {cube.Name[l]} (Perception passive {passive}, DD {transparent.Dc}) et entre dedans !",
                $"{walker.Name[l]} doesn’t see {cube.Name[l]} (passive Perception {passive}, DC {transparent.Dc}) and walks into it!")),
            LocalizedText.Create(l => l.Pick($"{walker.Name[l]} entre dans {cube.Name[l]} !", $"{walker.Name[l]} walks into {cube.Name[l]}!")));
        if (cube.Monster.SaveAttacks.FirstOrDefault(a => a.Id == ooze.Engulf) is { Grapple: { } hold } engulf
            && walker.GrappledBy is null && Size(walker) <= hold.MaxSize && PartySide.Count(p => p.GrappledBy == cube.Id) < hold.Limit)
        {
            ResolveSaveAction(cube, engulf, walker, entering: true);
            CheckOutcome();
        }
    }

    /// <summary>
    /// <paramref name="walkers"/> (the party's side) have just come within 5 feet of <paramref name="cube"/>: an unnoticed Ooze
    /// Cube catches those who don't see it (<see cref="WalkIntoCube"/>), then it is noticed.
    /// </summary>
    private void WalkIntoCube(Combatant cube, IEnumerable<Combatant> walkers)
    {
        if (cube.Noticed || OozeCube(cube) is null)
            return;
        foreach (var walker in walkers.ToList())
            WalkIntoCube(cube, walker);
        cube.Noticed = true;
    }

    /// <summary>Null when the current party character can pull <paramref name="targetId"/> out of the Ooze Cube holding it (an action).</summary>
    public LocalizedText? CanPullOut(string targetId) => Try(() => CheckPullOut(Find(targetId)));

    /// <summary>The members of the party's side held inside an Ooze Cube whom the current character could pull out now.</summary>
    public IReadOnlyList<Combatant> PullableOut => [.. PartySide.Where(p => CanPullOut(p.Id) is null)];

    private (Combatant Cube, OozeCubeTrait Ooze) CheckPullOut(Combatant target)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || !target.OnPartySide || target == c || target.Dead)
            throw new LocalizedException("Cible invalide : un membre du groupe pris dans un cube.", "Invalid target: a member of the party caught in a cube.");
        if (target.GrappledBy is not { } id || Find(id) is not { Dead: false } cube || OozeCube(cube) is not { } ooze)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} n’est pris dans aucun cube.", $"{target.Name[l]} is not caught in a cube.")));
        if (c.GrappledBy == cube.Id)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} est lui-même pris dans {cube.Name[l]}.", $"{c.Name[l]} is caught in {cube.Name[l]} too.")));
        if (c.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (RangeBetween(c, cube) != CombatRange.Melee)
            throw new LocalizedException(OutOfReach(c, cube));
        return (cube, ooze);
    }

    /// <summary>
    /// Ooze Cube: as an action, a creature within 5 feet of the cube pulls someone out with a Strength (Athletics) check
    /// (DC 12), and takes 3d6 Acid damage — the game's reading: reaching into the cube burns whether the pull succeeds or not.
    /// </summary>
    public void PullOut(string targetId)
    {
        var target = Find(targetId);
        var (cube, ooze) = CheckPullOut(target);
        UseAction();
        var c = Current;
        var setup = CreatureOf(c).BuildTest(D20TestSpec.Check(Skill.Athletics, ooze.PullDc));
        AddWeakness(setup, c, Ability.Strength);
        var result = D20TestResolver.Resolve(setup, _random);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} plonge les bras dans {cube.Name[l]} pour en extraire {target.Name[l]} : ", $"{c.Name[l]} reaches into {cube.Name[l]} to pull {target.Name[l]} out: ")
            + D20TestText.Describe(result, LocalizedText.Create(lang => $"{c.Name[lang]}, {RulesText.Name(Skill.Athletics)[lang]}"))[l]));
        var (value, text) = RollDamage(DiceExpression.Parse(ooze.PullDamage), critical: false, greatWeapon: false);
        Damage(cube, MonsterActionSource("ooze-cube", ooze.Name, ooze.PullDamageType, null), c, value, ooze.PullDamageType, critical: false, LocalizedText.Invariant(text));
        if (result.Success == true && !target.Dead && target.GrappledBy == cube.Id)
            EndGrapple(target, LocalizedText.Create(l => l.Pick($"extrait de {cube.Name[l]}", $"pulled out of {cube.Name[l]}")));
        CheckOutcome();
    }
}
