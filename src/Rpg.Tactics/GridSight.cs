namespace Rpg.Tactics;

/// <summary>How much of a target what stands in between hides.</summary>
public enum GridCover
{
    None,
    Half,
    ThreeQuarters,
    /// <summary>Not a line gets through.</summary>
    Total,
}

/// <summary>
/// Sight on a map, by lines from the corners of one square to the corners of another. The corners are taken slightly inside their
/// square, so that a line never runs along the edge between two walls, while it still slips between two corners that touch.
/// </summary>
public static class GridSight
{
    private const double Inset = 0.1, Slack = 1e-6;

    private static readonly (double X, double Y)[] Corners = [(Inset, Inset), (1 - Inset, Inset), (Inset, 1 - Inset), (1 - Inset, 1 - Inset)];

    /// <summary>Whether something can be seen of one space from the other: the same both ways.</summary>
    public static bool Visible(TacticalMap map, Footprint from, Footprint to)
    {
        foreach (var a in from.Cells())
            foreach (var b in to.Cells())
                if (Visible(map, a, b))
                    return true;
        return false;
    }

    public static bool Visible(TacticalMap map, Cell from, Cell to)
    {
        if (from == to)
            return true;
        foreach (var a in Corners)
            foreach (var b in Corners)
                if (!Crosses(from, a, to, b, map.Opaque))
                    return true;
        return false;
    }

    /// <summary>
    /// What hides <paramref name="to"/> from <paramref name="from"/>: the attacker takes the corner that serves them best, and what counts is
    /// how many of the four corners of the target's square no line reaches — one or two: half, three: three-quarters. What is seen over
    /// (an obstacle, a creature) never hides more than half. A larger space is aimed at where it shows most.
    /// </summary>
    /// <param name="occupied">Squares held by creatures in the way (neither the attacker's nor the target's).</param>
    public static GridCover Cover(TacticalMap map, Footprint from, Footprint to, Func<Cell, bool> occupied)
    {
        var best = GridCover.Total;
        foreach (var a in from.Cells())
            foreach (var b in to.Cells())
                foreach (var eye in Corners)
                {
                    int walls = 0, low = 0;
                    foreach (var corner in Corners)
                        if (Crosses(a, eye, b, corner, map.Opaque))
                            walls++;
                        else if (Crosses(a, eye, b, corner, c => !from.Contains(c) && !to.Contains(c) && (map[c] == Terrain.Obstacle || occupied(c))))
                            low++;
                    var cover = walls == 4 ? GridCover.Total : walls == 3 ? GridCover.ThreeQuarters : walls + low > 0 ? GridCover.Half : GridCover.None;
                    if (cover < best)
                        best = cover;
                    if (best == GridCover.None)
                        return best;
                }
        return best;
    }

    /// <summary>Whether the line from a point of a square to a point of another goes through a square that stops it (the two ends left out).</summary>
    private static bool Crosses(Cell from, (double X, double Y) a, Cell to, (double X, double Y) b, Func<Cell, bool> stops)
    {
        double x0 = from.X + a.X, y0 = from.Y + a.Y, x1 = to.X + b.X, y1 = to.Y + b.Y;
        // Column by column, only the squares the line goes by: sight is asked thousands of times a turn.
        double slope = Math.Abs(x1 - x0) < 1e-12 ? 0 : (y1 - y0) / (x1 - x0);
        for (int x = Math.Min(from.X, to.X); x <= Math.Max(from.X, to.X); x++)
        {
            double low = y0, high = y1;
            if (slope != 0 || from.X != to.X)
            {
                low = y0 + slope * (Math.Clamp(x, Math.Min(x0, x1), Math.Max(x0, x1)) - x0);
                high = y0 + slope * (Math.Clamp(x + 1, Math.Min(x0, x1), Math.Max(x0, x1)) - x0);
            }
            for (int y = (int)Math.Floor(Math.Min(low, high)); y <= (int)Math.Floor(Math.Max(low, high)); y++)
            {
                var cell = new Cell(x, y);
                if (cell != from && cell != to && Passes(x0, y0, x1, y1, x, y) && stops(cell))
                    return true;
            }
        }
        return false;
    }

    /// <summary>Whether a segment goes through the inside of a square (touching its edge or corner does not count).</summary>
    private static bool Passes(double x0, double y0, double x1, double y1, int x, int y)
    {
        double enter = 0, leave = 1;
        return Clip(x0, x1 - x0, x + Slack, x + 1 - Slack, ref enter, ref leave)
            && Clip(y0, y1 - y0, y + Slack, y + 1 - Slack, ref enter, ref leave)
            && enter < leave;
    }

    private static bool Clip(double start, double delta, double low, double high, ref double enter, ref double leave)
    {
        if (Math.Abs(delta) < 1e-12)
            return start > low && start < high;
        double a = (low - start) / delta, b = (high - start) / delta;
        enter = Math.Max(enter, Math.Min(a, b));
        leave = Math.Min(leave, Math.Max(a, b));
        return enter < leave;
    }
}
