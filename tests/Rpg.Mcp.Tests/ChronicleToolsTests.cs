using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Game.Tests;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Mcp.Tests;

/// <summary>The world chronicle's MCP tools: what the games of a world left there, from the player's or the GM's view.</summary>
public class ChronicleToolsTests
{
    private static readonly WorldDefinition Vale = JsonSerializer.Deserialize<WorldDefinition>("""
        {
          "id": "vale", "title": { "fr": "Le Val", "en": "The Vale" }, "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Paisible.", "en": "Quiet." },
          "locations": [
            { "id": "town", "kind": "settlement", "name": { "fr": "Moulinet", "en": "Millton" }, "description": { "fr": "Un bourg.", "en": "A town." } },
            { "id": "mill", "name": { "fr": "Le vieux moulin", "en": "The old mill" }, "description": { "fr": "Sa roue grince.", "en": "Its wheel creaks." },
              "parent": "town", "secret": { "fr": "Une trappe sous la meule.", "en": "A trapdoor under the millstone." } }
          ],
          "npcs": [
            { "id": "mayor", "name": { "fr": "Odile", "en": "Odile" }, "description": { "fr": "La mairesse.", "en": "The mayor." }, "location": "town",
              "secret": { "fr": "Elle doit de l'argent.", "en": "She owes money." } },
            { "id": "miller", "name": { "fr": "Bastien", "en": "Bastien" }, "description": { "fr": "Le meunier.", "en": "The miller." }, "location": "mill" }
          ]
        }
        """, Adventure.JsonOptions)!;

    private static readonly FakeRules Rules = new() { Worlds = [Vale] };

    /// <summary>Two games in the Vale: in one, Ana met Odile in town; in the other (deleted), Bob met no one.</summary>
    private static MemoryDocumentStore Store()
    {
        var store = new MemoryDocumentStore();
        var repository = new GameRepository(store);
        var ana = GameSession.Create("ana", "La geste d'Ana", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 1, setting: new GameSetting { World = Vale });
        ana.World.CurrentLocationId = "town";
        ana.World.LocationById("town")!.Visited = true;
        ana.World.FindNpc("Odile")!.Met = true;
        var scene = ana.Story.CurrentScene;
        scene.Title = "Le conseil";
        scene.Summary = "Odile confia ses craintes au sujet du Moulin.";
        scene.Places.Add("town");
        scene.People.Add("mayor");
        ana.Story.StartScene();
        repository.Save(ana);

        var bob = GameSession.Create("bob", "Bob au Val", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Bob", 0))),
            Language.French, seed: 2, setting: new GameSetting { World = Vale });
        repository.Save(bob);
        repository.Delete(bob);
        return store;
    }

    [Fact]
    public void WorldsAndGames_ListWhatWasPlayed()
    {
        var tools = new ChronicleTools(Store());

        Assert.Equal("- vale (Le Val): 2 game(s), 1 ended scene(s)", tools.Worlds());
        var games = tools.Games("vale");
        Assert.Contains("\"La geste d'Ana\" [ana]", games);
        Assert.Contains("\"Bob au Val\" [bob]", games);
        Assert.Contains("deleted", games);
        Assert.Contains("Now at: Moulinet", games);
    }

    [Fact]
    public void APlace_ShowsItsPeopleAndScenes_AndItsSecretToTheGmOnly()
    {
        var tools = new ChronicleTools(Store());

        var gm = tools.Place("Moulinet", "Le Val", game: "ana");
        Assert.Contains("## Moulinet (content id town)", gm);
        Assert.Contains("People there: Odile", gm);
        Assert.Contains("Contains: Le vieux moulin", gm);
        Assert.Contains("Chapter 1, scene 1 \"Le conseil\"", gm);
        Assert.Contains("with Odile", gm);
        Assert.Contains("Secret (GM): Une trappe sous la meule.", tools.Place("moulin", "vale"));
        // The mill is named in the scene's summary.
        Assert.Contains("Scenes naming it:", tools.Place("moulin", "vale", game: "ana"));

        var player = tools.Place("Moulinet", "vale", view: "player");
        Assert.Contains("People met there: Odile", player);
        Assert.DoesNotContain("trappe", player + tools.Search("moulin", "vale", "player"));
        Assert.DoesNotContain("Bob au Val", player);
    }

    [Fact]
    public void APerson_ShowsTheirSecretToTheGmOnly()
    {
        var tools = new ChronicleTools(Store());

        Assert.Contains("Secret (GM): Elle doit de l'argent.", tools.Person("Odile", "vale", game: "ana"));
        Assert.DoesNotContain("argent", tools.Person("Odile", "vale", view: "player"));
        Assert.StartsWith("No NPC named \"Bastien\" known to the player", tools.Person("Bastien", "vale", view: "player"));
        Assert.Throws<McpException>(() => tools.Person("Odile", "nowhere"));
        Assert.Throws<McpException>(() => tools.Person("Odile", "vale", view: "everyone"));
    }

    [Fact]
    public async Task TheWorldServer_OffersTheChronicleOfItsGamesWorld()
    {
        var store = Store();
        var repository = new GameRepository(store);
        await using var client = await ContentMcpServerTests.Client.StartAsync((input, output, token) =>
            WorldMcpServer.RunAsync(() => repository.Find("ana"), input, output, token, store));
        await client.RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
        });
        await client.NotifyAsync("notifications/initialized");

        var tools = (await client.RequestAsync("tools/list"))["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.Contains("chronicle_place", tools);
        var odile = await client.RequestAsync("tools/call", new JsonObject { ["name"] = "chronicle_person", ["arguments"] = new JsonObject { ["name"] = "Odile" } });
        Assert.Contains("Elle doit de l'argent.", odile["content"]![0]!["text"]!.GetValue<string>());
    }
}
