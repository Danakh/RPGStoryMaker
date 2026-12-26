using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.Tactics;

/// <summary>What fills a square.</summary>
public enum Terrain
{
    Open,
    /// <summary>Undergrowth, rubble, a slope: crossed at a higher cost.</summary>
    Difficult,
    /// <summary>Water deep enough to swim or wade in.</summary>
    Water,
    /// <summary>A boulder, a table, a tree trunk: nobody walks through it, but it is seen over; it hides part of who stands behind.</summary>
    Obstacle,
    /// <summary>Rock, masonry: neither crossed nor seen through.</summary>
    Wall,
    /// <summary>A closed door: a wall until it is opened.</summary>
    ClosedDoor,
    OpenDoor,
    /// <summary>A door that has to be broken down.</summary>
    LockedDoor,
    /// <summary>A drop: nobody walks into it, but it is seen over; whoever is pushed into it falls.</summary>
    Pit,
}

/// <summary>A light set on the map (a fire, a torch on a wall): how far it shines brightly, then dimly, in squares.</summary>
public sealed record MapLight(Cell Cell, int Bright, int Dim);

/// <summary>Something the place is known by (the altar, the well) and the squares it fills; its name comes with its article.</summary>
public sealed record MapFeature(LocalizedText Name, IReadOnlyList<Cell> Cells);

/// <summary>
/// The ground of a fight, in squares. Knows nothing of any rule system: what a square costs, who may pass and how large a creature
/// is are given to the algorithms (<see cref="GridPaths"/>). Never changes (a door opened gives another map, <see cref="With"/>); saved as rows of characters (<see cref="Rows"/>).
/// </summary>
public sealed record TacticalMap
{
    /// <summary>The largest side of a map, in squares.</summary>
    public const int MaxSide = 30;

    /// <summary>The characters of <see cref="Rows"/>.</summary>
    public const string Legend = ".,~o#+/=v";

    /// <summary>The kind of place drawn (<see cref="MapThemes"/>), for the interfaces' colors.</summary>
    public required string Theme { get; init; }

    /// <summary>
    /// One string per row, one character per square: "." open, "," difficult, "~" water, "o" obstacle, "#" wall, "+" closed door,
    /// "/" open door, "=" locked door, "v" pit.
    /// </summary>
    public required IReadOnlyList<string> Rows
    {
        get;
        init
        {
            field = value;
            _terrain = [.. value.Select(row => row.Select(c => (Terrain)Legend.IndexOf(c)).ToArray())];
        }
    }

    // Read once: sight and paths ask for a square thousands of times a turn.
    private readonly Terrain[][] _terrain = [];

    /// <summary>Where the party starts: the others are placed from there.</summary>
    public required Cell Start { get; init; }

    public IReadOnlyList<MapLight> Lights { get; init; } = [];

    /// <summary>The squares the party starts on, when the map says it; empty: around <see cref="Start"/>.</summary>
    public IReadOnlyList<Cell> PartyZone { get; init; } = [];

    /// <summary>The squares the foes start on, when the map says it; empty: anywhere.</summary>
    public IReadOnlyList<Cell> FoeZone { get; init; } = [];

    public IReadOnlyList<MapFeature> Features { get; init; } = [];

    /// <summary>How deep its pits are, in feet.</summary>
    public int PitFeet { get; init; } = 10;

    /// <summary>How high its ceiling is, in feet; 0 under the open sky.</summary>
    public int CeilingFeet { get; init; }

    [JsonIgnore] public int Width => Rows.Count == 0 ? 0 : Rows[0].Length;
    [JsonIgnore] public int Height => Rows.Count;

    /// <summary>The terrain of a square; outside the map, a wall.</summary>
    [JsonIgnore]
    public Terrain this[Cell cell] => Contains(cell) ? _terrain[cell.Y][cell.X] : Terrain.Wall;

    public bool Contains(Cell cell) => cell.X >= 0 && cell.Y >= 0 && cell.Y < Height && cell.X < Width;

    public bool OnEdge(Cell cell) => Contains(cell) && (cell.X == 0 || cell.Y == 0 || cell.X == Width - 1 || cell.Y == Height - 1);

    /// <summary>Nobody enters it, whoever they are.</summary>
    public bool Blocks(Cell cell) => this[cell] is Terrain.Wall or Terrain.ClosedDoor or Terrain.LockedDoor or Terrain.Obstacle or Terrain.Pit;

    /// <summary>Nothing is seen through it.</summary>
    public bool Opaque(Cell cell) => this[cell] is Terrain.Wall or Terrain.ClosedDoor or Terrain.LockedDoor;

    public static bool IsDoor(Terrain terrain) => terrain is Terrain.ClosedDoor or Terrain.OpenDoor or Terrain.LockedDoor;

    /// <summary>The map with some of its squares changed.</summary>
    public TacticalMap With(IReadOnlyCollection<Cell> cells, Terrain terrain) => this with
    {
        Rows = [.. Rows.Select((row, y) => cells.Any(c => c.Y == y) ? string.Concat(row.Select((c, x) => cells.Contains(new(x, y)) ? Legend[(int)terrain] : c)) : row)],
    };

    public IEnumerable<Cell> Cells()
    {
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                yield return new(x, y);
    }

    /// <summary>What is wrong with this map, in English (content validation); empty when it can be played.</summary>
    public IReadOnlyList<string> Problems() =>
        GroundProblems() is { Count: > 0 } problems ? problems : !Contains(Start) || Blocks(Start) ? [$"the party cannot start at {Start}"] : [];

    /// <summary>What is wrong with the ground itself, wherever one starts.</summary>
    public IReadOnlyList<string> GroundProblems()
    {
        var problems = new List<string>();
        if (Height is 0 or > MaxSide || Width is 0 or > MaxSide)
            problems.Add($"a map has 1 to {MaxSide} rows and columns, this one {Width}×{Height}");
        if (Rows.Any(r => r.Length != Width))
            problems.Add("every row must have the same length");
        else if (Rows.SelectMany(r => r).Where(c => !Legend.Contains(c)).Distinct().ToList() is { Count: > 0 } unknown)
            problems.Add($"unknown characters: {string.Join(" ", unknown)} (known: {Legend})");
        return problems;
    }
}
