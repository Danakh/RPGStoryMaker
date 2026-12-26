using System.Text.Json.Serialization;
using Rpg.Localization;
using Rpg.Tactics;

namespace Rpg.Game.Settings;

/// <summary>
/// The map of a place (<see cref="SettingLocation.Map"/>) or of a planned fight (<see cref="Adventures.AdventureEncounter.Map"/>), drawn by the
/// author: the ground of the fights on a map there, instead of one the rule system draws. Squares are written "e5" (column letters, then the
/// row from the top), rectangles "c3:e5", several separated by commas (<see cref="CellRange"/>).
/// </summary>
public sealed record TacticalMapDefinition
{
    /// <summary>The kind of place (<see cref="MapThemes"/>).</summary>
    public required string Theme { get; init; }

    /// <summary>One string per row, one character per square (<see cref="TacticalMap.Rows"/>): <c>.</c> open, <c>,</c> difficult, <c>~</c> water, <c>o</c> obstacle, <c>#</c> wall, <c>+</c> closed door, <c>/</c> open door, <c>=</c> locked door, <c>v</c> pit.</summary>
    public required IReadOnlyList<string> Rows { get; init; }

    /// <summary>The squares the party starts on, the player character on the first free one.</summary>
    public required string Party { get; init; }

    /// <summary>The squares the foes start on, at the distance the fight asks for as far as possible; missing: anywhere at that distance.</summary>
    public string? Foes { get; init; }

    /// <summary>What the place is known by (the altar, the well): named to the player, and to the GM when saying who stands where.</summary>
    public IReadOnlyList<MapFeatureDefinition> Features { get; init; } = [];

    public IReadOnlyList<MapLightDefinition> Lights { get; init; } = [];

    /// <summary>How deep its pits are, in feet; missing: 10.</summary>
    public int? PitFeet { get; init; }

    /// <summary>How high its ceiling is, in feet (0: the open sky); missing: what its theme usually has.</summary>
    public int? CeilingFeet { get; init; }

    /// <summary>The ground of a fight; only for a map without <see cref="Problems"/>.</summary>
    public TacticalMap ToMap()
    {
        var ground = Ground;
        IReadOnlyList<Cell> Free(string? squares) => squares is null ? [] : [.. CellRange.Parse(squares)!.Where(c => !ground.Blocks(c))];
        var party = Free(Party);
        return ground with
        {
            Start = party[0],
            PitFeet = PitFeet ?? ground.PitFeet,
            CeilingFeet = CeilingFeet ?? MapThemes.Ceiling(Theme),
            PartyZone = party,
            FoeZone = Free(Foes),
            Features = [.. Features.Select(f => new MapFeature(f.Name, CellRange.Parse(f.Squares)!))],
            Lights = [.. Lights.SelectMany(x => CellRange.Parse(x.Squares)!.Select(c => new MapLight(c, x.Bright, x.Dim)))],
        };
    }

    [JsonIgnore]
    private TacticalMap Ground => new() { Theme = Theme, Rows = Rows, Start = default };

    /// <summary>What is wrong with this map, in English (content validation); empty when it can be played.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (!MapThemes.All.Contains(Theme))
            problems.Add($"unknown theme \"{Theme}\" (known: {string.Join(", ", MapThemes.All)})");
        if (PitFeet is < 10 or > 200)
            problems.Add("\"pitFeet\" is a depth in feet, from 10 to 200");
        if (CeilingFeet is < 0 or > 0 and < 10 or > 200)
            problems.Add("\"ceilingFeet\" is a height in feet, from 10 to 200, or 0 under the open sky");
        var ground = Ground;
        problems.AddRange(ground.GroundProblems());
        if (problems.Count > 0)
            return problems;

        IReadOnlyList<Cell> Squares(string what, string text)
        {
            if (CellRange.Parse(text) is not { } cells)
                problems.Add($"{what}: \"{text}\" is not squares (\"e5\", \"c3:e5\", \"c3:e5, g2\")");
            else if (cells.Where(c => !ground.Contains(c)).Select(c => (Cell?)c).FirstOrDefault() is { } outside)
                problems.Add($"{what}: {outside} is off the map ({ground.Width}×{ground.Height}, the last square is {new Cell(ground.Width - 1, ground.Height - 1)})");
            else
                return cells;
            return [];
        }

        var party = Squares("party", Party).Where(c => !ground.Blocks(c)).ToList();
        var foes = Foes is null ? [] : Squares("foes", Foes).Where(c => !ground.Blocks(c)).ToList();
        foreach (var feature in Features)
            Squares($"feature \"{feature.Name.English}\"", feature.Squares);
        foreach (var light in Lights)
        {
            Squares("light", light.Squares);
            if (light.Bright < 0 || light.Dim < light.Bright || light.Dim == 0 || light.Dim > TacticalMap.MaxSide)
                problems.Add($"light {light.Squares}: \"bright\" and \"dim\" are distances in squares from it, \"dim\" the longer one");
        }
        if (problems.Count > 0)
            return problems;
        if (party.Count == 0)
            problems.Add($"party: no free square in \"{Party}\"");
        else if (Foes is not null && foes.Count == 0)
            problems.Add($"foes: no free square in \"{Foes}\"");
        else if (foes.Count > 0 && GridPaths.Flood(ground, party[0], new Walker(ground)) is var walk && foes.FirstOrDefault(c => !walk.Cells.ContainsKey(c), new(-1, -1)) is { X: >= 0 } cut)
            problems.Add($"foes: {cut} cannot be reached on foot from the party ({party[0]})");
        return problems;
    }

    /// <summary>Someone of ordinary size, whom only the ground stops: a door is opened or broken down.</summary>
    private sealed class Walker(TacticalMap map) : IGridMover
    {
        public int Side => 1;
        public int? Cost(Cell cell) => map.Blocks(cell) && !TacticalMap.IsDoor(map[cell]) ? null : 1;
        public bool CanStop(Footprint space) => true;
        public bool CanPassCorner(Cell cell) => !map.Blocks(cell);
    }
}

/// <param name="Name">With its article, as it is told ("the altar").</param>
/// <param name="Squares">The squares it fills.</param>
public sealed record MapFeatureDefinition(LocalizedText Name, string Squares);

/// <summary>A light set there (a fire, a torch on a wall).</summary>
/// <param name="Squares">Where: one light on each square.</param>
/// <param name="Bright">How far it shines brightly, in squares.</param>
/// <param name="Dim">How far it shines at all, in squares.</param>
public sealed record MapLightDefinition(string Squares, int Bright = 4, int Dim = 8);
