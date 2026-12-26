using Rpg.Systems.Srd521.Definitions;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// How a monster fights on a map (the game's rule: the SRD sets none): its <see cref="MonsterRole"/>, read from the stat block, says
/// what it does best; its <see cref="MonsterDiscipline"/>, read from its Intelligence, how well it goes about it. Given the fight, it
/// weighs the plans of <see cref="CombatTactics"/> (whom to strike, from which square) and makes the moves around them. Deterministic;
/// fights on zones never read it.
/// </summary>
internal sealed class MonsterTactics
{
    /// <summary>How many squares are looked at closely (their cover) when choosing one.</summary>
    private const int SquaresWeighed = 40;

    private readonly Fight _fight;
    private readonly Combatant _monster;
    private readonly GridField _grid;
    private readonly Dictionary<Cell, double> _shelter = [];

    public MonsterTactics(Fight fight, Combatant monster)
    {
        (_fight, _monster, _grid) = (fight, monster, fight.Grid!);
        Role = RoleOf(monster.Monster!);
        Discipline = DisciplineOf(monster.Monster!);
    }

    public MonsterRole Role { get; }
    public MonsterDiscipline Discipline { get; }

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

    /// <summary>Stays away from the enemy when it can.</summary>
    private bool KeepsAway => Discipline >= MonsterDiscipline.Trained && Role is MonsterRole.Shooter or MonsterRole.Caster or MonsterRole.Lurker;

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
            .ThenByDescending(p => _fight.Enemies.Count(e => e != _monster && !e.IsDown && _fight.InMelee(e, p)))
            .ThenBy(p => _fight.Distance(_monster, p)).First(),
    };

    /// <summary>Those it thinks of striking: the mindless rush at the nearest and see nobody else.</summary>
    public IReadOnlyList<Combatant> Targets(IReadOnlyList<Combatant> standing, Combatant preferred) =>
        Discipline == MonsterDiscipline.Mindless ? [preferred] : standing;

    public double Weight(Combatant target, Combatant? preferred) => target != preferred ? 1
        : Discipline == MonsterDiscipline.Cunning && _fight.SpellThreat(target) > 0 ? 1.5 : 1.25;

    /// <summary>Whom to walk to when nobody can be struck this turn: the preferred one, unless no way leads there.</summary>
    public Combatant Toward(IReadOnlyList<Combatant> standing, Combatant preferred)
    {
        var reach = _grid.Reach(_monster);
        return WalkTo(reach, preferred) is not null ? preferred : Nearest(standing, reach) ?? preferred;
    }

    /// <summary>The nearest on foot; null when no way leads to any of them.</summary>
    private Combatant? Nearest(IReadOnlyList<Combatant> standing, ReachMap? reach = null)
    {
        reach ??= _grid.Reach(_monster);
        return standing.Select(p => (Target: p, Cost: WalkTo(reach, p))).Where(x => x.Cost is not null)
            .OrderBy(x => x.Cost).ThenBy(x => _fight.Distance(_monster, x.Target)).Select(x => x.Target).FirstOrDefault();
    }

    /// <summary>What walking into melee with <paramref name="target"/> costs; null when there is no way.</summary>
    private int? WalkTo(ReachMap reach, Combatant target)
    {
        var goal = _grid.Space(target);
        if (_grid.Space(_monster).Distance(goal) <= 1)
            return 0;
        return reach.Cells.Where(x => x.Value.CanStop && Space(x.Key).Distance(goal) <= 1).Select(x => (int?)x.Value.Cost).Min();
    }

    // ───────────── From which square ─────────────

    /// <summary>What each Opportunity Attack on the way takes off a plan's worth.</summary>
    public double ProvokedPenalty => Discipline switch { MonsterDiscipline.Mindless => 0, MonsterDiscipline.Instinctive => 0.15, _ => 0.35 };

    /// <summary>What ending the turn in an area that hurts leaves of a plan's worth.</summary>
    public double HarmFactor => Discipline switch { MonsterDiscipline.Mindless => 1, MonsterDiscipline.Instinctive => 0.6, _ => 0.4 };

    /// <summary>
    /// Whether it looks for a better square although it can attack from where it stands: out of an area that hurts, or, to shoot,
    /// for cover and distance. Never between two attacks.
    /// </summary>
    public bool Repositions(AttackOption option, bool harmed) => !_monster.ActionUsed
        && (harmed && Discipline > MonsterDiscipline.Mindless || !option.Melee && Discipline >= MonsterDiscipline.Trained);

    /// <summary>
    /// The squares worth weighing among those the attack can be made from (nearest first): the nearest, the nearest out of harm, then
    /// those that suit it best.
    /// </summary>
    public IEnumerable<Cell> Choose(AttackOption option, Combatant target, IReadOnlyList<(Cell Cell, int Cost)> good)
    {
        if (good.Count == 0)
            return [];
        var chosen = new List<Cell> { good[0].Cell };
        if (_fight.LingeringAreas.Count > 0 && Discipline > MonsterDiscipline.Mindless && good.Select(g => (Cell?)g.Cell).FirstOrDefault(c => !Harmed(c!.Value)) is { } safe)
            chosen.Add(safe);
        if (!option.Melee && Discipline >= MonsterDiscipline.Trained)
            chosen.AddRange(Sheltered(good).Take(3));
        else if (option.Melee && Role == MonsterRole.Pack)
            chosen.AddRange(good.OrderByDescending(g => Suits(option, target, g.Cell)).Take(2).Select(g => g.Cell));
        return chosen.Distinct();
    }

    /// <summary>What a square is worth for this attack, as a factor on the plan's: around 1.</summary>
    public double Suits(AttackOption option, Combatant target, Cell cell)
    {
        if (option.Melee)
        {
            // The trained who shoot better than they strike only come to blows when they must.
            double factor = KeepsAway && Role != MonsterRole.Lurker ? 0.75 : 1;
            if (Role != MonsterRole.Pack)
                return factor;
            // A pack surrounds: away from those already on the same prey, so that everyone finds room.
            var around = _fight.Enemies.Where(e => e != _monster && !e.IsDown && _fight.InMelee(e, target)).ToList();
            return around.Count == 0 ? factor : factor * (1 + 0.04 * Math.Min(3, around.Min(e => Space(cell).Distance(_grid.Space(e)))));
        }
        return Discipline >= MonsterDiscipline.Trained ? 1 + Shelter(cell) : 1;
    }

    private Footprint Space(Cell cell) => new(cell, _grid.Side(_monster));

    private bool Harmed(Cell cell) => _grid.From(_monster, cell, () => _fight.InHarmsWay(_monster));

    /// <summary>Its opponents still standing, those it knows of.</summary>
    private List<Combatant> Foes() => [.. _fight.Opponents(_monster).Where(o => !o.IsDown && !o.Incapacitated && !Fight.Hidden(o))];

    private int NearestFoe(Cell cell) => Foes().Select(o => Space(cell).Distance(_grid.Space(o))).DefaultIfEmpty(AwayEnough).Min();

    /// <summary>From this many squares on, farther is no better.</summary>
    private const int AwayEnough = 6;

    /// <summary>How well a square keeps it from its enemies: up to 0.1 for the distance, up to 0.15 for the cover.</summary>
    private double Shelter(Cell cell)
    {
        if (_shelter.TryGetValue(cell, out double known))
            return known;
        var foes = Foes();
        if (foes.Count == 0)
            return _shelter[cell] = 0;
        double cover = _grid.From(_monster, cell, () => foes.Average(o => _grid.Cover(o, _monster) switch
        {
            FightCover.Half => 0.5,
            FightCover.ThreeQuarters => 0.8,
            FightCover.Total => 1,
            _ => 0,
        }));
        return _shelter[cell] = 0.1 * Math.Min(AwayEnough, NearestFoe(cell)) / AwayEnough + 0.15 * cover;
    }

    /// <summary>These squares, the best sheltered first, the nearest to walk to among equals.</summary>
    private IEnumerable<Cell> Sheltered(IEnumerable<(Cell Cell, int Cost)> squares) =>
        squares.OrderByDescending(s => Math.Min(AwayEnough, NearestFoe(s.Cell))).ThenBy(s => s.Cost).Take(SquaresWeighed)
            .OrderByDescending(s => Shelter(s.Cell)).ThenBy(s => s.Cost).Select(s => s.Cell).ToList();

    // ───────────── Moves of its own ─────────────

    private bool CanWalk => !_fight.IsOver && !_monster.IsDown && !_monster.Incapacitated && _monster.MovementLeft > 0 && _fight.Speed(_monster) > 0
        && _monster.SwallowedBy is null && _fight.PartySide.All(p => p.GrappledBy != _monster.Id && p.SwallowedBy != _monster.Id);

    private List<(Cell Cell, int Cost)> Squares(ReachMap reach) =>
        [.. reach.Cells.Where(x => x.Value.CanStop && x.Key != reach.Start).OrderBy(x => x.Value.Cost).ThenBy(x => x.Key.Y).ThenBy(x => x.Key.X).Select(x => (x.Key, x.Value.Cost))];

    /// <summary>
    /// Before its action: walks to where <paramref name="worth"/> (its breath, its spell…) is worth more than <paramref name="toBeat"/>, what it
    /// can do from here. Only a few squares are tried: the nearest within 5, 15, 30 and 60 feet of each target. Returns whether it moved.
    /// </summary>
    public bool Seek(IReadOnlyList<Combatant> targets, double toBeat, Func<double> worth)
    {
        if (!CanWalk)
            return false;
        var reach = _fight.Reachable(_monster);
        var squares = Squares(reach);
        var tried = targets.SelectMany(t => new[] { 1, 3, 6, 12 }.Select(near => squares.Select(s => ((Cell Cell, int Cost)?)s)
            .FirstOrDefault(s => Space(s!.Value.Cell).Distance(_grid.Space(t)) <= near && _grid.Sees(Space(s.Value.Cell), _grid.Space(t))))).OfType<(Cell Cell, int Cost)>().Distinct().Take(12);
        (Cell Cell, double Worth)? best = null;
        foreach (var (cell, cost) in tried)
        {
            double value = _grid.From(_monster, cell, worth) * Math.Max(0.25, 1 - ProvokedPenalty * _fight.Provoked(_monster, cost, reach.PathTo(cell)).Count);
            if (_fight.LingeringAreas.Count > 0 && Harmed(cell))
                value *= HarmFactor;
            if (value > toBeat + 1e-9 && (best is null || value > best.Value.Worth + 1e-9))
                best = (cell, value);
        }
        if (best is not { } chosen)
            return false;
        _fight.MoveTo(chosen.Cell);
        return true;
    }

    /// <summary>
    /// Once it has acted, what is left of its movement: a trained shooter or spellcaster takes distance and cover without losing sight of
    /// the enemy, a lurker goes out of their sight. Never at the price of an Opportunity Attack (Nimble Escape's Disengage spares it).
    /// </summary>
    public void Withdraw()
    {
        if (!KeepsAway || !CanWalk || Foes() is not { Count: > 0 } foes)
            return;
        _shelter.Clear();
        var reach = _fight.Reachable(_monster);
        bool slips = !_monster.Disengaged && !_monster.BonusActionUsed && _fight.CanDisengageAsBonus(_monster);
        bool Seen(Cell cell) => foes.Any(o => _grid.Sees(Space(cell), _grid.Space(o)));
        double Worth(Cell cell) => Shelter(cell) + (Role == MonsterRole.Lurker && !Seen(cell) ? 0.3 : 0);
        double now = Harmed(reach.Start) ? -1 : Worth(reach.Start);
        var squares = Squares(reach).Where(s => (Role == MonsterRole.Lurker || Seen(s.Cell)) && !Harmed(s.Cell)).ToList();
        var ranked = Sheltered(squares).Concat(Role == MonsterRole.Lurker ? squares.Select(s => s.Cell).Where(c => !Seen(c)).Take(SquaresWeighed) : [])
            .Distinct().Select(cell => (Cell: cell, Worth: Worth(cell))).Where(x => x.Worth > now + 0.03).OrderByDescending(x => x.Worth);
        foreach (var (cell, _) in ranked)
        {
            bool struck = _fight.Provoked(_monster, reach.Cells[cell].Cost, reach.PathTo(cell)).Count > 0;
            if (struck && !slips)
                continue;
            if (struck)
                _fight.Disengage(bonusAction: true);
            _fight.MoveTo(cell);
            return;
        }
    }
}
