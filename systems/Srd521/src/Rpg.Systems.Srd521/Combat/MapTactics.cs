using Rpg.Systems.Srd521.Definitions;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// How a creature that plays by itself fights on a map (the game's rule: the SRD sets none): its role says what it does best, its
/// discipline how well it goes about it. Given the fight, it weighs the plans of <see cref="CombatTactics"/> (whom to strike, from which
/// square) and makes the moves around them. <see cref="MonsterTactics"/> reads both from a stat block, <see cref="PartyTactics"/> from what a
/// member of the party can do. Deterministic; fights on zones never read it.
/// </summary>
internal abstract class MapTactics
{
    /// <summary>How many squares are looked at closely (their cover) when choosing one.</summary>
    private const int SquaresWeighed = 40;

    protected readonly Fight _fight;
    protected readonly Combatant _self;
    protected readonly GridField _grid;
    private readonly Dictionary<Cell, double> _shelter = [];
    private readonly Dictionary<Cell, int> _nearestFoe = [];
    private List<Footprint>? _foeSpaces;

    protected MapTactics(Fight fight, Combatant self, MonsterRole role, MonsterDiscipline discipline) =>
        (_fight, _self, _grid, Role, Discipline) = (fight, self, fight.Grid!, role, discipline);

    /// <summary>The tactics of whoever plays by itself on a map; null on zones.</summary>
    public static MapTactics? Of(Fight fight, Combatant c) => fight.Grid is null ? null
        : c.IsPlayer ? new PartyTactics(fight, c) : c.Monster is not null ? new MonsterTactics(fight, c) : null;

    public MonsterRole Role { get; }
    public MonsterDiscipline Discipline { get; }

    /// <summary>Stays away from the enemy when it can.</summary>
    protected bool KeepsAway => Discipline >= MonsterDiscipline.Trained && Role is MonsterRole.Shooter or MonsterRole.Caster or MonsterRole.Lurker;

    // ───────────── Whom to strike ─────────────

    /// <summary>What the preferred target is worth more than another, as a factor.</summary>
    public virtual double Weight(Combatant target, Combatant? preferred) => target != preferred ? 1 : 1.25;

    /// <summary>Whom to walk to when nobody can be struck this turn: the preferred one, unless no way leads there.</summary>
    public Combatant Toward(IReadOnlyList<Combatant> standing, Combatant preferred)
    {
        var reach = _grid.Reach(_self);
        return WalkTo(reach, preferred) is not null ? preferred : Nearest(standing, reach) ?? preferred;
    }

    /// <summary>The nearest on foot; null when no way leads to any of them.</summary>
    protected Combatant? Nearest(IReadOnlyList<Combatant> standing, ReachMap? reach = null)
    {
        reach ??= _grid.Reach(_self);
        return standing.Select(p => (Target: p, Cost: WalkTo(reach, p))).Where(x => x.Cost is not null)
            .OrderBy(x => x.Cost).ThenBy(x => _fight.Distance(_self, x.Target)).Select(x => x.Target).FirstOrDefault();
    }

    /// <summary>What walking into melee with <paramref name="target"/> costs; null when there is no way.</summary>
    private int? WalkTo(ReachMap reach, Combatant target)
    {
        var goal = _grid.Space(target);
        if (_grid.Space(_self).Distance(goal) <= 1)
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
    public bool Repositions(AttackOption option, bool harmed) => !_self.ActionUsed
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
    public virtual double Suits(AttackOption option, Combatant target, Cell cell)
    {
        if (option.Melee)
        {
            // The trained who shoot better than they strike only come to blows when they must.
            double factor = KeepsAway && Role != MonsterRole.Lurker ? 0.75 : 1;
            if (Role != MonsterRole.Pack)
                return factor;
            // A pack surrounds: away from those already on the same prey, so that everyone finds room.
            var around = Friends().Where(e => _fight.InMelee(e, target)).ToList();
            return around.Count == 0 ? factor : factor * (1 + 0.04 * Math.Min(3, around.Min(e => Space(cell).Distance(_grid.Space(e)))));
        }
        return Discipline >= MonsterDiscipline.Trained ? 1 + Shelter(cell) : 1;
    }

    protected Footprint Space(Cell cell) => new(cell, _grid.Side(_self));

    protected bool Harmed(Cell cell) => _grid.From(_self, cell, () => _fight.InHarmsWay(_self));

    /// <summary>Its opponents still standing, those it knows of.</summary>
    protected List<Combatant> Foes() => [.. _fight.Opponents(_self).Where(o => !o.IsDown && !o.Incapacitated && !Fight.Hidden(o))];

    /// <summary>Those of its side still standing.</summary>
    protected IEnumerable<Combatant> Friends() => (_self.OnPartySide ? _fight.PartySide : _fight.Enemies).Where(e => e != _self && !e.IsDown);

    // Asked of every square within reach, for every attack: worked out once (Forget).
    private int NearestFoe(Cell cell)
    {
        if (_nearestFoe.TryGetValue(cell, out int known))
            return known;
        _foeSpaces ??= [.. Foes().Select(_grid.Space)];
        var space = Space(cell);
        int nearest = _foeSpaces.Count == 0 ? AwayEnough : int.MaxValue;
        foreach (var foe in _foeSpaces)
            nearest = Math.Min(nearest, space.Distance(foe));
        return _nearestFoe[cell] = nearest;
    }

    /// <summary>The enemies may have moved or fallen: squares are weighed again.</summary>
    private void Forget()
    {
        _shelter.Clear();
        _nearestFoe.Clear();
        _foeSpaces = null;
    }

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
        double cover = _grid.From(_self, cell, () => foes.Average(o => _grid.Cover(o, _self) switch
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

    protected bool CanWalk => !_fight.IsOver && !_self.IsDown && !_self.Incapacitated && _self.MovementLeft > 0 && _fight.Speed(_self) > 0
        && _self.SwallowedBy is null && _fight.Opponents(_self).All(p => p.GrappledBy != _self.Id && p.SwallowedBy != _self.Id);

    protected List<(Cell Cell, int Cost)> Squares(ReachMap reach) =>
        [.. reach.Cells.Where(x => x.Value.CanStop && x.Key != reach.Start).OrderBy(x => x.Value.Cost).ThenBy(x => x.Key.Y).ThenBy(x => x.Key.X).Select(x => (x.Key, x.Value.Cost))];

    /// <summary>
    /// Before its action: walks to where <paramref name="worth"/> (its breath, its spell…) is worth more than <paramref name="toBeat"/>, what it
    /// can do from here. Only a few squares are tried: the nearest within 5, 15, 30 and 60 feet of each target. Returns whether it moved.
    /// </summary>
    public bool Seek(IReadOnlyList<Combatant> targets, double toBeat, Func<double> worth)
    {
        if (!CanWalk)
            return false;
        var reach = _fight.Reachable(_self);
        var squares = Squares(reach);
        var tried = targets.SelectMany(t => new[] { 1, 3, 6, 12 }.Select(near => squares.Select(s => ((Cell Cell, int Cost)?)s)
            .FirstOrDefault(s => Space(s!.Value.Cell).Distance(_grid.Space(t)) <= near && _grid.Sees(Space(s.Value.Cell), _grid.Space(t))))).OfType<(Cell Cell, int Cost)>().Distinct().Take(12);
        (Cell Cell, double Worth)? best = null;
        foreach (var (cell, cost) in tried)
        {
            double value = _grid.From(_self, cell, worth) * Math.Max(0.25, 1 - ProvokedPenalty * _fight.Provoked(_self, cost, reach.PathTo(cell)).Count);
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
    /// Walks to the nearest square from which <paramref name="possible"/> (a heal) can be done for <paramref name="friend"/>: out of the enemies'
    /// strikes first, whatever the cost second. Returns whether it moved; false when no square will do.
    /// </summary>
    public bool Reach(Combatant friend, Func<bool> possible)
    {
        if (!CanWalk)
            return false;
        var reach = _fight.Reachable(_self);
        var space = _grid.Space(friend);
        var near = Squares(reach).Where(s => _grid.Sees(Space(s.Cell), space)).ToList();
        // A touch, Healing Word, Mass Cure Wounds: nothing else is tried.
        var tried = new[] { 1, 6, 12 }.SelectMany(band => near.Where(s => Space(s.Cell).Distance(space) <= band)
                .Select(s => (s.Cell, s.Cost, Struck: _fight.Provoked(_self, s.Cost, reach.PathTo(s.Cell)).Count + (Harmed(s.Cell) ? 1 : 0)))
                .OrderBy(s => s.Struck).ThenBy(s => s.Cost).Take(1))
            .OrderBy(s => s.Struck).ThenBy(s => s.Cost).ToList();
        foreach (var (cell, _, _) in tried)
            if (_grid.From(_self, cell, possible))
            {
                _fight.MoveTo(cell);
                return true;
            }
        return false;
    }

    /// <summary>
    /// Once it has acted, what is left of its movement: a trained shooter or spellcaster takes distance and cover without losing sight of
    /// the enemy, a lurker goes out of their sight. Never at the price of an Opportunity Attack (Nimble Escape's Disengage spares it).
    /// </summary>
    public virtual void Withdraw()
    {
        if (!KeepsAway || !CanWalk || Foes() is not { Count: > 0 } foes)
            return;
        Forget();
        var reach = _fight.Reachable(_self);
        bool slips = !_self.Disengaged && !_self.BonusActionUsed && !_self.OneActionOnly && _fight.CanDisengageAsBonus(_self);
        bool Seen(Cell cell) => foes.Any(o => _grid.Sees(Space(cell), _grid.Space(o)));
        double Worth(Cell cell) => Shelter(cell) + (Role == MonsterRole.Lurker && !Seen(cell) ? 0.3 : 0);
        double now = Harmed(reach.Start) ? -1 : Worth(reach.Start);
        var squares = Squares(reach).Where(s => (Role == MonsterRole.Lurker || Seen(s.Cell)) && !Harmed(s.Cell)).ToList();
        var ranked = Sheltered(squares).Concat(Role == MonsterRole.Lurker ? squares.Select(s => s.Cell).Where(c => !Seen(c)).Take(SquaresWeighed) : [])
            .Distinct().Select(cell => (Cell: cell, Worth: Worth(cell))).Where(x => x.Worth > now + 0.03).OrderByDescending(x => x.Worth);
        foreach (var (cell, _) in ranked)
        {
            bool struck = _fight.Provoked(_self, reach.Cells[cell].Cost, reach.PathTo(cell)).Count > 0;
            if (struck && !slips)
                continue;
            if (struck)
                _fight.Disengage(bonusAction: true);
            _fight.MoveTo(cell);
            return;
        }
    }
}
