using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The generic leave_item / pick_up_item actions over the SRD character's inventory.</summary>
public class WorldItemsTests
{
    private static Srd521PlayerCharacter Mira() =>
        (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(SpellActionTests.Mira() with { StoryItems = [new StoryItem("Calice d'argent")] });

    private static WorldState Crypt()
    {
        var world = new WorldState { CurrentLocationId = "crypt" };
        world.Locations.Add(new Location { Id = "crypt", Name = "Crypte", Description = "Un autel." });
        return world;
    }

    [Fact]
    public void ACarriedItem_LeftInThePlace_LeavesTheSheet_AndComesBack()
    {
        var mira = Mira();
        var world = Crypt();
        var holder = new ItemHolder(mira, Language.French);

        Assert.Contains(mira.CarriedItems, i => i.French == "Calice d'argent");
        Assert.Contains(mira.CarriedItems, i => i.English == "Mace");
        Assert.NotNull(WorldActions.Validate(GmAction.Create(WorldActions.LeaveItem, new { item = "Corde de chanvre", quantity = 1, where = "" }), world, mira));

        WorldActions.Apply(GmAction.Create(WorldActions.LeaveItem, new { item = "calice d'argent", quantity = 1, where = "sur l'autel" }), world, items: holder);
        Assert.Empty(mira.Sheet.StoryItems);
        Assert.Equal("Calice d'argent", Assert.Single(world.CurrentLocation!.Items).Name);

        WorldActions.Apply(GmAction.Create(WorldActions.LeaveItem, new { item = "Mace", quantity = 1, where = "" }), world, items: holder);
        Assert.Contains(world.CurrentLocation.Items, i => i.Name == "Masse d’armes");
        Assert.DoesNotContain(mira.Sheet.Inventory, e => e.ItemId == "mace");

        WorldActions.Apply(GmAction.Create(WorldActions.PickUpItem, new { item = "calice", quantity = 1 }), world, items: holder);
        Assert.Equal("Calice d'argent", Assert.Single(mira.Sheet.StoryItems).Name);

        // give_item of an item left here takes it out of the place.
        var gained = Assert.IsType<GmActionApplied>(mira.Apply(GmAction.Create(Srd521GameRules.GiveItem, new { item = "masse d'armes", quantity = 1 })));
        WorldActions.ItemsGained(world, gained.ItemsGained, Language.French);
        Assert.Empty(world.CurrentLocation.Items);
        Assert.Contains(mira.Sheet.Inventory, e => e.ItemId == "mace");
    }
}
