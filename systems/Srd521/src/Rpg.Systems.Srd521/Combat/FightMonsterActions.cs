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

    /// <summary>The party characters a monster's save attack can be used on now: within 5 feet, seen, small enough.</summary>
    internal IReadOnlyList<Combatant> SaveAttackTargets(Combatant monster, MonsterSaveAttackDefinition action) =>
        Party.Where(p => !p.IsDown && !Hidden(p) && p.SwallowedBy is null && RangeBetween(monster, p) == CombatRange.Melee
            && CanSee(monster, p) && Size(p) <= action.MaxSize).ToList();

    /// <summary>Chance × average damage of a monster's save attack on <paramref name="target"/> (a grapple counts a quarter more).</summary>
    internal double ExpectedSaveAttack(Combatant monster, MonsterSaveAttackDefinition action, Combatant target)
    {
        int bonus = StatsOf(target).SavingThrowModifier(action.Ability);
        double fails = Math.Clamp((action.Dc - 1 - bonus) / 20.0, 0.05, 0.95);
        double damage = AttackOption.Average(DiceExpression.Parse(action.Damage)) * DefenseFactor(target, action.DamageType);
        bool grapples = action.Grapple is not null && target.GrappledBy is null && !Party.Any(p => p.GrappledBy == monster.Id);
        return fails * damage * (grapples ? 1.25 : 1);
    }

    /// <summary>
    /// A monster's action forcing a saving throw on a party character (its action): on a failure the damage, and the
    /// Grappled condition when the action grapples (one creature per monster).
    /// </summary>
    internal void MonsterSaveAttack(Combatant monster, MonsterSaveAttackDefinition action, Combatant target)
    {
        monster.ActionUsed = true;
        monster.AttacksLeft = 0;
        EndHiding(monster, new("attaque", "attacks"));
        var save = RollSave(target, action.Ability, action.Dc, action.Grapple is null ? null : Condition.Grappled);
        Say(LocalizedText.Create(l => $"{monster.Name[l]} → {target.Name[l]}, {action.Name[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, action.Ability))[l]}"));
        if (save.Success != true)
        {
            var source = MonsterActionSource(action.Id, action.Name, action.DamageType, action.Grapple);
            var (value, text) = RollDamage(DiceExpression.Parse(action.Damage), critical: false, greatWeapon: false);
            Damage(monster, source, target, value, action.DamageType, critical: false, LocalizedText.Invariant(text));
            if (!IsOver && !target.IsDown)
                MonsterGrapple(monster, source, target);
        }
        CheckOutcome();
        if (!IsOver)
            TriggerReadied(monster);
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
