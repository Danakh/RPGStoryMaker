using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// A condition a monster inflicted that ends by itself at the start or end of a turn of <see cref="TurnOf"/> (the target or
/// the monster) coming after turn counter <see cref="Since"/>: the ghast's Paralyzed "until the end of its next turn".
/// </summary>
public sealed record TimedCondition(Condition Condition, string TurnOf, bool AtEnd, int Since);

/// <summary>
/// A condition a monster inflicted on a party character that outlasts the fight (<see cref="ConditionLasting"/>: the
/// cockatrice's Petrified for 24 hours), kept on the sheet's clock once the fight is over if the character still has it.
/// </summary>
/// <param name="Wakes">A sleep: damage or a shake ends it (<see cref="TimedEffect.Wakes"/>).</param>
/// <param name="While">It lasts only while the character has this condition too.</param>
public sealed record LastingCondition(Condition Condition, EffectEnd End, int? Minutes, bool Wakes = false, Condition? While = null);

/// <summary>
/// Monster traits read by the combat engine besides attacks and actions: conditions that end by themselves, auras at the
/// start or end of a turn, Regeneration, damage absorption, Death Burst, Parry, Legendary Resistance, drained Hit Point
/// maximums, and the Advantage given by Blood Frenzy, Bloodied Frenzy and Aura of Authority.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Conditions that end by themselves ─────────────

    /// <summary>
    /// Inflicts <paramref name="condition"/> on <paramref name="target"/> (a monster's effect), ending by itself as
    /// <paramref name="until"/> says (measured from <paramref name="source"/>'s turns for the monster's own turn).
    /// </summary>
    private void InflictUntil(Combatant target, Condition condition, LocalizedText name, ConditionEnd? until, Combatant source)
    {
        if (target.Conditions.Has(condition) || target.Monster?.ConditionImmunities.Contains(condition) == true)
            return;
        Inflict(target, condition, name);
        if (until is not { } end)
            return;
        bool ofTarget = end is ConditionEnd.TargetTurnStart or ConditionEnd.TargetTurnEnd;
        bool atEnd = end is ConditionEnd.TargetTurnEnd or ConditionEnd.SourceTurnEnd;
        // During the target's own turn (a Stench at its start), "its next turn" is the following one.
        target.TimedConditions = [.. target.TimedConditions, new TimedCondition(condition, ofTarget ? target.Id : source.Id, atEnd, _turnCounter)];
    }

    /// <summary>
    /// <paramref name="condition"/>, which a monster's action gave <paramref name="target"/> (or will give it on a failed
    /// repeated save), outlasts the fight as <paramref name="lasting"/> says, if the party character still has it at the end.
    /// </summary>
    private static void Outlasts(Combatant target, Condition condition, ConditionLasting? lasting)
    {
        if (lasting is null || !target.IsPlayer)
            return;
        target.LastingConditions = [.. target.LastingConditions.Where(l => l.Condition != condition),
            new LastingCondition(condition, lasting.End, lasting.Minutes, lasting.Wakes, lasting.While)];
        FallAsleep(target);
    }

    /// <summary>A party character Unconscious from a monster's sleep (<see cref="ConditionLasting.Wakes"/>, with Hit Points left): damage or a shake wakes it.</summary>
    internal static void FallAsleep(Combatant c)
    {
        if (c.PoisonSleep is null && c.HitPoints > 0 && c.Conditions.Has(Condition.Unconscious)
            && c.LastingConditions.Any(l => l.Condition == Condition.Unconscious && l.Wakes))
            c.PoisonSleep = SlumberId;
    }

    /// <summary><see cref="Combatant.PoisonSleep"/> of a monster's sleep, not a poison's.</summary>
    internal const string SlumberId = "sleep";

    /// <summary>
    /// <paramref name="condition"/> and the conditions a failed save adds (<see cref="MonsterSaveAttackDefinition.Also"/>,
    /// <paramref name="failedBy"/>: how much the save missed by), each lasting as its data says.
    /// </summary>
    private void InflictAlso(Combatant target, IReadOnlyList<MonsterExtraCondition> also, int failedBy, LocalizedText source)
    {
        foreach (var extra in also.Where(e => failedBy >= e.FailedBy))
        {
            if (target.Dead || target.Conditions.Has(extra.Condition))
                continue;
            Inflict(target, extra.Condition, source);
            if (target.Conditions.Has(extra.Condition))
                Outlasts(target, extra.Condition, extra.Lasting);
        }
    }

    /// <summary>
    /// The conditions that last only while another one does (<see cref="LastingCondition.While"/>: Paralyzed while Poisoned)
    /// end once that one is gone (a cure, a save).
    /// </summary>
    internal void EndUnheldConditions()
    {
        foreach (var c in _order.Where(o => o.LastingConditions.Any(l => l.While is not null)))
            foreach (var held in c.LastingConditions.Where(l => l.While is { } holder && !c.Conditions.Has(holder) && c.Conditions.Has(l.Condition)).ToList())
            {
                c.Conditions = c.Conditions.Without(held.Condition);
                c.LastingConditions = [.. c.LastingConditions.Where(l => l != held)];
                if (held.Condition == Condition.Unconscious)
                    c.PoisonSleep = null;
                if (!c.Dead)
                    Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} n’a plus l’état {RulesText.Name(held.Condition)[l]} (plus {RulesText.Name(held.While!.Value)[l]}).",
                        $"  {c.Name[l]} no longer has the {RulesText.Name(held.Condition)[l]} condition (no longer {RulesText.Name(held.While!.Value)[l]}).")));
            }
    }

    /// <summary>At the start (or end) of <paramref name="c"/>'s turn, the conditions ending then end.</summary>
    private void ExpireConditions(Combatant c, bool atEnd)
    {
        EndUnheldConditions();
        foreach (var other in _order.Where(o => o.TimedConditions.Count > 0))
        {
            var ending = other.TimedConditions.Where(t => t.TurnOf == c.Id && t.AtEnd == atEnd && t.Since < _turnCounter).ToList();
            if (ending.Count == 0)
                continue;
            other.TimedConditions = [.. other.TimedConditions.Except(ending)];
            foreach (var timed in ending.Where(t => other.Conditions.Has(t.Condition) && other.TimedConditions.All(x => x.Condition != t.Condition)))
            {
                other.Conditions = other.Conditions.Without(timed.Condition);
                if (!other.Dead)
                    Say(LocalizedText.Create(l => l.Pick($"  {other.Name[l]} n’a plus l’état {RulesText.Name(timed.Condition)[l]}.",
                        $"  {other.Name[l]} no longer has the {RulesText.Name(timed.Condition)[l]} condition.")));
            }
        }
    }

    /// <summary>Whether <paramref name="target"/> is immune to <paramref name="what"/> of <paramref name="monster"/> after a successful save.</summary>
    private static bool ImmuneTo(Combatant target, Combatant monster, string what) => target.ImmuneTo.Contains(ImmunityKey(monster, what));

    private static string ImmunityKey(Combatant monster, string what) => monster.Id + ":" + what;

    private static void MakeImmune(Combatant target, Combatant monster, string what)
    {
        if (!ImmuneTo(target, monster, what))
            target.ImmuneTo = [.. target.ImmuneTo, ImmunityKey(monster, what)];
    }

    // ───────────── Start and end of turns ─────────────

    /// <summary>
    /// Start of a monster's turn with Regeneration: it regains its Hit Points unless Acid or Fire stopped it; at 0 Hit Points
    /// without regenerating, it dies.
    /// </summary>
    private void Regenerate(Combatant c)
    {
        if (c.Dead || c.Monster?.Traits.OfType<RegenerationTrait>().FirstOrDefault() is not { } regeneration)
            return;
        bool stopped = c.RegenerationStopped;
        c.RegenerationStopped = false;
        if (stopped)
        {
            if (c.HitPoints > 0)
            {
                Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne se régénère pas ce tour ({regeneration.Name[l]}).", $"{c.Name[l]} doesn’t regenerate this turn ({regeneration.Name[l]}).")));
                return;
            }
            c.Dead = true;
            c.Conditions = c.Conditions.Without(Condition.Unconscious);
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} commence son tour à 0 point de vie sans se régénérer : il meurt.", $"{c.Name[l]} starts its turn at 0 Hit Points and doesn’t regenerate: it dies.")),
                LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne se régénère pas et meurt enfin.", $"{c.Name[l]} fails to regenerate and dies at last.")));
            CheckOutcome();
            return;
        }
        if (c.HitPoints >= c.MaxHitPoints)
            return;
        int before = c.HitPoints;
        Heal(c, regeneration.HitPoints);
        if (before == 0)
            c.MovementLeft = Speed(c);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} se régénère ({regeneration.Name[l]}) : {before} → {c.HitPoints} PV.", $"{c.Name[l]} regenerates ({regeneration.Name[l]}): {before} → {c.HitPoints} HP.")),
            before == 0 ? LocalizedText.Create(l => l.Pick($"{c.Name[l]}, qu’on croyait abattu, se régénère et se relève !", $"{c.Name[l]}, thought slain, regenerates and rises again!")) : null);
    }

    /// <summary>Whether a monster dropping to 0 Hit Points stays alive until the start of its turn (Regeneration).</summary>
    private static bool Regenerates(Combatant c) => c.Monster?.Has<RegenerationTrait>() == true;

    /// <summary>Acid or Fire damage stops a monster's Regeneration on its next turn.</summary>
    private static void StopRegeneration(Combatant target, DamageType type)
    {
        if (target.Monster?.Traits.OfType<RegenerationTrait>().FirstOrDefault() is { } regeneration && regeneration.StoppedBy.Contains(type))
            target.RegenerationStopped = true;
    }

    /// <summary>
    /// Start of a creature's turn on the party's side: each monster's aura it stands in (Stench, Vile Appearance) makes it save,
    /// unless it succeeded before.
    /// </summary>
    private void TurnStartAuras(Combatant c)
    {
        if (!c.OnPartySide || c.IsDown)
            return;
        foreach (var monster in Enemies.Where(e => !e.Dead && !e.IsDown).ToList())
            foreach (var aura in monster.Monster?.Traits.OfType<TurnStartAuraTrait>() ?? [])
            {
                if (c.IsDown || IsOver || ImmuneTo(c, monster, "aura") || c.SwallowedBy is not null)
                    continue;
                var range = RangeBetween(monster, c);
                if (aura.RangeFeet <= 5 ? range != CombatRange.Melee : range.Feet() > aura.RangeFeet)
                    continue;
                if (aura.Sight && !CanSee(c, monster))
                    continue;
                var save = RollSave(c, aura.Ability, aura.Dc, aura.Condition);
                Say(LocalizedText.Create(l => $"{monster.Name[l]} — {aura.Name[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(c, aura.Ability))[l]}"));
                if (save.Success == true)
                {
                    MakeImmune(c, monster, "aura");
                    Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} est immunisé contre {aura.Name[l]} de {monster.Name[l]} pour 24 heures.",
                        $"  {c.Name[l]} is immune to {monster.Name[l]}’s {aura.Name[l]} for 24 hours.")));
                }
                else
                {
                    InflictUntil(c, aura.Condition, aura.Name, ConditionEnd.TargetTurnStart, monster);
                }
            }
    }

    /// <summary>End of a monster's turn: its aura (Fire Aura) burns each enemy in melee with it, unless it is Incapacitated.</summary>
    private void DamageAuras(Combatant monster)
    {
        if (monster.Dead || monster.Incapacitated || monster.Monster is null)
            return;
        foreach (var aura in monster.Monster.Traits.OfType<DamageAuraTrait>())
        {
            var victims = Opponents(monster).Where(o => !o.Dead && o.SwallowedBy is null && RangeBetween(monster, o) == CombatRange.Melee).ToList();
            if (victims.Count == 0)
                continue;
            Say(LocalizedText.Create(l => $"{monster.Name[l]} — {aura.Name[l]}" + l.Pick(" : ", ": ") + string.Join(", ", victims.Select(v => v.Name[l])) + "."));
            var (value, text) = RollDamage(DiceExpression.Parse(aura.Damage), critical: false, greatWeapon: false);
            foreach (var victim in victims)
                if (!victim.Dead && !IsOver)
                    Damage(monster, MonsterActionSource("aura", aura.Name, aura.DamageType, null), victim, value, aura.DamageType, critical: false, LocalizedText.Invariant(text));
        }
    }

    /// <summary>A monster with Death Burst just died: every other creature in melee with it saves against the explosion.</summary>
    private void DeathBurst(Combatant monster)
    {
        if (monster.Monster?.Traits.OfType<DeathBurstTrait>().FirstOrDefault() is not { } burst)
            return;
        var victims = _order.Where(o => o != monster && !o.Dead && o.SwallowedBy is null && RangeBetween(monster, o) == CombatRange.Melee).ToList();
        if (victims.Count == 0)
            return;
        Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} explose ({burst.Name[l]}) : ", $"{monster.Name[l]} explodes ({burst.Name[l]}): ")
            + string.Join(", ", victims.Select(v => v.Name[l])) + "."));
        var (value, text) = RollDamage(DiceExpression.Parse(burst.Damage), critical: false, greatWeapon: false);
        var source = MonsterActionSource("death-burst", burst.Name, burst.DamageType, null);
        foreach (var t in victims)
        {
            if (t.Dead || IsOver)
                continue;
            var save = RollSave(t, burst.Ability, burst.Dc, null);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(t, burst.Ability))[l]));
            bool failed = save.Success != true;
            int amount = failed ? value : value / 2;
            if (amount > 0)
                Damage(monster, source, t, amount, burst.DamageType, critical: false, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
        }
    }

    // ───────────── Damage ─────────────

    /// <summary>Damage of the type a monster absorbs (Lightning Absorption) heals it instead: the amount healed, 0 otherwise.</summary>
    private int Absorbs(Combatant target, DamageType type, int amount) =>
        amount > 0 && target.Monster?.Traits.OfType<DamageAbsorptionTrait>().Any(a => a.DamageType == type) == true ? amount : 0;

    private void AbsorbDamage(Combatant target, DamageType type, int amount)
    {
        var trait = target.Monster!.Traits.OfType<DamageAbsorptionTrait>().First(a => a.DamageType == type);
        int before = target.HitPoints;
        Heal(target, amount);
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} absorbe {amount} dégâts {RulesText.Name(type)[l].ToLowerInvariant()} ({trait.Name[l]}) : {before} → {target.HitPoints} PV.",
            $"  {target.Name[l]} absorbs {amount} {RulesText.Name(type)[l]} damage ({trait.Name[l]}): {before} → {target.HitPoints} HP.")));
    }

    /// <summary>A party character's Hit Point maximum decreases (Life Drain) until a Long Rest; it dies when it reaches 0.</summary>
    private void DrainMaximum(Combatant target, int amount, LocalizedText source)
    {
        if (amount <= 0 || target.Dead)
            return;
        target.MaxHitPoints = Math.Max(0, target.MaxHitPoints - amount);
        target.HitPoints = Math.Min(target.HitPoints, target.MaxHitPoints);
        if (target.IsPlayer)
            target.Sheet = target.Sheet with { HitPointMaximumReduction = target.Sheet.HitPointMaximumReduction + amount };
        Say(LocalizedText.Create(l => l.Pick($"  Maximum de points de vie de {target.Name[l]} réduit de {amount} ({source[l]}) : {target.MaxHitPoints}.",
            $"  {target.Name[l]}’s Hit Point maximum decreases by {amount} ({source[l]}): {target.MaxHitPoints}.")));
        if (target.MaxHitPoints == 0)
        {
            target.Dead = true;
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} meurt : son maximum de points de vie atteint 0.", $"  {target.Name[l]} dies: their Hit Point maximum reaches 0.")),
                LocalizedText.Create(l => l.Pick($"{source[l]} vide {target.Name[l]} de toute vie.", $"{source[l]} drains all life from {target.Name[l]}.")));
            CheckOutcome();
        }
    }

    /// <summary>A failed save against Death Glare: the target drops to 0 Hit Points.</summary>
    private void DropToZero(Combatant monster, Combatant target, LocalizedText source)
    {
        if (BecomeLycanthrope(target) is { } turned)
        {
            Say(LocalizedText.Create(l => $"  {target.Name[l]}{l.Pick(" — ", " — ")}{source[l]}{l.Pick(" : ", ": ")}{turned[l]}."), TurnedHighlight(target));
            CheckOutcome();
            return;
        }
        target.TemporaryHitPoints = 0;
        target.HitPoints = 0;
        if (target.IsPlayer)
        {
            target.Conditions = target.Conditions.With(Condition.Unconscious).With(Condition.Prone);
            target.DeathSaveSuccesses = target.DeathSaveFailures = 0;
            target.Stable = false;
            if (target.WildShapeForm is not null)
                EndWildShape(target, new("0 point de vie", "0 Hit Points"));
        }
        else
        {
            target.Dead = true;
        }
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} tombe à 0 point de vie ({source[l]}).", $"  {target.Name[l]} drops to 0 Hit Points ({source[l]}).")),
            LocalizedText.Create(l => l.Pick($"{source[l]} de {monster.Name[l]} terrasse {target.Name[l]}.", $"{monster.Name[l]}’s {source[l]} fells {target.Name[l]}.")));
        if (target.IsPlayer)
            As(target, () => EndConcentration(new("inconscient", "unconscious")));
        CheckOutcome();
    }

    // ───────────── Attack rolls and saving throws ─────────────

    /// <summary>The Advantage and Disadvantage a monster's traits give an attack roll (its own, or against it).</summary>
    /// <summary>Sunlight Sensitivity: Disadvantage on the monster's ability checks and attack rolls in sunlight.</summary>
    private void AddSunlightSensitivity(D20TestSetup setup, Combatant c)
    {
        if (Sunlight && c.Monster?.Traits.OfType<SunlightSensitivityTrait>().FirstOrDefault() is { } sensitivity)
            setup.AddAdvantage(sensitivity.Name, RollMode.Disadvantage);
    }

    private void AddMonsterTraitModifiers(D20TestSetup setup, Combatant attacker, AttackOption option, Combatant target)
    {
        if (attacker.Monster is { } monster && !attacker.OnPartySide)
        {
            if (monster.Traits.OfType<BloodiedAdvantageTrait>().FirstOrDefault() is { } frenzy && attacker.Bloodied && (!frenzy.MeleeOnly || option.Melee))
                setup.AddAdvantage(frenzy.Name, RollMode.Advantage);
            if (monster.Traits.OfType<BloodFrenzyTrait>().FirstOrDefault() is { } blood && target.HitPoints < target.MaxHitPoints)
                setup.AddAdvantage(blood.Name, RollMode.Advantage);
        }
        if (AuthorityOver(attacker) is { } authority)
            setup.AddAdvantage(authority, RollMode.Advantage);
        AddSunlightSensitivity(setup, attacker);
        AddLightSensitivity(setup, attacker);
        if (option.SpellId is null && option.Ability is { } ability)
            AddWeakness(setup, attacker, ability);
        if (target.Monster?.Traits.OfType<BlurredFormTrait>().FirstOrDefault() is { } blurred && !target.Incapacitated)
            setup.AddAdvantage(blurred.Name, RollMode.Disadvantage);
    }

    /// <summary>The Advantage a monster's traits give its saving throws (Magic Resistance, Bloodied Frenzy, Aura of Authority).</summary>
    private void AddMonsterSaveModifiers(D20TestSetup setup, Combatant c, bool magical)
    {
        if (c.Monster is not { } monster)
            return;
        if (magical && monster.Traits.OfType<MagicResistanceTrait>().FirstOrDefault() is { } resistance)
            setup.AddAdvantage(resistance.Name, RollMode.Advantage);
        if (monster.Traits.OfType<BloodiedAdvantageTrait>().FirstOrDefault() is { Saves: true } frenzy && c.Bloodied)
            setup.AddAdvantage(frenzy.Name, RollMode.Advantage);
        if (AuthorityOver(c) is { } authority)
            setup.AddAdvantage(authority, RollMode.Advantage);
    }

    /// <summary>The Aura of Authority an enemy stands in (its own or an ally's, within 10 feet: the same band), or null.</summary>
    private LocalizedText? AuthorityOver(Combatant c)
    {
        if (!c.IsEnemy || c.Dead)
            return null;
        var captain = Enemies.FirstOrDefault(e => !e.Dead && !e.Incapacitated && e.Monster?.Has<AuraOfAuthorityTrait>() == true
            && (e == c || RangeBetween(e, c) == CombatRange.Melee));
        return captain?.Monster!.Traits.OfType<AuraOfAuthorityTrait>().First().Name;
    }

    /// <summary>A monster that fails a save may succeed instead with its Legendary Resistance (uses per day).</summary>
    private D20TestResult LegendaryResistance(Combatant c, D20TestResult result)
    {
        if (c.IsPlayer || result.Success != false || c.Monster?.Traits.OfType<LegendaryResistanceTrait>().FirstOrDefault() is not { } legendary)
            return result;
        const string key = "legendary-resistance";
        int perDay = Lair ? legendary.PerDayInLair ?? legendary.PerDay : legendary.PerDay;
        int used = c.SpellsCast.GetValueOrDefault(key);
        if (used >= perDay)
            return result;
        c.SpellsCast = new Dictionary<string, int>(c.SpellsCast) { [key] = used + 1 };
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} choisit de réussir ({legendary.Name[l]}, {perDay - used - 1} restante(s)).",
            $"  {c.Name[l]} chooses to succeed instead ({legendary.Name[l]}, {perDay - used - 1} left).")));
        return result with { ForcedSuccess = true };
    }

    /// <summary>
    /// Parry: a monster hit by a melee attack roll adds its bonus to its AC with its Reaction when that turns the hit into a
    /// miss. Returns whether it did.
    /// </summary>
    private bool Parry(Combatant target, AttackOption option, int total, bool naturalCritical)
    {
        if (naturalCritical || !option.Melee || target.ReactionUsed || target.Incapacitated || target.IsPlayer
            || target.Monster?.Traits.OfType<ParryTrait>().FirstOrDefault() is not { } parry || total >= target.ArmorClass + parry.Bonus)
            return false;
        target.ReactionUsed = true;
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} pare ({parry.Name[l]}, Réaction) : CA {target.ArmorClass + parry.Bonus} contre cette attaque → raté.",
            $"  {target.Name[l]} parries ({parry.Name[l]}, Reaction): AC {target.ArmorClass + parry.Bonus} against this attack → miss.")));
        return true;
    }

    /// <summary>The saving throw a creature hit by a monster's attack makes (the ghast's Claw: Paralyzed until the end of its next turn).</summary>
    private void SaveOnHit(Combatant attacker, AttackOption option, Combatant target)
    {
        if (option.SaveOnHit is not { } effect || target.IsDown || target.Dead)
            return;
        var save = RollSave(target, effect.Ability, effect.Dc, effect.Condition);
        Say(LocalizedText.Create(l => $"  {option.Name[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, effect.Ability))[l]}"));
        if (save.Success == true || target.Conditions.Has(effect.Condition))
            return;
        InflictUntil(target, effect.Condition, option.Name, effect.Until, attacker);
        if (effect.RepeatSave && target.Conditions.Has(effect.Condition))
        {
            Hold(target, effect.Dc, effect.Condition, effect.Ability);
            target.HoldWorsens = effect.Worsens;
        }
        if (target.Conditions.Has(effect.Condition))
            Outlasts(target, effect.Worsens ?? effect.Condition, effect.Lasting);
    }

    /// <summary>
    /// A party character a monster's attack dropped to 0 Hit Points becomes Stable with the attack's conditions (the phase
    /// spider's Bite: Poisoned for 1 hour, Paralyzed while Poisoned); null when the attack has none.
    /// </summary>
    private LocalizedText? DroppedByAttack(AttackOption option, Combatant target)
    {
        if (option.OnDropToZero.Count == 0 || !target.IsPlayer || target.Dead)
            return null;
        target.Stable = true;
        foreach (var dropped in option.OnDropToZero)
        {
            if (target.Conditions.Has(dropped.Condition) || target.Monster?.ConditionImmunities.Contains(dropped.Condition) == true
                || StatsOf(target).ConditionImmunities.Contains(dropped.Condition))
                continue;
            target.Conditions = target.Conditions.With(dropped.Condition);
            Outlasts(target, dropped.Condition, dropped.Lasting);
        }
        var given = option.OnDropToZero.Select(d => d.Condition).Where(target.Conditions.Has).ToList();
        return LocalizedText.Create(l => l.Pick("Stabilisé", "Stable") + (given.Count == 0 ? "" : ", " + string.Join(", ", given.Select(g => RulesText.Name(g)[l]))));
    }
}
