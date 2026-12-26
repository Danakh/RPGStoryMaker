using Rpg.Core.Dice;

namespace Rpg.Tactics;

/// <summary>The kinds of places a map can be drawn for (<see cref="TacticalMap.Theme"/>).</summary>
public static class MapThemes
{
    public const string Clearing = "clearing", Forest = "forest", Road = "road", Room = "room", Corridor = "corridor", Bridge = "bridge",
        Cave = "cave", Street = "street", Marsh = "marsh", Hills = "hills";

    public static IReadOnlyList<string> All { get; } = [Clearing, Forest, Road, Room, Corridor, Bridge, Cave, Street, Marsh, Hills];

    /// <summary>How high the ceiling of such a place usually is, in feet; 0 under the open sky.</summary>
    public static int Ceiling(string theme) => theme switch { Room or Corridor => 15, Cave => 25, _ => 0 };
}

/// <summary>
/// Draws the map of a fight nobody drew one for, from the kind of place and the game's dice: the same dice give the same map. The
/// party starts on one side; a lane wide enough for the largest creature always leads to the other, and whatever could not be
/// reached is filled.
/// </summary>
public static class MapGenerator
{
    private const char Open = '.', Difficult = ',', Water = '~', Obstacle = 'o', Wall = '#';

    /// <param name="clearance">The side of the largest creature of the fight, in squares: the lane lets it through.</param>
    /// <param name="lit">Whether to set lights on the map (a fire, torches): for a dark place someone lives in.</param>
    public static TacticalMap Generate(string theme, IRandomSource random, int clearance = 1, bool lit = false)
    {
        var (width, height) = theme switch
        {
            MapThemes.Room => (22, 16),
            MapThemes.Corridor => (28, 14),
            MapThemes.Street => (26, 16),
            _ => (24, 18),
        };
        var draft = new Draft(width, height, random, Math.Max(3, clearance));
        switch (theme)
        {
            case MapThemes.Forest:
                draft.Scatter(Difficult, 14, 3);
                draft.Scatter(Obstacle, 30, 1);
                break;
            case MapThemes.Road:
                draft.Scatter(Difficult, 10, 3);
                draft.Scatter(Obstacle, 12, 1);
                draft.Band(Open, random.NextInt(height / 2 - 1, height / 2 + 1), 3);
                break;
            case MapThemes.Room:
                draft.Border();
                draft.Pillars();
                draft.Scatter(Obstacle, 7, 2);
                draft.Scatter(Difficult, 2, 2);
                break;
            case MapThemes.Corridor:
                draft.Corridors();
                break;
            case MapThemes.Bridge:
                draft.River(random.NextInt(width / 2 - 2, width / 2 + 1), 4);
                draft.Scatter(Obstacle, 10, 1);
                draft.Scatter(Difficult, 5, 2);
                break;
            case MapThemes.Cave:
                draft.Cave();
                draft.Scatter(Difficult, 6, 2);
                draft.Scatter(Obstacle, 8, 1);
                break;
            case MapThemes.Street:
                draft.Houses();
                draft.Scatter(Obstacle, 8, 1);
                break;
            case MapThemes.Marsh:
                draft.Scatter(Water, 8, 3);
                draft.Scatter(Difficult, 16, 3);
                draft.Scatter(Obstacle, 8, 1);
                break;
            case MapThemes.Hills:
                draft.Scatter(Difficult, 9, 4);
                draft.Scatter(Wall, 5, 2);
                draft.Scatter(Obstacle, 14, 1);
                break;
            default:
                draft.Scatter(Difficult, 6, 3);
                draft.Scatter(Obstacle, 12, 1);
                break;
        }
        return draft.Finish(theme, lit);
    }

    private sealed class Draft(int width, int height, IRandomSource random, int lane)
    {
        private readonly char[,] _cells = Filled(width, height, Open);

        private static char[,] Filled(int width, int height, char with)
        {
            var cells = new char[width, height];
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    cells[x, y] = with;
            return cells;
        }

        private void Set(int x, int y, char value)
        {
            if (x >= 0 && y >= 0 && x < width && y < height)
                _cells[x, y] = value;
        }

        /// <summary>Patches of a terrain, each of up to <paramref name="size"/> squares across, on open ground only.</summary>
        public void Scatter(char terrain, int patches, int size)
        {
            for (int i = 0; i < patches; i++)
            {
                int x = random.NextInt(1, width - 2), y = random.NextInt(1, height - 2);
                int w = random.NextInt(1, size), h = random.NextInt(1, size);
                for (int dx = 0; dx < w; dx++)
                    for (int dy = 0; dy < h; dy++)
                        if (x + dx < width && y + dy < height && _cells[x + dx, y + dy] == Open)
                            _cells[x + dx, y + dy] = terrain;
            }
        }

        public void Band(char terrain, int y, int thickness)
        {
            for (int x = 0; x < width; x++)
                for (int dy = 0; dy < thickness; dy++)
                    Set(x, y - thickness / 2 + dy, terrain);
        }

        public void Border()
        {
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    if (x == 0 || y == 0 || x == width - 1 || y == height - 1)
                        _cells[x, y] = Wall;
        }

        /// <summary>Two rows of pillars, one time in two.</summary>
        public void Pillars()
        {
            if (random.NextInt(1, 2) == 1)
                return;
            for (int x = 5; x < width - 4; x += 4)
            {
                Set(x, 4, Wall);
                Set(x, height - 5, Wall);
            }
        }

        /// <summary>A main passage with rooms opening on both sides.</summary>
        public void Corridors()
        {
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    _cells[x, y] = Wall;
            int middle = height / 2;
            Dig(1, middle - lane / 2, width - 2, lane);
            foreach (bool above in new[] { true, false })
                for (int x = 2; x < width - 6;)
                {
                    int w = random.NextInt(4, 7), h = random.NextInt(3, Math.Max(3, middle - lane / 2 - 2));
                    if (random.NextInt(1, 4) > 1)
                    {
                        int top = above ? middle - lane / 2 - 1 - h : middle - lane / 2 + lane + 1;
                        Dig(x, top, Math.Min(w, width - 2 - x), h);
                        // The way in: an open door.
                        Set(x + Math.Min(w, width - 2 - x) / 2, above ? middle - lane / 2 - 1 : middle - lane / 2 + lane, '/');
                    }
                    x += w + 1;
                }
        }

        private void Dig(int x, int y, int w, int h)
        {
            for (int dx = 0; dx < w; dx++)
                for (int dy = 0; dy < h; dy++)
                    if (x + dx > 0 && y + dy > 0 && x + dx < width - 1 && y + dy < height - 1)
                        _cells[x + dx, y + dy] = Open;
        }

        public void River(int x, int thickness)
        {
            for (int y = 0; y < height; y++)
            {
                for (int dx = 0; dx < thickness; dx++)
                    Set(x + dx, y, Water);
                if (random.NextInt(1, 4) == 1)
                    x = Math.Clamp(x + (random.NextInt(1, 2) == 1 ? 1 : -1), width / 2 - 4, width / 2 + 2);
            }
        }

        /// <summary>Rock with hollows, by smoothing noise: a square becomes what most of its neighbors are.</summary>
        public void Cave()
        {
            for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                    _cells[x, y] = x == 0 || y == 0 || x == width - 1 || y == height - 1 || random.NextInt(1, 100) <= 40 ? Wall : Open;
            for (int pass = 0; pass < 4; pass++)
            {
                var before = (char[,])_cells.Clone();
                for (int x = 1; x < width - 1; x++)
                    for (int y = 1; y < height - 1; y++)
                    {
                        int walls = 0;
                        for (int dx = -1; dx <= 1; dx++)
                            for (int dy = -1; dy <= 1; dy++)
                                walls += before[x + dx, y + dy] == Wall ? 1 : 0;
                        _cells[x, y] = walls >= 5 ? Wall : Open;
                    }
            }
        }

        /// <summary>Houses along both sides of a street, alleys between them.</summary>
        public void Houses()
        {
            foreach (bool above in new[] { true, false })
                for (int x = random.NextInt(0, 2); x < width;)
                {
                    int w = random.NextInt(4, 7), depth = random.NextInt(3, 5);
                    for (int dx = 0; dx < w; dx++)
                        for (int dy = 0; dy < depth; dy++)
                            Set(x + dx, above ? dy : height - 1 - dy, Wall);
                    x += w + random.NextInt(1, 3);
                }
        }

        public TacticalMap Finish(string theme, bool lit)
        {
            // The lane: from the party's side to the other, wandering a little, dry and free.
            var start = new Cell(3, height / 2);
            // Where it shifts, it is a square wider for as long as the largest creature is, so that it turns there.
            int y = height / 2, before = y, turning = 0;
            for (int x = 1; x < width - 1; x++)
            {
                for (int dy = 0; dy < lane; dy++)
                {
                    Clear(x, y - lane / 2 + dy);
                    Clear(x, before - lane / 2 + dy);
                }
                if (turning > 0)
                    turning--;
                else if (theme is not (MapThemes.Corridor or MapThemes.Road) && x > 6 && random.NextInt(1, 2) == 1)
                {
                    before = y;
                    y = Math.Clamp(y + (random.NextInt(1, 2) == 1 ? 1 : -1), lane / 2 + 2, height - 3 - lane / 2);
                    turning = lane;
                }
                else
                    before = y;
            }
            // A way out at both ends: a door in a building, an opening in the rock.
            char exit = theme is MapThemes.Room or MapThemes.Corridor ? '/' : Open;
            if (_cells[0, start.Y] == Wall)
                _cells[0, start.Y] = exit;
            if (_cells[width - 1, y] == Wall)
                _cells[width - 1, y] = exit;
            // Room for the party around its start.
            for (int dx = -2; dx <= 2; dx++)
                for (int dy = -2; dy <= 2; dy++)
                    if (theme != MapThemes.Corridor)
                        Clear(start.X + dx, start.Y + dy);

            // What cannot be walked to is filled: nobody is ever placed in a closed pocket.
            var map = Map(theme, start, []);
            var reach = GridPaths.Flood(map, start, new Walker(map));
            foreach (var cell in map.Cells().Where(c => !map.Blocks(c) && !reach.Cells.ContainsKey(c)))
                _cells[cell.X, cell.Y] = Wall;

            var lights = new List<MapLight>();
            if (lit)
            {
                var free = map.Cells().Where(c => reach.Cells.ContainsKey(c) && c.X > 5).ToList();
                for (int i = 0; i < 2 && free.Count > 0; i++)
                {
                    var spot = free[random.NextInt(0, free.Count - 1)];
                    lights.Add(new(spot, 4, 8));
                    free.RemoveAll(c => SquareTopology.Instance.Distance(c, spot) < 8);
                }
            }
            return Map(theme, start, lights);
        }

        private void Clear(int x, int y)
        {
            if (x > 0 && y > 0 && x < width - 1 && y < height - 1 && _cells[x, y] != Difficult)
                _cells[x, y] = Open;
        }

        private TacticalMap Map(string theme, Cell start, IReadOnlyList<MapLight> lights) => new()
        {
            Theme = theme,
            CeilingFeet = MapThemes.Ceiling(theme),
            Start = start,
            Lights = lights,
            Rows = [.. Enumerable.Range(0, height).Select(y => new string([.. Enumerable.Range(0, width).Select(x => _cells[x, y])]))],
        };

        /// <summary>One square wide, stopped by what stops everyone.</summary>
        private sealed class Walker(TacticalMap map) : IGridMover
        {
            public int Side => 1;
            public int? Cost(Cell cell) => map.Blocks(cell) ? null : 1;
            public bool CanStop(Footprint space) => true;
            public bool CanPassCorner(Cell cell) => !map.Blocks(cell);
        }
    }
}
