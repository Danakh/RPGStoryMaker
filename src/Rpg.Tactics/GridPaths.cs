namespace Rpg.Tactics;

/// <summary>How squares touch each other. Square cells today; a map in hexes would bring its own.</summary>
public interface IGridTopology
{
    /// <summary>The number of steps between two cells, nothing standing in the way.</summary>
    int Distance(Cell a, Cell b);

    /// <summary>The cells one step away, with those whose corner the step passes (empty: a straight step).</summary>
    IEnumerable<(Cell Cell, IReadOnlyList<Cell> Corners)> Neighbors(Cell cell);
}

/// <summary>Squares, a diagonal costing one like any other step. Straight steps come first: at equal cost, paths prefer them.</summary>
public sealed class SquareTopology : IGridTopology
{
    public static SquareTopology Instance { get; } = new();

    public int Distance(Cell a, Cell b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private static readonly (int X, int Y)[] Steps = [(0, -1), (1, 0), (0, 1), (-1, 0), (1, -1), (1, 1), (-1, 1), (-1, -1)];

    public IEnumerable<(Cell Cell, IReadOnlyList<Cell> Corners)> Neighbors(Cell c)
    {
        foreach (var (dx, dy) in Steps)
            yield return (c.Offset(dx, dy), dx == 0 || dy == 0 ? [] : [c.Offset(dx, 0), c.Offset(0, dy)]);
    }
}

/// <summary>
/// The square space of a creature: its top left square and its side. A creature is moved, placed and measured by its top left
/// square (its anchor), and is as tall as it is wide.
/// </summary>
/// <param name="Height">How high above the ground its feet are, in squares.</param>
public readonly record struct Footprint(Cell Anchor, int Side, int Height = 0)
{
    public IEnumerable<Cell> Cells()
    {
        for (int y = 0; y < Side; y++)
            for (int x = 0; x < Side; x++)
                yield return Anchor.Offset(x, y);
    }

    public bool Contains(Cell cell) => cell.X >= Anchor.X && cell.Y >= Anchor.Y && cell.X < Anchor.X + Side && cell.Y < Anchor.Y + Side;

    public bool Overlaps(Footprint other) =>
        Anchor.X < other.Anchor.X + other.Side && other.Anchor.X < Anchor.X + Side && Anchor.Y < other.Anchor.Y + other.Side && other.Anchor.Y < Anchor.Y + Side
        && Level(other);

    /// <summary>Whether both are partly at the same height.</summary>
    public bool Level(Footprint other) => Height < other.Height + other.Side && other.Height < Height + Side;

    /// <summary>The squares between their heights, counted like <see cref="Distance"/>.</summary>
    public int Rise(Footprint other) => Math.Max(0, Math.Max(other.Height - (Height + Side - 1), Height - (other.Height + other.Side - 1)));

    /// <summary>Squares from one space to the other, counted from a square next to the first into the second: 1 when they touch, 0 when they overlap. Up counts like along.</summary>
    public int Distance(Footprint other)
    {
        int dx = Math.Max(0, Math.Max(other.Anchor.X - (Anchor.X + Side - 1), Anchor.X - (other.Anchor.X + other.Side - 1)));
        int dy = Math.Max(0, Math.Max(other.Anchor.Y - (Anchor.Y + Side - 1), Anchor.Y - (other.Anchor.Y + other.Side - 1)));
        return Math.Max(Math.Max(dx, dy), Rise(other));
    }
}

/// <summary>Who walks, as the rule system sees it.</summary>
public interface IGridMover
{
    /// <summary>The side of its space, in squares.</summary>
    int Side { get; }

    /// <summary>What entering this square costs (in the rule system's own unit); null when it may not be entered. The mover's space may hold several squares: the dearest counts.</summary>
    int? Cost(Cell cell);

    /// <summary>Whether the mover may end its move with its space here (false: through an ally's space only).</summary>
    bool CanStop(Footprint space);

    /// <summary>Whether a diagonal step may pass this square's corner.</summary>
    bool CanPassCorner(Cell cell);
}

/// <summary>A square a mover can get to: the whole cost from the start, and the square it comes from (null: the start).</summary>
public readonly record struct Reached(int Cost, Cell? From, bool CanStop);

/// <summary>Everywhere a mover can get to from where it stands, at the least cost.</summary>
public sealed class ReachMap(Cell start, IReadOnlyDictionary<Cell, Reached> cells)
{
    public Cell Start { get; } = start;
    public IReadOnlyDictionary<Cell, Reached> Cells { get; } = cells;

    /// <summary>The squares walked to get there, the start left out; empty for the start or a square out of reach.</summary>
    public IReadOnlyList<Cell> PathTo(Cell cell)
    {
        var path = new List<Cell>();
        while (Cells.TryGetValue(cell, out var reached) && reached.From is { } from)
        {
            path.Add(cell);
            cell = from;
        }
        path.Reverse();
        return path;
    }
}

/// <summary>Paths on a map: one flood from the mover gives every square it can reach and the way to each.</summary>
public static class GridPaths
{
    /// <summary>Every square <paramref name="mover"/> reaches from <paramref name="start"/> for at most <paramref name="budget"/>. The same call always gives the same paths.</summary>
    public static ReachMap Flood(TacticalMap map, Cell start, IGridMover mover, int budget = int.MaxValue, IGridTopology? topology = null)
    {
        topology ??= SquareTopology.Instance;
        // Asked many times a turn: arrays over the map, and each square's way in looked at once.
        int width = map.Width, squares = width * map.Height;
        const int Unknown = -2, Closed = -1;
        var enter = new int[squares];
        Array.Fill(enter, Unknown);
        var found = new Reached[squares];
        var known = new bool[squares];
        var done = new bool[squares];
        var order = new List<Cell>();
        var queue = new PriorityQueue<Cell, (int Cost, int Order)>();
        int Index(Cell cell) => cell.Y * width + cell.X;
        int rank = 0;
        if (!map.Contains(start))
            return new ReachMap(start, new Dictionary<Cell, Reached> { [start] = new(0, null, true) });
        found[Index(start)] = new(0, null, true);
        known[Index(start)] = true;
        order.Add(start);
        queue.Enqueue(start, (0, rank++));
        while (queue.TryDequeue(out var cell, out _))
        {
            int at = Index(cell);
            if (done[at])
                continue;
            done[at] = true;
            int cost = found[at].Cost;
            foreach (var (next, corners) in topology.Neighbors(cell))
            {
                if (!map.Contains(next))
                    continue;
                int to = Index(next);
                if (done[to])
                    continue;
                if (enter[to] == Unknown)
                    enter[to] = Enter(map, mover, next) ?? Closed;
                int total = cost + enter[to];
                if (enter[to] == Closed || total > budget || known[to] && found[to].Cost <= total || !CornersFree(mover, corners))
                    continue;
                if (!known[to])
                    order.Add(next);
                known[to] = true;
                found[to] = new(total, cell, mover.CanStop(new Footprint(next, mover.Side)));
                queue.Enqueue(next, (total, rank++));
            }
        }
        var cells = new Dictionary<Cell, Reached>(order.Count);
        foreach (var cell in order)
            cells[cell] = found[Index(cell)];
        return new ReachMap(start, cells);
    }

    private static int? Enter(TacticalMap map, IGridMover mover, Cell anchor)
    {
        int cost = 0;
        for (int y = 0; y < mover.Side; y++)
            for (int x = 0; x < mover.Side; x++)
            {
                var cell = anchor.Offset(x, y);
                if (!map.Contains(cell) || mover.Cost(cell) is not { } one)
                    return null;
                cost = Math.Max(cost, one);
            }
        return cost;
    }

    // A diagonal step sweeps the two spaces beside it: neither may hold something that fills it.
    private static bool CornersFree(IGridMover mover, IReadOnlyList<Cell> corners)
    {
        foreach (var corner in corners)
            for (int y = 0; y < mover.Side; y++)
                for (int x = 0; x < mover.Side; x++)
                    if (!mover.CanPassCorner(corner.Offset(x, y)))
                        return false;
        return true;
    }
}
