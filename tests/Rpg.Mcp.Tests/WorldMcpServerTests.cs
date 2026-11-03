using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Tests;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Mcp.Tests;

/// <summary>The read-only MCP server over a game's world: lookups for a GM that can call tools.</summary>
public class WorldMcpServerTests
{
    private static readonly WorldDefinition Vale = JsonSerializer.Deserialize<WorldDefinition>("""
        {
          "id": "vale", "title": { "fr": "Le Val", "en": "The Vale" }, "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Paisible.", "en": "Quiet." },
          "locations": [
            { "id": "town", "kind": "settlement", "name": { "fr": "Moulinet", "en": "Millton" }, "description": { "fr": "Un bourg.", "en": "A town." },
              "links": [ { "to": "mill", "travel": { "fr": "dix minutes", "en": "ten minutes" } } ] },
            { "id": "mill", "name": { "fr": "Le vieux moulin", "en": "The old mill" }, "description": { "fr": "Sa roue grince.", "en": "Its wheel creaks." },
              "secret": { "fr": "Une trappe sous la meule.", "en": "A trapdoor under the millstone." } },
            { "id": "city", "name": { "fr": "Cité lointaine", "en": "Far City" }, "description": { "fr": "Loin.", "en": "Far." } }
          ],
          "npcs": [
            { "id": "mayor", "name": { "fr": "Odile", "en": "Odile" }, "description": { "fr": "La mairesse.", "en": "The mayor." }, "location": "town",
              "secret": { "fr": "Elle doit de l'argent.", "en": "She owes money." },
              "relations": [ { "npc": "miller", "relation": { "fr": "son frère", "en": "her brother" } } ] },
            { "id": "miller", "name": { "fr": "Bastien le meunier", "en": "Bastien the Miller" }, "description": { "fr": "Le meunier.", "en": "The miller." }, "location": "mill" }
          ],
          "facts": [ { "fr": "Le pont est tombé.", "en": "The bridge fell." } ]
        }
        """, Adventure.JsonOptions)!;

    private static readonly FakeRules Rules = new() { Worlds = [Vale] };

    private static GameSession Game()
    {
        var ana = Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0)));
        var session = GameSession.Create("g", "G", Rules, ana, Language.French, seed: 1, setting: new GameSetting { World = Vale });
        var world = session.World;
        world.CurrentLocationId = "town";
        WorldActions.Apply(GmAction.Create(WorldActions.NpcTold, new { name = "Odile", info = "Le moulin est hanté." }), world, 1, 2);
        WorldActions.Apply(GmAction.Create(WorldActions.RecordFact, new { fact = "La roue s'arrête la nuit.", about = "Le vieux moulin" }), world, 1);
        return session;
    }

    [Fact]
    public async Task Protocol_OffersReadOnlyLookups()
    {
        var session = Game();
        await using var client = await ContentMcpServerTests.Client.StartAsync((input, output, token) => WorldMcpServer.RunAsync(() => session, input, output, token));

        var initialize = await client.RequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2025-06-18",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
        });
        Assert.Equal(WorldMcpServer.Name, initialize["serverInfo"]!["name"]!.GetValue<string>());
        await client.NotifyAsync("notifications/initialized");

        var tools = (await client.RequestAsync("tools/list"))["tools"]!.AsArray();
        Assert.Equal(["find_route", "list_known", "lookup_location", "lookup_npc", "search_facts"], tools.Select(t => t!["name"]!.GetValue<string>()).Order());
        Assert.All(tools, t => Assert.True(t!["annotations"]!["readOnlyHint"]!.GetValue<bool>()));

        var npc = await client.RequestAsync("tools/call", new JsonObject { ["name"] = "lookup_npc", ["arguments"] = new JsonObject { ["name"] = "odile" } });
        Assert.Contains("Le moulin est hanté (scène 2)", npc["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void LookupNpc_GivesEverything_AndFindsByAWordOfTheName()
    {
        var tools = new WorldTools(Game);

        var odile = tools.LookupNpc("Odile");
        Assert.Contains("Secret (MJ) : Elle doit de l'argent.", odile);
        Assert.Contains("Liens : Bastien le meunier (son frère).", odile);
        Assert.Contains("(pas encore rencontré)", tools.LookupNpc("Bastien"));
        var error = Assert.Throws<McpException>(() => tools.LookupNpc("Gaspard"));
        Assert.Contains("Voir list_known", error.Message);
    }

    [Fact]
    public void LookupLocation_GivesTheWaysThePeopleAndTheFacts()
    {
        var text = new WorldTools(Game).LookupLocation("moulin");

        Assert.Contains("Le vieux moulin (pas encore visité) : Sa roue grince.", text);
        Assert.Contains("Secret (MJ) : Une trappe sous la meule.", text);
        Assert.Contains("Accès : Moulinet (dix minutes)", text);
        Assert.Contains("PNJ : Bastien le meunier", text);
        Assert.Contains("- La roue s'arrête la nuit. [Le vieux moulin]", text);
    }

    [Fact]
    public void FindRoute_AndSearchFacts()
    {
        var tools = new WorldTools(Game);

        Assert.Equal("Moulinet → Le vieux moulin (dix minutes)", tools.FindRoute("Le vieux moulin"));
        Assert.Equal("Aucun chemin connu de Moulinet à Cité lointaine.", tools.FindRoute("Cité lointaine"));
        Assert.Equal("- La roue s'arrête la nuit. [Le vieux moulin]", tools.SearchFacts("moulin"));
        Assert.Equal("- Le pont est tombé.", tools.SearchFacts("pont"));
        Assert.Equal("Aucun fait trouvé.", tools.SearchFacts("dragon"));
        Assert.Contains("Lieux : Moulinet (ici), Le vieux moulin (pas visité), Cité lointaine (pas visité)", tools.ListKnown());
    }

    /// <summary>The engine offers the tools to the GM (not for narration-only answers) and tells it how to use them.</summary>
    [Fact]
    public async Task TheEngine_GivesTheGmTheWorldTools()
    {
        var spec = new Rpg.AI.McpServerSpec(WorldMcpServer.Name, "rpg", ["mcp", "world", "g"]);
        var provider = new Rpg.AI.ScriptedProvider([JsonSerializer.Serialize(new { narration = "Vous êtes à Moulinet.", actions = Array.Empty<object>() })]);
        var engine = new GameEngine(Game(), Rules, provider, options: new GameEngineOptions { WorldTools = [spec] });

        await engine.PlayAsync("Je regarde.");

        Assert.Equal([spec], provider.Requests[0].McpServers);
        // The stable start of the system prompt (rules, actions) is marked for prompt caching: it ends at the character sheet.
        var system = provider.Requests[0].Messages[0].Content;
        Assert.StartsWith("## Personnage du joueur", system[provider.Requests[0].StableSystemPrefix!.Value..]);
        Assert.Contains("lookup_npc, lookup_location, find_route, search_facts", provider.Requests[0].Messages[0].Content);
        var without = new Rpg.AI.ScriptedProvider([JsonSerializer.Serialize(new { narration = "…", actions = Array.Empty<object>() })]);
        await new GameEngine(Game(), Rules, without).PlayAsync("Je regarde.");
        Assert.Empty(without.Requests[0].McpServers);
        Assert.DoesNotContain("lookup_npc", without.Requests[0].Messages[0].Content);
    }
}
