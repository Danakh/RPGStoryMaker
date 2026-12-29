using Rpg.Game.GameMaster;
using Rpg.Game.Quests;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>In free play, the GM says in which settlement the places it invents are (<see cref="WorldActions.SettlementParameter"/>).</summary>
public class InventedSettlementTests
{
    private static WorldState Go(WorldState world, string location, string description, string settlement)
    {
        Assert.IsType<GmActionApplied>(WorldActions.Apply(GmAction.Create(WorldActions.ChangeLocation, new { location, description, settlement }), world));
        return world;
    }

    private static string? Here(WorldState world) => QuestFiller.SettlementOf(world, world.CurrentLocation)?.Name;

    [Fact]
    public void AnInn_PutsItsVillageInTheWorld_OnceForAll()
    {
        var world = Go(new WorldState(), "The Red Cock", "An inn.", "Dawnvale");
        Assert.Equal("Dawnvale", Here(world));
        Go(world, "The smithy", "Smoke and sparks.", "dawnvale");
        Assert.Equal("Dawnvale", Here(world));
        Assert.Equal(3, world.Locations.Count);

        // Its description comes with the first visit; it is not lost afterwards.
        Go(world, "Dawnvale", "Twenty roofs by a ford.", "Dawnvale");
        Assert.Equal("Twenty roofs by a ford.", world.CurrentLocation!.Description);
        Assert.Equal(LocationKind.Settlement, world.CurrentLocation.Kind);
        Assert.Null(world.CurrentLocation.ParentId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("outside")]
    [InlineData("Hors localité")]
    public void OutsideAnySettlement_NothingIsAdded_AndAKnownPlaceMayStillLearnItsOwn(string outside)
    {
        var world = Go(new WorldState(), "The Old Wood", "Oaks.", outside);
        Assert.Null(Here(world));
        Assert.Single(world.Locations);
        Go(world, "Ashford", "A market town.", "");
        Assert.Null(Here(world));
        Go(world, "Ashford", "", "Ashford");
        Assert.Equal("Ashford", Here(world));
        // A settlement is never put inside another, nor inside itself.
        Go(world, "Ashford", "", "Dawnvale");
        Assert.Equal("Ashford", Here(world));
        Assert.Null(world.CurrentLocation!.ParentId);
    }

    [Fact]
    public void ThePlacesOfTheContent_StayWhereTheyWereWritten()
    {
        var world = new WorldState { Locations = { new Location { Id = "tower", SourceId = "tower", Name = "The Tower", Description = "Tall.", Kind = LocationKind.Site } } };
        Go(world, "The Tower", "", "Dawnvale");
        Assert.Null(Here(world));
        Assert.Single(world.Locations);
    }

    [Fact]
    public void AVillageHeardOf_IsASettlement_ToGoTo()
    {
        var world = Go(new WorldState(), "Dawnvale", "Twenty roofs.", "Dawnvale");
        WorldActions.Apply(GmAction.Create(WorldActions.CreateLocation, new { name = "Ashford", description = "A market town.", inside = "", near = "Dawnvale", travel = "a day's walk", settlement = "Ashford" }), world);
        Assert.Equal(LocationKind.Settlement, world.FindLocation("Ashford")!.Kind);
    }

    /// <summary>The prompt of an adventure, and the bench's, stay as they were.</summary>
    [Fact]
    public void TheSettlement_IsAskedForOnRequestOnly()
    {
        static IEnumerable<string> Asking(bool settlements) => WorldActions.Definitions(Language.English, settlements: settlements)
            .Where(a => a.Parameters.Any(p => p.Name == WorldActions.SettlementParameter)).Select(a => a.Type);
        Assert.Empty(Asking(false));
        Assert.Equal([WorldActions.ChangeLocation, WorldActions.CreateLocation], Asking(true));
    }
}
