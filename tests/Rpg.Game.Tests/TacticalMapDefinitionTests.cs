using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Tactics;

namespace Rpg.Game.Tests;

/// <summary>Maps drawn by the author of the content, on a place or a planned fight.</summary>
public class TacticalMapDefinitionTests
{
    private static TacticalMapDefinition Chapel() => new()
    {
        Theme = MapThemes.Room,
        Rows = ["##########", "#........#", "#...oo...#", "#........#", "##########"],
        Party = "a2:c4",
        Foes = "h2:i4",
        Features = [new(new("l’autel", "the altar"), "e3:f3")],
        Lights = [new("e3, i2", 2, 4)],
    };

    [Theory]
    [InlineData("e5", "e5")]
    [InlineData("c3:d4", "c3 d3 c4 d4")]
    [InlineData("d4:c3", "c3 d3 c4 d4")]
    [InlineData(" c3:c4 , c4, g2", "c3 c4 g2")]
    [InlineData("", null)]
    [InlineData("c3:", null)]
    [InlineData("a1:zz900", null)]
    public void Squares_AreWrittenOneByOne_OrAsRectangles(string text, string? cells) =>
        Assert.Equal(cells, CellRange.Parse(text) is { } parsed ? string.Join(' ', parsed) : null);

    [Fact]
    public void ADrawnMap_GivesTheGround_WithTheFreeSquaresOfEachSide()
    {
        Assert.Empty(Chapel().Problems());
        var map = Chapel().ToMap();
        // Column a is a wall: the party starts on the first free square.
        Assert.Equal("b2", map.Start.ToString());
        Assert.Equal(6, map.PartyZone.Count);
        Assert.Equal(6, map.FoeZone.Count);
        Assert.Equal(["e3", "f3"], map.Features[0].Cells.Select(c => c.ToString()));
        Assert.Equal(["e3", "i2"], map.Lights.Select(l => l.Cell.ToString()));
    }

    public static TheoryData<string, TacticalMapDefinition> Mistakes => new()
    {
        { "unknown theme", Chapel() with { Theme = "castle" } },
        { "same length", Chapel() with { Rows = ["....", "..."] } },
        { "unknown characters", Chapel() with { Rows = ["....", "..x."] } },
        { "is not squares", Chapel() with { Party = "the door" } },
        { "is off the map", Chapel() with { Foes = "h2:m4" } },
        { "no free square", Chapel() with { Party = "a1:j1" } },
        { "cannot be reached", Chapel() with { Rows = ["##########", "#....#...#", "#....#...#", "#....#...#", "##########"] } },
        { "feature \"the well\"", Chapel() with { Features = [new(new("le puits", "the well"), "z9")] } },
        { "\"dim\" the longer one", Chapel() with { Lights = [new("e3", 6, 2)] } },
    };

    [Theory]
    [MemberData(nameof(Mistakes))]
    public void AMapThatCannotBePlayed_SaysWhy(string told, TacticalMapDefinition map) => Assert.Contains(map.Problems(), p => p.Contains(told));

    [Fact]
    public void APlacesMap_IsThatOfItsPlannedFights_UnlessTheyHaveTheirOwn()
    {
        var own = Chapel() with { Theme = MapThemes.Cave };
        var world = new WorldDefinition
        {
            Id = "vale", Title = LocalizedText.Invariant("Vale"), Summary = LocalizedText.Invariant("A vale."), Description = LocalizedText.Invariant("A vale."),
            Locations = [new SettingLocation { Id = "chapel", Name = LocalizedText.Invariant("Chapel"), Description = LocalizedText.Invariant("Bare."), Map = Chapel() }],
        };
        AdventureEncounter Fight(TacticalMapDefinition? map) => new(LocalizedText.Invariant("Fight"), [new("rat")]) { Map = map };
        var adventure = new Adventure
        {
            Id = "a", World = "vale", Title = LocalizedText.Invariant("A"), Summary = LocalizedText.Invariant("A"), Hook = LocalizedText.Invariant("A"), Background = LocalizedText.Invariant("A"),
            Scenes = [new AdventureScene { Id = "one", Title = LocalizedText.Invariant("One"), Goal = LocalizedText.Invariant("One"), Notes = LocalizedText.Invariant("One"), Place = "chapel", Encounters = [Fight(null), Fight(own)] }],
        };
        var bound = adventure.Bind(new ResolvedSetting(world, null)).Scenes[0].Encounters;
        Assert.Equal([MapThemes.Room, MapThemes.Cave], bound.Select(e => e.Map!.Theme));

        var broken = world with { Locations = [world.Locations[0] with { Map = own with { Party = "zz" } }] };
        Assert.Contains(broken.Validate(), e => e.StartsWith("vale/chapel: map: party"));
    }

    [Fact]
    public void TheSchema_DescribesTheMap_AndModelsWritingSomethingElseAreSparedIt()
    {
        var schema = ContentAuthoring.Schema(ContentKind.World).ToJsonString();
        Assert.Contains("\"rows\"", schema);
        Assert.Contains("\"clearing\"", schema);
        Assert.DoesNotContain("\"rows\"", ContentAuthoring.WithoutMaps(ContentAuthoring.Schema(ContentKind.World)).ToJsonString());
    }
}
