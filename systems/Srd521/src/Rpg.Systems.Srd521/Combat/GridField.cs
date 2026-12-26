using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// The battlefield on a map, square by square (SRD "Playing on a Grid"): everyone stands in a space of their own size and moves
/// alone. What a square costs and who may pass is the SRD's: Difficult Terrain and water cost double, one goes through the space
/// of an ally, of an Incapacitated creature, of a Tiny one or of one two sizes apart, without stopping in it. A swallowed
/// creature is where its swallower is, a ghost where the body it possesses is, a rider where their mount is.
/// </summary>
internal sealed class GridField(TacticalMap map, Fight fight) : IBattlefield
{
    /// <summary>A square, in feet.</summary>
    public const int Feet = 5;

    private readonly Dictionary<Combatant, Cell> _at = [];
    private readonly Dictionary<Combatant, int> _height = [];
    private readonly Dictionary<(Cell, Cell), bool> _sight = [];

    public TacticalMap Map => map;

    /// <summary>The ground of some squares changes (a door opens).</summary>
    public void Change(IReadOnlyCollection<Cell> cells, Terrain terrain)
    {
        map = map.With(cells, terrain);
        _sight.Clear();
    }

    // ───────────── Doors ─────────────

    public bool HasClosedDoors => map.Rows.Any(row => row.Contains('+') || row.Contains('='));

    /// <summary>The squares of a door with several leaves side by side, in the same state, from the top left.</summary>
    public IReadOnlyList<Cell> Leaves(Cell door)
    {
        var state = map[door];
        var leaves = new HashSet<Cell> { door };
        for (var next = new Queue<Cell>([door]); next.TryDequeue(out var cell);)
            foreach (var beside in new[] { cell.Offset(1, 0), cell.Offset(-1, 0), cell.Offset(0, 1), cell.Offset(0, -1) })
                if (map[beside] == state && leaves.Add(beside))
                    next.Enqueue(beside);
        return [.. leaves.OrderBy(c => c.Y).ThenBy(c => c.X)];
    }

    /// <summary>Whether someone's space is on a square.</summary>
    public bool Occupied(Cell cell) => _at.Keys.Any(c => !c.Dead && !Fight.Absent(c) && Space(c).Contains(cell));

    /// <summary>The first closed door on the way to the nearest of <paramref name="foes"/>, when none can be walked to without one; null otherwise.</summary>
    public Cell? DoorToward(Combatant c, IReadOnlyCollection<Combatant> foes)
    {
        int side = Side(c);
        var spaces = foes.Select(Space).ToList();
        bool Beside(Cell cell) => spaces.Exists(o => SpaceAt(c, cell).Distance(o) <= 1);
        if (Reach(c).Cells.Any(x => x.Value.CanStop && Beside(x.Key)))
            return null;
        var through = GridPaths.Flood(map, At(c), new Walker(this, c) { Doors = true });
        var goal = through.Cells.Where(x => Beside(x.Key)).OrderBy(x => x.Value.Cost).ThenBy(x => x.Key.Y).ThenBy(x => x.Key.X).Select(x => (Cell?)x.Key).FirstOrDefault();
        return goal is not { } to ? null
            : through.PathTo(to).SelectMany(step => new Footprint(step, side).Cells()).Where(cell => map[cell] is Terrain.ClosedDoor or Terrain.LockedDoor).Select(cell => (Cell?)cell).FirstOrDefault();
    }

    /// <summary>The way to the nearest square from which <paramref name="c"/> can put its hands on a door.</summary>
    public (ReachMap Reach, IReadOnlyList<Cell> Path) WayTo(Combatant c, Cell door)
    {
        var reach = Reach(c);
        int side = Side(c);
        var leaves = Leaves(door);
        var spot = reach.Cells.Where(x => x.Value.CanStop && leaves.Any(leaf => SpaceAt(c, x.Key).Distance(new(leaf, 1)) <= 1))
            .OrderBy(x => x.Value.Cost).ThenBy(x => x.Key.Y).ThenBy(x => x.Key.X).Select(x => (Cell?)x.Key).FirstOrDefault();
        return (reach, spot is { } cell ? reach.PathTo(cell) : []);
    }

    // ───────────── Spaces ─────────────

    /// <summary>The side of a creature's space: a square up to Medium, 2 for Large, 3 for Huge, 4 for Gargantuan.</summary>
    public int Side(Combatant c)
    {
        var size = fight.SizeOf(c);
        if (fight.MountOf(c) is { } mount && fight.SizeOf(mount) > size)
            size = fight.SizeOf(mount);
        return size switch { Size.Large => 2, Size.Huge => 3, Size.Gargantuan => 4, _ => 1 };
    }

    public Cell At(Combatant c) => _at.TryGetValue(Bearer(c), out var cell) ? cell
        : throw new InvalidOperationException($"{c.Id} was never placed on the battlefield.");

    /// <summary>Its own top left square, wherever it is carried: what is saved.</summary>
    public Cell? Own(Combatant c) => _at.TryGetValue(c, out var cell) ? cell : null;

    public Footprint Space(Combatant c)
    {
        var bearer = Bearer(c);
        return new(At(bearer), Side(bearer), Height(bearer));
    }

    /// <summary>Its space if it stood on another square, at the height it is now.</summary>
    public Footprint SpaceAt(Combatant c, Cell cell) => new(cell, Side(c), Height(c));

    /// <summary>How high above the ground it is, in squares: its mount's height in the saddle, its swallower's inside.</summary>
    public int Height(Combatant c)
    {
        if (_height.Count == 0)
            return 0;
        var bearer = Bearer(c);
        return _height.GetValueOrDefault(fight.MountOf(bearer) ?? bearer);
    }

    /// <summary>The height it holds by itself: what is saved.</summary>
    public int OwnHeight(Combatant c) => _height.GetValueOrDefault(c);

    public bool AnyoneAloft => _height.Count > 0;

    public void SetHeight(Combatant c, int squares)
    {
        var flier = fight.MountOf(c) ?? c;
        if (squares > 0)
            _height[flier] = squares;
        else
            _height.Remove(flier);
    }

    /// <summary>Whoever carries it inside: its swallower, the body it possesses.</summary>
    private Combatant Bearer(Combatant c) =>
        (c.SwallowedBy ?? c.Possessing) is { } id && fight.Order.FirstOrDefault(o => o.Id == id) is { } bearer && bearer != c ? bearer : c;

    public void Put(Combatant c, Cell cell)
    {
        _at[c] = cell;
        if (fight.MountOf(c) is { } mount)
            _at[mount] = cell;
    }

    /// <summary>What <paramref name="evaluate"/> gives with <paramref name="c"/> standing on another square (planning a move).</summary>
    public T From<T>(Combatant c, Cell cell, Func<T> evaluate)
    {
        var saved = _at[c];
        _at[c] = cell;
        try
        {
            return evaluate();
        }
        finally
        {
            _at[c] = saved;
        }
    }

    /// <summary>Those who hold a space of the map and are not <paramref name="c"/>, its mount or its rider.</summary>
    private IEnumerable<Combatant> Others(Combatant c) =>
        // While the fight is set up, nobody has rolled Initiative yet: those placed count.
        _at.Keys.Where(o => o != c && !o.Dead && o.SwallowedBy is null && !Fight.Absent(o) && (fight.Order.Count == 0 || fight.Order.Contains(o)) && o.MountId != c.Id && c.MountId != o.Id);

    /// <summary>Whether a creature may stand there: on the map, off walls and obstacles, in nobody else's space.</summary>
    public bool Free(Combatant c, Cell cell) => Free(c, cell, Height(c));

    /// <summary>The same at another height.</summary>
    public bool Free(Combatant c, Cell cell, int height)
    {
        var space = new Footprint(cell, Side(c), height);
        return Fits(space) && !Others(c).Any(o => Space(o).Overlaps(space));
    }

    /// <summary>From 10 feet up, only what reaches the ceiling is in the way.</summary>
    private const int OverObstacles = 2;

    private bool Fits(Footprint space) => space.Cells().All(cell => space.Height >= OverObstacles ? !map.Opaque(cell) : !map.Blocks(cell));

    /// <summary>A creature whose space is taken (it grew, was spat out, stopped among others) moves to the nearest one it fits in.</summary>
    public void Settle(Combatant c)
    {
        if (c.Dead || Bearer(c) != c || !_at.TryGetValue(c, out var cell) || Free(c, cell))
            return;
        if (Nearest(c, cell) is { } free)
            Put(c, free);
    }

    /// <summary>The free space nearest to <paramref name="around"/>, one it can walk to first (never the other side of a wall).</summary>
    private Cell? Nearest(Combatant c, Cell around, IEnumerable<Cell>? among = null)
    {
        var walk = GridPaths.Flood(map, around, new Ghost(map));
        return (among ?? map.Cells()).Where(cell => Free(c, cell))
            .OrderBy(cell => walk.Cells.TryGetValue(cell, out var reached) ? reached.Cost : 1000 + SquareTopology.Instance.Distance(around, cell))
            .ThenBy(cell => cell.Y).ThenBy(cell => cell.X).Select(cell => (Cell?)cell).FirstOrDefault();
    }

    /// <summary>One square wide and stopped by the ground alone: how far things are on foot.</summary>
    private sealed class Ghost(TacticalMap map) : IGridMover
    {
        public int Side => 1;
        public int? Cost(Cell cell) => map.Blocks(cell) ? null : 1;
        public bool CanStop(Footprint space) => true;
        public bool CanPassCorner(Cell cell) => !map.Blocks(cell);
    }

    // ───────────── Placing ─────────────

    /// <summary>
    /// The player character at the map's start; a foe at the distance asked for (next to them, about 30 or 60 feet), in sight when
    /// possible, near the foes already there.
    /// </summary>
    public void Place(Combatant c, CombatRange range)
    {
        if (c.IsHero)
        {
            _at[c] = map.Start;
            Settle(c);
            return;
        }
        int wanted = range switch { CombatRange.Melee => 1, CombatRange.Near => 6, _ => 12 };
        var party = fight.PartySide.Where(_at.ContainsKey).ToList();
        var foes = fight.Placed.Where(o => o != c && _at.ContainsKey(o)).ToList();
        int side = Side(c);
        // Where a creature of its size can come from, so that nobody starts walled in.
        var start = Nearest(c, map.Start) ?? map.Start;
        var ground = GridPaths.Flood(map, start, new Walker(this, c, ignoreCreatures: true));
        var spots = map.Cells().Where(cell => Free(c, cell) && ground.Cells.ContainsKey(cell)).ToList();
        // Where the map puts them; one the party walked into (in melee) is next to it all the same.
        if (map.FoeZone.Count > 0 && range != CombatRange.Melee && spots.Where(map.FoeZone.Contains).ToList() is { Count: > 0 } zone)
            spots = zone;
        if (spots.Count == 0)
            spots = [.. map.Cells().Where(cell => Free(c, cell))];
        if (spots.Count == 0)
        {
            _at[c] = map.Start;
            return;
        }
        double Score(Cell cell)
        {
            var space = new Footprint(cell, side);
            int nearest = party.Min(p => space.Distance(Space(p)));
            bool seen = party.Any(p => Sees(space, Space(p)));
            double gap = foes.Count == 0 ? 0 : foes.Min(f => space.Distance(Space(f)));
            // Two foes side by side rather than in a heap.
            return 4 * Math.Abs(nearest - wanted) + (seen ? 0 : 6) + Math.Abs(gap - 2);
        }
        var scored = spots.Select(cell => (Cell: cell, Score: Score(cell))).ToList();
        double best = scored.Min(s => s.Score);
        var good = scored.Where(s => s.Score <= best + 1).Select(s => s.Cell).ToList();
        _at[c] = good[fight.Roll(1, good.Count) - 1];
    }

    public void PlaceWith(Combatant c, Combatant other)
    {
        var cell = At(other);
        if (c.MountId == other.Id || other.MountId == c.Id || Bearer(c) == other)
        {
            _at[c] = cell;
            // The space is the mount's now: it may need more room.
            if (Bearer(c) != other && (Side(other) > 1 || Side(c) > 1))
                Settle(other.MountId == c.Id ? other : c);
            return;
        }
        // The party gathers on the squares the map gives it, while the fight is set up.
        _at[c] = (fight.Order.Count == 0 && c.OnPartySide && map.PartyZone.Count > 0 ? Nearest(c, cell, map.PartyZone) : null) ?? Nearest(c, cell) ?? cell;
    }

    // ───────────── Distances and sight ─────────────

    public int Distance(Combatant a, Combatant b) => a == b ? 0 : Math.Max(Feet, Feet * Space(a).Distance(Space(b)));

    public LocalizedText Describe(Combatant a, Combatant b)
    {
        int feet = Distance(a, b);
        return LocalizedText.Create(l => (feet <= Fight.Reach ? l.Pick("au contact", "in melee") : l.Pick($"à {RulesText.Distance(feet, l)}", RulesText.Distance(feet, l)))
            + (Height(b) is > 0 and var up ? l.Pick($", {RulesText.Distance(up * Feet, l)} au-dessus du sol", $", {RulesText.Distance(up * Feet, l)} up") : "")
            + (Sees(a, b) ? "" : l.Pick(", hors de vue", ", out of sight")));
    }

    /// <summary>Within 10 feet of each other: who counts as the same group (an area with a shape asks <see cref="Fight"/>'s FightAreas instead).</summary>
    public bool Together(Combatant origin, Combatant a, Combatant b) => Distance(a, b) <= 10 && Sees(a, b);

    /// <summary>Whether nothing opaque stands between two creatures, whatever the light.</summary>
    public bool Sees(Combatant a, Combatant b) => a == b || Sees(Space(a), Space(b));

    public bool Sees(Footprint a, Footprint b)
    {
        foreach (var from in a.Cells())
            foreach (var to in b.Cells())
                if (Sees(from, to))
                    return true;
        return false;
    }

    // What is seen from where is worked out once, until the ground changes.
    private bool Sees(Cell a, Cell b)
    {
        var key = (a.Y, a.X).CompareTo((b.Y, b.X)) <= 0 ? (a, b) : (b, a);
        return _sight.TryGetValue(key, out bool seen) ? seen : _sight[key] = GridSight.Visible(map, a, b);
    }

    /// <summary>The cover walls, obstacles and other creatures give <paramref name="target"/> against <paramref name="attacker"/>.</summary>
    public FightCover Cover(Combatant attacker, Combatant target)
    {
        var from = Space(attacker);
        var to = Space(target);
        // From well above or below, nobody stands in the way.
        var between = from.Rise(to) >= OverObstacles ? [] : Others(attacker).Where(o => o != target && !o.IsDown && o.MountId != target.Id && target.MountId != o.Id).Select(Space).ToList();
        return GridSight.Cover(map, from, to, cell => between.Any(s => s.Contains(cell))) switch
        {
            GridCover.Half => FightCover.Half,
            GridCover.ThreeQuarters => FightCover.ThreeQuarters,
            GridCover.Total => FightCover.Total,
            _ => FightCover.None,
        };
    }

    // ───────────── Moves ─────────────

    /// <summary>The SRD's rules of movement for one creature, everyone where they stand now.</summary>
    private sealed class Walker : IGridMover
    {
        private readonly TacticalMap _map;
        private readonly Dictionary<Cell, (bool Stops, bool Slows)> _taken = [];
        private readonly HashSet<Cell> _held = [];
        private readonly HashSet<Cell> _slippery;
        private readonly bool _flies, _swims;
        private readonly int _height;

        public Walker(GridField field, Combatant c, bool ignoreCreatures = false)
        {
            _map = field.Map;
            Side = field.Side(c);
            _height = field.Height(c);
            var fight = field.Owner;
            var creature = fight.CreatureOf(fight.MountOf(c) ?? c);
            _flies = creature.FlySpeed > 0 || c.DragonWingsActive;
            _swims = creature.SwimSpeed > 0;
            _slippery = _flies ? [] : [.. fight.LingeringAreas.Where(a => a.Condition is not null).SelectMany(a => a.Squares ?? []).Select(Parse)];
            if (ignoreCreatures)
                return;
            foreach (var other in field.Others(c))
            {
                // Flown over, or under.
                if (!field.Space(other).Level(new(default, Side, _height)))
                    continue;
                var size = fight.SizeOf(other);
                bool ally = other.OnPartySide == c.OnPartySide;
                bool passes = ally || other.Incapacitated || size == Size.Tiny || Math.Abs((int)size - (int)fight.SizeOf(c)) >= 2;
                foreach (var cell in field.Space(other).Cells())
                {
                    _held.Add(cell);
                    var known = _taken.GetValueOrDefault(cell);
                    _taken[cell] = (known.Stops || !passes, known.Slows || (!ally && size != Size.Tiny));
                }
            }
        }

        private static Cell Parse(string text) => Cell.TryParse(text, out var cell) ? cell : default;

        public int Side { get; }

        /// <summary>As if every door were open: which one is on the way.</summary>
        public bool Doors { get; init; }

        private bool Opens(Cell cell) => Doors && TacticalMap.IsDoor(_map[cell]);

        public int? Cost(Cell cell)
        {
            var taken = _taken.GetValueOrDefault(cell);
            var terrain = _map[cell];
            if (taken.Stops || !CanPassCorner(cell))
                return null;
            bool hard = !_flies && (terrain == Terrain.Difficult || terrain == Terrain.Water && !_swims);
            return hard || taken.Slows || _slippery.Contains(cell) ? 2 * Feet : Feet;
        }

        // Whoever flies goes over what does not reach the ceiling, and does not stop on it.
        public bool CanPassCorner(Cell cell) => Opens(cell) || (_flies ? !_map.Opaque(cell) : !_map.Blocks(cell));

        public bool CanStop(Footprint space) => space.Cells().All(cell => (Opens(cell) || (_height >= OverObstacles ? !_map.Opaque(cell) : !_map.Blocks(cell))) && !_held.Contains(cell));
    }

    private Fight Owner => fight;

    /// <summary>Every square <paramref name="c"/> can get to for this much movement, with the way there.</summary>
    public ReachMap Reach(Combatant c, int feet = int.MaxValue) => GridPaths.Flood(map, At(c), new Walker(this, c), feet);

    /// <summary>
    /// The way of <paramref name="mover"/> into melee with <paramref name="target"/>, or as near as it can get; empty when it is there, or
    /// when no square would bring it nearer.
    /// </summary>
    public (ReachMap Reach, IReadOnlyList<Cell> Path) Way(Combatant mover, Combatant target)
    {
        var reach = Reach(mover);
        int side = Side(mover);
        var goal = Space(target);
        int now = Space(mover).Distance(goal);
        if (now <= 1)
            return (reach, []);
        var best = reach.Cells.Where(x => x.Value.CanStop)
            .Select(x => (Cell: x.Key, x.Value.Cost, Distance: Math.Max(1, SpaceAt(mover, x.Key).Distance(goal))))
            .OrderBy(x => x.Distance).ThenBy(x => x.Cost).ThenBy(x => x.Cell.Y).ThenBy(x => x.Cell.X).First();
        return (reach, best.Distance >= now ? [] : reach.PathTo(best.Cell));
    }

    public IEnumerable<FieldStep> Toward(Combatant mover, Combatant target)
    {
        var (reach, path) = Way(mover, target);
        int side = Side(mover), paid = 0;
        foreach (var cell in path)
        {
            var reached = reach.Cells[cell];
            // A step ends where one may stand: an ally's space is crossed with the next one.
            if (!reached.CanStop)
                continue;
            yield return new(reached.Cost - paid, Math.Max(Feet, Feet * SpaceAt(mover, cell).Distance(Space(target))));
            paid = reached.Cost;
        }
    }

    /// <summary>The square of <paramref name="reach"/> farthest from all of them, the nearest to walk to among equals.</summary>
    public Cell? Farthest(Combatant mover, IReadOnlyCollection<Combatant> others, ReachMap reach)
    {
        if (others.Count == 0)
            return null;
        int side = Side(mover);
        int From(Cell cell) => others.Min(o => SpaceAt(mover, cell).Distance(Space(o)));
        var best = reach.Cells.Where(x => x.Value.CanStop).OrderByDescending(x => From(x.Key)).ThenBy(x => x.Value.Cost)
            .ThenBy(x => x.Key.Y).ThenBy(x => x.Key.X).Select(x => x.Key).First();
        return From(best) > From(At(mover)) ? best : null;
    }

    public FieldStep? Away(Combatant mover, IReadOnlyCollection<Combatant> others)
    {
        var reach = Reach(mover, mover.MovementLeft);
        return Farthest(mover, others, reach) is { } cell
            ? new(reach.Cells[cell].Cost, Feet * others.Min(o => SpaceAt(mover, cell).Distance(Space(o))))
            : null;
    }

    public IReadOnlyList<Combatant> LeftBehind(Combatant mover, Combatant target, IEnumerable<Combatant> others) =>
        throw new NotSupportedException("On a grid, who is left behind is asked square by square (Fight.Walk).");

    /// <summary>Pulled along the way there, 25 feet at most.</summary>
    public void StepToward(Combatant mover, Combatant target)
    {
        var (reach, path) = Way(mover, target);
        if (path.Take(5).Where(cell => reach.Cells[cell].CanStop).Select(cell => (Cell?)cell).LastOrDefault() is { } cell)
            Put(mover, cell);
    }

    public void StepAway(Combatant mover, IReadOnlyCollection<Combatant> others)
    {
        if (Farthest(mover, others, Reach(mover, Math.Max(0, mover.MovementLeft))) is { } cell)
            Put(mover, cell);
    }

    /// <summary>In a straight line away, square by square, until something stops it or it goes over the edge of a pit.</summary>
    public void Push(Combatant from, Combatant target, int feet)
    {
        var origin = Space(from);
        int side = Side(target);
        double ox = origin.Anchor.X + origin.Side / 2.0, oy = origin.Anchor.Y + origin.Side / 2.0;
        var start = Space(target);
        double wx = start.Anchor.X + side / 2.0 - ox, wy = start.Anchor.Y + side / 2.0 - oy, length = Math.Max(1e-9, Math.Sqrt(wx * wx + wy * wy));
        // A pit closer to the line than the ground beside it.
        Cell? Drop(Cell at, Cell? ground)
        {
            double Off(Cell cell) => Math.Abs((cell.X + side / 2.0 - ox) * wy - (cell.Y + side / 2.0 - oy) * wx) / length;
            return SquareTopology.Instance.Neighbors(at).Where(n => map[n.Cell] == Terrain.Pit && origin.Distance(new(n.Cell, 1)) > origin.Distance(new(at, 1)) && (ground is not { } g || Off(n.Cell) <= Off(g) + 1e-9))
                .Select(n => (Cell?)n.Cell).FirstOrDefault();
        }
        for (int i = 0; i < feet / Feet; i++)
        {
            var at = At(target);
            int now = origin.Distance(new(at, side));
            var next = SquareTopology.Instance.Neighbors(at)
                .Where(n => origin.Distance(new(n.Cell, side)) > now && Free(target, n.Cell) && n.Corners.All(corner => Fits(new(corner, side))))
                // The square that stays closest to the line of the push.
                .OrderBy(n => Math.Abs((n.Cell.X + side / 2.0 - ox) * wy - (n.Cell.Y + side / 2.0 - oy) * wx) / length)
                .Select(n => (Cell?)n.Cell).FirstOrDefault();
            if (side == 1 && !fight.Airborne(target) && Drop(at, next) is not null)
            {
                fight.FallIn(target, from);
                return;
            }
            if (next is not { } cell)
                return;
            Put(target, cell);
        }
    }

    /// <summary>Whether a creature stands at the edge of the map where it opens, or right beside: from there one leaves the fight.</summary>
    public bool AtExit(Combatant c) => AtExit(new Footprint(At(c), Side(c)));

    public bool AtExit(Footprint space) =>
        new Footprint(space.Anchor.Offset(-1, -1), space.Side + 2).Cells().Any(cell => map.OnEdge(cell) && !map.Blocks(cell));

    /// <summary>The squares within <paramref name="squares"/> of a creature, walls left out: an area laid around it.</summary>
    public IReadOnlyList<string> Around(Combatant c, int squares) =>
        [.. map.Cells().Where(cell => !map.Opaque(cell) && Space(c).Distance(new(cell, 1)) <= squares && Sees(Space(c), new(cell, 1))).Select(cell => cell.ToString())];
}
