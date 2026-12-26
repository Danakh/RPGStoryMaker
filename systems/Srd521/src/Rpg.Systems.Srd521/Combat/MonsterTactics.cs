using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// How a monster fights on a map, a follower or a summoned creature of the party included: its <see cref="MonsterRole"/> and its
/// <see cref="MonsterDiscipline"/>, read from its stat block.
/// </summary>
internal sealed class MonsterTactics(Fight fight, Combatant monster) : MapTactics(fight, monster, RoleOf(monster.Monster!), DisciplineOf(monster.Monster!))
{
    // ───────────── Reading the stat block ─────────────

    public static MonsterDiscipline DisciplineOf(MonsterDefinition monster) => monster.Tactics?.Discipline ?? monster.Abilities.Intelligence switch
    {
        <= 3 => MonsterDiscipline.Mindless,
        <= 7 => MonsterDiscipline.Instinctive,
        <= 11 => MonsterDiscipline.Trained,
        _ => MonsterDiscipline.Cunning,
    };

    public static MonsterRole RoleOf(MonsterDefinition monster)
    {
        if (monster.Tactics?.Role is { } written)
            return written;
        static double Damage(MonsterAttackDefinition a) =>
            AttackOption.Average(a.DamageExpression) + (a.ExtraDamage is { } extra ? AttackOption.Average(Rpg.Core.Dice.DiceExpression.Parse(extra)) : 0);
        double melee = monster.Attacks.Where(a => a.IsMelee).Select(Damage).DefaultIfEmpty(0).Max();
        // A weapon thrown a few squares away does not make a shooter.
        double ranged = monster.Attacks.Where(a => a.IsRanged && a.RangeNormal >= 60).Select(Damage).DefaultIfEmpty(0).Max();
        int spells = monster.Spells.Count(s => !s.BonusAction);
        bool big = monster.Size >= Size.Large;
        return monster.Has<PackTacticsTrait>() ? MonsterRole.Pack
            : !big && (spells >= 4 || spells > 0 && ranged >= melee) ? MonsterRole.Caster
            : monster.Traits.OfType<NimbleEscapeTrait>().Any(t => t.Hide) ? MonsterRole.Lurker
            : ranged > 0 && ranged >= melee ? MonsterRole.Shooter
            : big ? MonsterRole.Brute : MonsterRole.Melee;
    }

    /// <summary>How many opponents a friend caught in an area of <paramref name="from"/> is worth sparing: the cunning never catch one.</summary>
    public static double FriendWeight(Combatant from) => from is not { IsEnemy: true, Monster: { } monster } ? Fight.FriendWeight : DisciplineOf(monster) switch
    {
        MonsterDiscipline.Mindless => 0.5,
        MonsterDiscipline.Instinctive => 1,
        MonsterDiscipline.Trained => Fight.FriendWeight,
        _ => 100,
    };

    // ───────────── Whom to strike ─────────────

    /// <summary>
    /// Whom it would rather strike: <paramref name="own"/> (each its own, so that they spread) for a creature of instinct; the trained strike
    /// the same one together, the most hurt; the cunning look first for whoever holds a spell, then for spellcasters.
    /// </summary>
    public Combatant Preferred(IReadOnlyList<Combatant> standing, Combatant own) => Discipline switch
    {
        MonsterDiscipline.Mindless => Nearest(standing) ?? own,
        MonsterDiscipline.Instinctive => own,
        _ => standing.OrderByDescending(p => Discipline == MonsterDiscipline.Cunning ? _fight.SpellThreat(p) : 0)
            .ThenBy(p => (double)p.HitPoints / Math.Max(1, p.MaxHitPoints))
            .ThenByDescending(p => Friends().Count(e => _fight.InMelee(e, p)))
            .ThenBy(p => _fight.Distance(_self, p)).First(),
    };

    /// <summary>Those it thinks of striking: the mindless rush at the nearest and see nobody else.</summary>
    public IReadOnlyList<Combatant> Targets(IReadOnlyList<Combatant> standing, Combatant preferred) =>
        Discipline == MonsterDiscipline.Mindless ? [preferred] : standing;

    public override void Withdraw()
    {
        base.Withdraw();
        _fight.Soar(_self);
    }

    public override double Weight(Combatant target, Combatant? preferred) => target != preferred ? 1
        : Discipline == MonsterDiscipline.Cunning && _fight.SpellThreat(target) > 0 ? 1.5 : 1.25;
}
