namespace Rpg.Tactics;

/// <summary>Squares written by hand: "e5", a rectangle "c3:e5", or several of them separated by commas ("c3:e5, g2").</summary>
public static class CellRange
{
    /// <summary>The squares, each once, in the order written; null when the text cannot be read.</summary>
    public static IReadOnlyList<Cell>? Parse(string? text)
    {
        var cells = new List<Cell>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.TrimEntries))
        {
            var ends = part.Split(':', StringSplitOptions.TrimEntries);
            if (ends.Length > 2 || !Cell.TryParse(ends[0], out var from) || !Cell.TryParse(ends[^1], out var to))
                return null;
            // A rectangle no map could hold is a typing error, not thousands of squares.
            if (Math.Abs(from.X - to.X) >= TacticalMap.MaxSide || Math.Abs(from.Y - to.Y) >= TacticalMap.MaxSide)
                return null;
            for (int y = Math.Min(from.Y, to.Y); y <= Math.Max(from.Y, to.Y); y++)
                for (int x = Math.Min(from.X, to.X); x <= Math.Max(from.X, to.X); x++)
                    cells.Add(new(x, y));
        }
        return [.. cells.Distinct()];
    }
}
