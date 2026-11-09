using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Items of the content carried by an NPC (<see cref="SettingItem.Holder"/>): what an NPC sells, gives or loses.</summary>
public class CarriedItemsTests
{
    private const string Json = """
        {
          "id": "carried-adventure",
          "title": { "fr": "Le colporteur", "en": "The peddler" },
          "summary": { "fr": "Un colporteur.", "en": "A peddler." },
          "hook": { "fr": "Un colporteur au bord de la route.", "en": "A peddler by the road." },
          "background": { "fr": "Il a volé l'amulette.", "en": "He stole the amulet." },
          "npcs": [ { "id": "bram", "name": { "fr": "Bram", "en": "Bram" }, "description": { "fr": "Un colporteur.", "en": "A peddler." } } ],
          "scenes": [
            { "id": "road", "title": { "fr": "La route", "en": "The road" }, "goal": { "fr": "Récupérer l'amulette.", "en": "Get the amulet back." },
              "notes": { "fr": "Bram et sa charrette.", "en": "Bram and his cart." },
              "location": { "name": { "fr": "Route", "en": "Road" }, "description": { "fr": "Poussiéreuse.", "en": "Dusty." } },
              "npcs": [ "bram" ],
              "items": [
                { "id": "lantern", "name": { "fr": "Lanterne", "en": "Lantern" }, "spot": { "fr": "sur la charrette", "en": "on the cart" } },
                { "id": "amulet", "name": { "fr": "Amulette", "en": "Amulet" }, "spot": { "fr": "à son cou", "en": "around his neck" }, "holder": "bram" },
                { "id": "ledger", "name": { "fr": "Registre", "en": "Ledger" }, "spot": { "fr": "dans sa sacoche", "en": "in his satchel" }, "holder": "bram", "hidden": true }
              ] }
          ]
        }
        """;

    private static readonly Adventure Sample = Adventure.Parse(Json);
    private static readonly FakeRules Rules = new() { Adventures = [Sample] };

    private static string Gm(object answer) => JsonSerializer.Serialize(answer);

    [Fact]
    public void AHolder_MustBeAnNpcOfTheScene()
    {
        Assert.Empty(Sample.Validate(Rules));
        var scene = Sample.Scenes[0];
        var broken = Sample with { Scenes = [scene with { Items = [new SettingItem("ring", LocalizedText.Invariant("Bague"), Holder: "nobody")] }] };

        Assert.Contains("carried-adventure/road: item \"ring\" is carried by \"nobody\", who is not an NPC there.", broken.Validate(Rules));
    }

    [Fact]
    public async Task ACarriedItem_IsShownWithItsHolder_AndLiesOnTheirBodyOnceTheyAreDead()
    {
        var provider = new ScriptedProvider([
            Gm(new
            {
                narration = "Bram et sa charrette.", scene = "La route",
                actions = new object[]
                {
                    new { type = "change_location", location = "Route", description = "Poussiéreuse.", light = "inchangée" },
                    new { type = "create_npc", name = "Bram", description = "Un colporteur.", attitude = "indifférent" },
                },
            }),
        ]);
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: Sample);
        var engine = new GameEngine(session, Rules, provider);

        await engine.StartAsync();
        var world = engine.Session.World;
        var road = world.CurrentLocation!;
        Assert.Equal("Bram", road.Items.Single(i => i.Id == "amulet").Holder);

        var gm = GmPrompts.DescribeWorld(world, Language.French, context: []);
        Assert.Contains("Objets ici, pas sur le personnage (pick_up_item quand il les prend) : Lanterne (sur la charrette)\n", gm.ReplaceLineEndings("\n"));
        Assert.Contains("Portés par des PNJ (passent au personnage seulement si le PNJ les donne, les vend ou les perd", gm);
        Assert.Contains(": Amulette (à son cou) — Bram", gm);
        Assert.Contains("quelque chose dans sa sacoche", gm);
        Assert.DoesNotContain("Registre", gm);
        Assert.DoesNotContain("Amulette", GmPrompts.DescribeWorld(world, Language.French));

        // Bram dies: the amulet lies on his body.
        world.FindNpc("Bram")!.Status = NpcStatus.Dead;
        var after = GmPrompts.DescribeWorld(world, Language.French, context: []);
        Assert.Contains("Lanterne (sur la charrette), Amulette (sur le corps de Bram)", after);
        Assert.DoesNotContain("Portés par des PNJ", after);
        var take = GmAction.Create(WorldActions.PickUpItem, new { item = "Amulette", quantity = 1 });
        Assert.Null(WorldActions.Validate(take, world));
    }

    [Fact]
    public void AnNpcGoneMissing_TookWhatTheyCarried()
    {
        var world = new WorldState { Locations = [new Location { Id = "road", Name = "Route", Description = "Poussiéreuse." }] };
        world.CurrentLocationId = "road";
        world.Npcs.Add(new Npc { Id = "bram", Name = "Bram", Description = "Un colporteur.", Status = NpcStatus.Missing });
        world.CurrentLocation!.Items.Add(new PlacedItem("Amulette", Holder: "Bram"));

        Assert.DoesNotContain("Amulette", GmPrompts.DescribeWorld(world, Language.French, context: []));
    }
}
