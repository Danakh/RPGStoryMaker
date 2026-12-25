namespace Rpg.Tactics;

/// <summary>The shape of an area on the ground. A cylinder is a sphere seen from above.</summary>
public enum AreaShape
{
    /// <summary>Around a square: its size is the radius.</summary>
    Sphere,
    /// <summary>From a creature, as wide at each point as that point is far from it: its size is the length.</summary>
    Cone,
    /// <summary>A block of squares centered on the one aimed at, or set against the creature it comes from.</summary>
    Cube,
    /// <summary>From a creature: its size is the length, one square wide unless told otherwise.</summary>
    Line,
    /// <summary>Around a creature's whole space: its size is the distance from it.</summary>
    Emanation,
    /// <summary>A straight wall centered on the square aimed at, across the way from the creature that raises it: its size is the length.</summary>
    Wall,
}

/// <param name="Size">Radius, length, side or distance, in squares.</param>
/// <param name="FromSelf">A cube set against the creature it comes from.</param>
public readonly record struct GridArea(AreaShape Shape, int Size, int Width = 1, bool FromSelf = false);

/// <summary>Which squares an area covers. A square is covered when its center is; nothing goes through a wall.</summary>
public static class GridAreas
{
    /// <param name="origin">The space of the creature it comes from.</param>
    /// <param name="aim">The square aimed at: the center, or the direction from the creature.</param>
    public static IReadOnlySet<Cell> Squares(TacticalMap map, GridArea area, Footprint origin, Cell aim)
    {
        var covers = Template(map, area, origin, aim);
        return map.Cells().Where(covers).ToHashSet();
    }

    /// <summary>
    /// Whether each square asked for is covered: what tells who is caught without drawing the whole area, when many places to lay
    /// it are compared.
    /// </summary>
    public static Func<Cell, bool> Template(TacticalMap map, GridArea area, Footprint origin, Cell aim)
    {
        double ox = origin.Anchor.X + origin.Side / 2.0, oy = origin.Anchor.Y + origin.Side / 2.0;
        double dx = aim.X + 0.5 - ox, dy = aim.Y + 0.5 - oy, length = Math.Sqrt(dx * dx + dy * dy);
        (double X, double Y) way = length < 1e-9 ? (1, 0) : (dx / length, dy / length);
        // Cones and lines start from the edge of the creature's space, on the side aimed at.
        double edge = origin.Side / 2.0 / Math.Max(Math.Abs(way.X), Math.Abs(way.Y));
        var block = Block(area, origin, aim, way);
        var source = area.Shape is AreaShape.Sphere or AreaShape.Wall || area is { Shape: AreaShape.Cube, FromSelf: false } ? new Footprint(aim, 1) : origin;

        // The geometry first: sight costs more.
        return cell => map.Contains(cell) && !map.Opaque(cell) && Covers(cell) && GridSight.Visible(map, source, new Footprint(cell, 1));

        bool Covers(Cell cell)
        {
            double px = cell.X + 0.5 - ox, py = cell.Y + 0.5 - oy, sx = cell.X - aim.X, sy = cell.Y - aim.Y;
            switch (area.Shape)
            {
                case AreaShape.Sphere:
                    return Math.Sqrt(sx * sx + sy * sy) <= area.Size + 0.25;
                case AreaShape.Emanation:
                    return origin.Distance(new Footprint(cell, 1)) <= area.Size;
                case AreaShape.Cube:
                    return block.Contains(cell);
                case AreaShape.Wall:
                    return Math.Abs(sx * way.Y - sy * way.X) <= area.Size / 2.0 + 1e-9 && Math.Abs(sx * way.X + sy * way.Y) <= area.Width / 2.0 + 1e-9;
                default:
                    double along = px * way.X + py * way.Y - edge, aside = Math.Abs(px * way.Y - py * way.X);
                    if (origin.Contains(cell) || along <= 0 || along > area.Size + 1e-9)
                        return false;
                    return area.Shape == AreaShape.Cone ? aside <= along / 2 + 0.25 : aside <= area.Width / 2.0 + 1e-9;
            }
        }
    }

    private static Footprint Block(GridArea area, Footprint origin, Cell aim, (double X, double Y) way)
    {
        if (!area.FromSelf)
            return new(aim.Offset(-(area.Size - 1) / 2, -(area.Size - 1) / 2), area.Size);
        // Against the side (or the corner) of the creature's space that faces the square aimed at.
        int sx = Math.Abs(way.X) < 0.38 ? 0 : Math.Sign(way.X), sy = Math.Abs(way.Y) < 0.38 ? 0 : Math.Sign(way.Y);
        int Start(int at, int side) => side switch { 0 => at + (origin.Side - area.Size) / 2, > 0 => at + origin.Side, _ => at - area.Size };
        return new(new Cell(Start(origin.Anchor.X, sx), Start(origin.Anchor.Y, sy)), area.Size);
    }
}
