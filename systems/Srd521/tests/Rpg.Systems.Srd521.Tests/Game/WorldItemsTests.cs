using System.Text.Json;
using Rpg.AI;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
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

        // Left under a name that holds its count: gone from the place too.
        world.CurrentLocation.Items.Add(new PlacedItem("Ration (3 jours)", 1, null));
        var rations = Assert.IsType<GmActionApplied>(mira.Apply(GmAction.Create(Srd521GameRules.GiveItem, new { item = "Ration (3 jours)", quantity = 1 })));
        Assert.Equal("Objet obtenu : Rations ×3", rations.Note.French);
        WorldActions.ItemsGained(world, rations.ItemsGained, Language.French);
        Assert.Empty(world.CurrentLocation.Items);
    }

    private static string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });

    /// <summary>The escorted peddler pays the contract's bounty: the quest is closed and he goes his own way.</summary>
    [Theory]
    [InlineData(8, true)]
    [InlineData(3, false)]
    public async Task TheSumAQuestNames_OncePaid_ClosesIt_AndPartsWithItsFollowers(int amount, bool asked)
    {
        var rules = Srd521GameRules.Instance;
        var session = GameSession.Create("mira", "Mira", rules, rules.CreateCharacter(SpellActionTests.Mira()), Language.French, 1, "Une route.");
        object pay = new { type = "give_money", amount, currency = "po" };
        var provider = new ScriptedProvider([
            Gm("Pell vous attend.",
                new { type = "change_location", location = "La route", description = "Une route." },
                new { type = "create_npc", name = "Pell", description = "Un colporteur.", attitude = "amical" },
                new { type = "npc_follow", name = "Pell", party = "rejoint le personnage" },
                new { type = "update_quest", title = "Garde de convoi", status = "en cours", note = "Prime : 8 po à la livraison." }),
            Gm("Il vous tend l'argent.", pay),
            Gm("Il vous paie et s'en va.", pay,
                new { type = "update_quest", title = "Garde de convoi", status = "accomplie", note = "" },
                new { type = "npc_follow", name = "Pell", party = "quitte le personnage" }),
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();
        Assert.True(session.World.FindNpc("Pell")!.Following);

        await engine.PlayAsync("Ma mission est finie.");

        Assert.Equal(asked ? 1 : 0, session.Log.OfType<GmAnswerRejected>().Count(r => r.Nets.Contains(GmAnswerRejected.QuestPaid)));
        Assert.Equal(!asked, session.World.FindNpc("Pell")!.Following);
        Assert.Equal(asked ? QuestStatus.Completed : QuestStatus.Active, Assert.Single(session.World.Quests).Status);
        if (asked)
        {
            var sentBack = provider.Requests[^1].Messages[^1].Content;
            Assert.Contains("tu verses la somme qu'elle annonce", sentBack);
            Assert.Contains("Pell accompagne encore le personnage", sentBack);
        }
    }

    /// <summary>A save made before the count was read holds "Ration (3 jours)" beside its Rations: merged when loaded.</summary>
    [Fact]
    public void StoryItemsNamedWithTheirCount_AreMergedAtLoad()
    {
        var mira = SpellActionTests.Mira();
        var sheet = ((Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(mira with
        {
            Inventory = [new InventoryEntry("rations", 9)],
            StoryItems = [new StoryItem("Ration (3 jours)", 1), new StoryItem("Flèches (12)", 1), new StoryItem("Lettre", 1)],
        })).Sheet;
        Assert.Equal(12, sheet.Inventory.Single(e => e.ItemId == "rations").Quantity);
        Assert.Equal(12, Ammunition.Left(sheet, (GearDefinition)Srd521GameRules.Instance.Catalog.Items["arrows"]));
        Assert.Equal("Lettre", Assert.Single(sheet.StoryItems).Name);
    }
}
