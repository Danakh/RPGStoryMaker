using Rpg.Core.Dice;

namespace Rpg.Tactics.Tests;

public class TacticsTests
{
    private static TacticalMap Map(params string[] rows) => new() { Theme = MapThemes.Room, Rows = rows, Start = default };

    private static Cell C(string text) => Cell.TryParse(text, out var cell) ? cell : throw new ArgumentException(text);

    private sealed class Mover(TacticalMap map, int side = 1, params Cell[] allies) : IGridMover
    {
        public int Side => side;
        public int? Cost(Cell cell) => map.Blocks(cell) ? null : map[cell] == Terrain.Difficult ? 10 : 5;
        public bool CanStop(Footprint space) => !allies.Any(space.Contains);
        public bool CanPassCorner(Cell cell) => !map.Blocks(cell);
    }

    [Theory]
    [InlineData("a1", 0, 0)]
    [InlineData("E5", 4, 4)]
    [InlineData("ab30", 27, 29)]
    public void Cells_AreWrittenLikeAChessboard(string text, int x, int y)
    {
        Assert.Equal(new Cell(x, y), C(text));
        Assert.Equal(text.ToLowerInvariant(), new Cell(x, y).ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("5")]
    [InlineData("e0")]
    [InlineData("e")]
    [InlineData("e5x")]
    [InlineData("abc1")]
    public void NotACell(string text) => Assert.False(Cell.TryParse(text, out _));

    [Fact]
    public void ADiagonal_CostsOneSquare_ButDoesNotCutAWallsCorner()
    {
        var open = Map("...", "...", "...");
        Assert.Equal(10, GridPaths.Flood(open, C("a1"), new Mover(open)).Cells[C("c3")].Cost);

        var corner = Map(".#", "..");
        var reach = GridPaths.Flood(corner, C("a1"), new Mover(corner));
        Assert.Equal(10, reach.Cells[C("b2")].Cost);
        Assert.Equal([C("a2"), C("b2")], reach.PathTo(C("b2")));
    }

    [Fact]
    public void DifficultTerrain_IsWalkedAround_WhenThatCostsLess()
    {
        var map = Map(".,,.", "....");
        var reach = GridPaths.Flood(map, C("a1"), new Mover(map));
        Assert.Equal(15, reach.Cells[C("d1")].Cost);
        Assert.DoesNotContain(C("b1"), reach.PathTo(C("d1")));
    }

    [Fact]
    public void ALargeCreature_NeedsRoomForItsWholeSpace()
    {
        var map = Map("..#..", "..#..", ".....", "..#..");
        Assert.True(GridPaths.Flood(map, C("a1"), new Mover(map)).Cells.ContainsKey(C("d1")));
        Assert.False(GridPaths.Flood(map, C("a1"), new Mover(map, 2)).Cells.ContainsKey(C("d1")));
    }

    [Fact]
    public void AnAllysSquare_IsCrossedButNotStoppedIn()
    {
        var map = Map("...");
        var reach = GridPaths.Flood(map, C("a1"), new Mover(map, 1, C("b1")));
        Assert.False(reach.Cells[C("b1")].CanStop);
        Assert.True(reach.Cells[C("c1")].CanStop);
    }

    [Fact]
    public void TheBudget_BoundsTheReach() =>
        Assert.Equal(["a1", "b1", "c1"], GridPaths.Flood(Map("....."), C("a1"), new Mover(Map(".....")), 10).Cells.Keys.Select(c => c.ToString()).Order());

    [Fact]
    public void Footprints_AreMeasuredEdgeToEdge()
    {
        var large = new Footprint(C("a1"), 2);
        Assert.Equal(1, large.Distance(new Footprint(C("c1"), 1)));
        Assert.Equal(3, large.Distance(new Footprint(C("e3"), 1)));
        Assert.Equal(0, large.Distance(new Footprint(C("b2"), 1)));
    }

    [Fact]
    public void Walls_StopSight_ObstaclesDoNot()
    {
        Assert.False(GridSight.Visible(Map(".#."), C("a1"), C("c1")));
        Assert.False(GridSight.Visible(Map(".+."), C("a1"), C("c1")));
        Assert.True(GridSight.Visible(Map(".o."), C("a1"), C("c1")));
        // No line runs inside a wall two squares thick.
        Assert.False(GridSight.Visible(Map(".###.", ".###."), C("a1"), C("e1")));
        // Along a wall, one sees.
        Assert.True(GridSight.Visible(Map(".....", "#####"), C("a1"), C("e1")));
    }

    [Fact]
    public void Sight_IsTheSameBothWays()
    {
        for (ulong seed = 1; seed <= 5; seed++)
        {
            var map = MapGenerator.Generate(MapThemes.Cave, new SeededRandomSource(seed));
            var cells = map.Cells().Where(c => !map.Blocks(c)).Where((_, i) => i % 7 == 0).ToList();
            foreach (var a in cells)
                foreach (var b in cells)
                    Assert.Equal(GridSight.Visible(map, a, b), GridSight.Visible(map, b, a));
        }
    }

    [Fact]
    public void Cover_GoesFromNoneToTotal()
    {
        static GridCover Between(TacticalMap map, string a, string b, params string[] occupied) =>
            GridSight.Cover(map, new Footprint(C(a), 1), new Footprint(C(b), 1), c => occupied.Contains(c.ToString()));

        Assert.Equal(GridCover.None, Between(Map("....."), "a1", "e1"));
        Assert.Equal(GridCover.Half, Between(Map("..o.."), "a1", "e1"));
        Assert.Equal(GridCover.Half, Between(Map("....."), "a1", "e1", "c1"));
        Assert.Equal(GridCover.Total, Between(Map("..#.."), "a1", "e1"));
        // Behind the corner of a wall: hidden in part, never in full.
        Assert.InRange(Between(Map(".....", "...#.", "....."), "a1", "e3"), GridCover.Half, GridCover.ThreeQuarters);
        // One's own space and the target's are not in the way.
        Assert.Equal(GridCover.None, Between(Map(".."), "a1", "b1", "a1", "b1"));
    }

    [Fact]
    public void Areas_CoverTheirSquares()
    {
        var map = Map([.. Enumerable.Repeat(new string('.', 15), 15)]);
        var caster = new Footprint(C("h8"), 1);

        var burst = GridAreas.Squares(map, new(AreaShape.Sphere, 2), caster, C("c3"));
        Assert.Contains(C("c1"), burst);
        Assert.DoesNotContain(C("a1"), burst);

        var cone = GridAreas.Squares(map, new(AreaShape.Cone, 3), caster, C("h1"));
        Assert.Contains(C("h7"), cone);
        Assert.Contains(C("g5"), cone);
        Assert.DoesNotContain(C("h8"), cone);
        Assert.DoesNotContain(C("h4"), cone);
        Assert.DoesNotContain(C("h9"), cone);

        Assert.Equal(["h4", "h5", "h6", "h7"], GridAreas.Squares(map, new(AreaShape.Line, 4), caster, C("h1")).Select(c => c.ToString()).Order());
        Assert.Equal(9, GridAreas.Squares(map, new(AreaShape.Cube, 3, FromSelf: true), caster, C("h1")).Count);
        Assert.DoesNotContain(C("h8"), GridAreas.Squares(map, new(AreaShape.Cube, 3, FromSelf: true), caster, C("o1")));
        Assert.Equal(16, GridAreas.Squares(map, new(AreaShape.Emanation, 1), new Footprint(C("h8"), 2), C("h8")).Count);
    }

    [Fact]
    public void AWall_StandsAcrossTheWayFromItsCaster()
    {
        var map = Map([.. Enumerable.Repeat(new string('.', 15), 15)]);
        var caster = new Footprint(C("h12"), 1);
        Assert.Equal(["f5", "g5", "h5", "i5", "j5"], GridAreas.Squares(map, new(AreaShape.Wall, 5), caster, C("h5")).Select(c => c.ToString()).Order());
    }

    [Fact]
    public void Aims_AreInRangeAndInSight()
    {
        var map = Map("..#..", ".....");
        var from = new Footprint(C("a1"), 1);
        var burst = GridAims.Squares(map, new(AreaShape.Sphere, 1), from, 3);
        Assert.Contains(C("a1"), burst);
        Assert.Contains(C("d2"), burst);
        Assert.DoesNotContain(C("c1"), burst);
        Assert.DoesNotContain(C("d1"), burst);
        Assert.DoesNotContain(C("e2"), burst);
        // A cone is given a direction, never its own square; an Emanation nothing.
        Assert.DoesNotContain(C("a1"), GridAims.Squares(map, new(AreaShape.Cone, 3), from, 0));
        Assert.Contains(C("b1"), GridAims.Squares(map, new(AreaShape.Cone, 3), from, 0));
        Assert.Empty(GridAims.Squares(map, new(AreaShape.Emanation, 3), from, 0));
    }

    [Fact]
    public void Areas_DoNotGoThroughWalls() =>
        Assert.DoesNotContain(C("e1"), GridAreas.Squares(Map("..#..", "..#.."), new(AreaShape.Sphere, 5), new Footprint(C("a1"), 1), C("b1")));

    public static TheoryData<string> Themes() => [.. MapThemes.All];

    [Theory]
    [MemberData(nameof(Themes))]
    public void GeneratedMaps_AreCrossedByTheLargestCreature_AndHaveNoClosedPocket(string theme)
    {
        for (ulong seed = 1; seed <= 60; seed++)
        {
            int side = (int)(seed % 4) + 1;
            var map = MapGenerator.Generate(theme, new SeededRandomSource(seed), side, lit: seed % 2 == 0);
            Assert.Empty(map.Problems());
            var reach = GridPaths.Flood(map, map.Start, new Mover(map));
            Assert.All(map.Cells().Where(c => !map.Blocks(c)), c => Assert.True(reach.Cells.ContainsKey(c), $"{theme} {seed}: {c}\n{string.Join('\n', map.Rows)}"));
            var lane = GridPaths.Flood(map, new Cell(1, map.Height / 2 - Math.Max(3, side) / 2), new Mover(map, side));
            Assert.Contains(map.Cells(), c => map.OnEdge(c) && !map.Blocks(c));
            Assert.True(lane.Cells.Keys.Any(c => c.X >= map.Width - 2 - side), $"{theme} {seed}, side {side}\n{string.Join('\n', map.Rows)}");
        }
    }

    [Fact]
    public void TheSameDice_DrawTheSameMap() =>
        Assert.Equal(MapGenerator.Generate(MapThemes.Cave, new SeededRandomSource(3)).Rows, MapGenerator.Generate(MapThemes.Cave, new SeededRandomSource(3)).Rows);

    [Fact]
    public void AMap_SaysWhatIsWrongWithIt()
    {
        Assert.NotEmpty(Map("..", ".").Problems());
        Assert.NotEmpty(Map("?.").Problems());
        Assert.NotEmpty(Map("#.").Problems());
        Assert.Empty(Map("..").Problems());
    }
}
