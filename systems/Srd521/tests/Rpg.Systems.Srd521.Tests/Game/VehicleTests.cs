using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// The SRD's vehicles ("Tack, Harness, and Drawn Vehicles", "Airborne and Waterborne Vehicles"): in the catalog with their
/// speed, never carried, and the party's own vessel setting the time aboard.
/// </summary>
public class VehicleTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;
    private static readonly Dictionary<string, TravelPace> Paces = Rules.TravelPaces.ToDictionary(p => p.Id);

    private static Srd521PlayerCharacter Owning(params string[] items) =>
        (Srd521PlayerCharacter)Rules.CreateCharacter(FightTests.Thorin() with { Inventory = [.. FightTests.Thorin().Inventory, .. items.Select(i => new InventoryEntry(i, 1))] });

    [Theory]
    [InlineData("airship", 8, "12 km/h")]
    [InlineData("galley", 4, "6 km/h")]
    [InlineData("keelboat", 1, "1,5 km/h")]
    [InlineData("longship", 3, "4,5 km/h")]
    [InlineData("rowboat", 1.5, "2,25 km/h")]
    [InlineData("sailing-ship", 2, "3 km/h")]
    [InlineData("warship", 2.5, "3,75 km/h")]
    public void ALargeVehicle_HasTheSpeedOfTheTable(string id, double mph, string french)
    {
        var vehicle = Assert.IsType<GearDefinition>(ContentLoader.LoadSrd().Items[id]).Vehicle;
        Assert.NotNull(vehicle);
        Assert.Equal((decimal)mph, vehicle.Speed);
        Assert.False(vehicle.Drawn);
        Assert.Contains($"Vitesse {french}", ContentLoader.LoadSrd().Items[id].Description!.French);
    }

    [Theory]
    [InlineData("carriage")]
    [InlineData("cart")]
    [InlineData("chariot")]
    [InlineData("sled")]
    [InlineData("wagon")]
    public void ADrawnVehicle_HasNoSpeedOfItsOwn(string id)
    {
        var vehicle = Assert.IsType<GearDefinition>(ContentLoader.LoadSrd().Items[id]).Vehicle;
        Assert.NotNull(vehicle);
        Assert.True(vehicle.Drawn);
        Assert.Null(vehicle.Speed);
    }

    [Fact]
    public void AVehicle_IsNotCarried()
    {
        var catalog = ContentLoader.LoadSrd();
        var alone = CharacterEvaluator.Evaluate(FightTests.Thorin(), catalog);
        var withWagon = CharacterEvaluator.Evaluate(Owning("wagon", "rowboat").Sheet, catalog);
        Assert.Equal(alone.Stats!.CarriedWeight, withWagon.Stats!.CarriedWeight);
        Assert.Equal(alone.Errors.Count, withWagon.Errors.Count);
        // A saddle is carried.
        Assert.Equal(alone.Stats!.CarriedWeight + 30, CharacterEvaluator.Evaluate(Owning("military-saddle").Sheet, catalog).Stats!.CarriedWeight);
    }

    [Fact]
    public void AnId_WinsOverANameOfTheOtherLanguage()
    {
        var catalog = ContentLoader.LoadSrd();
        // English "Chariot" is the French « Char »; the French « Chariot » is the English "Wagon".
        Assert.Equal("chariot", Consumables.FindInCatalog(catalog, "chariot")!.Id);
        Assert.Equal("chariot", Consumables.FindInCatalog(catalog, "Char")!.Id);
        Assert.Equal("wagon", Consumables.FindInCatalog(catalog, "Wagon")!.Id);
        Assert.Equal("riding-saddle", Consumables.FindInCatalog(catalog, "selle")!.Id);
    }

    [Fact]
    public void ThePartysVessel_SetsTheTimeAboard()
    {
        // Without a vessel of its own, the time written on the link (a Sailing Ship's).
        var none = Owning().Group.Ride(Paces["normal"]);
        Assert.Equal(1, none.AboardFactor);
        Assert.Equal("", none.Vessel.French);
        Assert.Equal(1, Owning("sailing-ship").Group.Ride(Paces["normal"]).AboardFactor);

        // A Longship (3 mph) goes half again as fast as a Sailing Ship (2 mph); the fastest vessel owned is sailed.
        var longship = Owning("rowboat", "longship").Group.Ride(Paces["slow"]);
        Assert.Equal(2.0 / 3, longship.AboardFactor, 6);
        Assert.Equal("Drakkar", longship.Vessel.French);
        var journey = Journey.Plan([(new Location { Id = "t", Name = "Bourg", Description = "" }, "deux jours")], longship, ["water"], Rules.Terrains, Rules.TravelPaces);
        Assert.Equal(32 * 60, journey.Elapsed);
        Assert.Contains("1 jour et 8 h à bord (Drakkar)", journey.Describe().French);
        // The road keeps the pace.
        Assert.Equal(Paces["slow"].TimeFactor, longship.TimeFactor);

        // A Rowboat (1½ mph) is slower than a Sailing Ship; a drawn vehicle changes nothing aboard.
        Assert.Equal(4.0 / 3, Owning("rowboat").Group.Ride(Paces["normal"]).AboardFactor, 6);
        Assert.Equal(1, Owning("wagon").Group.Ride(Paces["normal"]).AboardFactor);

        // Mounts and a vessel together: the gallop on the road, the vessel aboard.
        var both = Owning("riding-horse", "galley").Group.Ride(Paces["normal"]);
        Assert.Equal(60, both.GallopMinutes);
        Assert.Equal(0.5, both.AboardFactor);
    }
}
