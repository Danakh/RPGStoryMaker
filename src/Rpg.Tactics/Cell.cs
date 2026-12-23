using System.Globalization;

namespace Rpg.Tactics;

/// <summary>
/// A square of a map: <see cref="X"/> from the left, <see cref="Y"/> from the top, from 0. Written like a chessboard's, column
/// letters then row number from 1: "a1" is the top left corner, "aa1" follows "z1".
/// </summary>
public readonly record struct Cell(int X, int Y)
{
    public Cell Offset(int dx, int dy) => new(X + dx, Y + dy);

    /// <summary>"e5".</summary>
    public override string ToString() => Column(X) + (Y + 1).ToString(CultureInfo.InvariantCulture);

    /// <summary>The letters of a column: a…z, aa, ab…</summary>
    public static string Column(int x) => x < 0 ? "?" : x < 26 ? ((char)('a' + x)).ToString() : Column(x / 26 - 1) + (char)('a' + x % 26);

    public static bool TryParse(string? text, out Cell cell)
    {
        cell = default;
        var key = (text ?? "").Trim().ToLowerInvariant();
        int letters = key.TakeWhile(c => c is >= 'a' and <= 'z').Count();
        if (letters is 0 or > 2 || !int.TryParse(key.AsSpan(letters), NumberStyles.None, CultureInfo.InvariantCulture, out int row) || row is < 1 or > 999)
            return false;
        int x = key[..letters].Aggregate(0, (n, c) => n * 26 + (c - 'a' + 1)) - 1;
        cell = new(x, row - 1);
        return true;
    }
}
