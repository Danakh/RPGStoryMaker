using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Game.Storage;

namespace Rpg.Game.Tests;

/// <summary>An adventure written for a world refers to the world's places and NPCs by id instead of redefining them.</summary>
public sealed class WorldReferenceTests : IDisposable
{
    private const string WorldJson = """
        {
          "id": "vale",
          "title": { "fr": "Le Val", "en": "The Vale" },
          "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Un val paisible.", "en": "A quiet vale." },
          "locations": [
            { "id": "town", "kind": "settlement", "name": { "fr": "Moulinet", "en": "Millton" }, "description": { "fr": "Un bourg.", "en": "A town." } },
            { "id": "inn", "kind": "building", "parent": "town", "name": { "fr": "L'auberge", "en": "The inn" }, "description": { "fr": "Bruyante.", "en": "Noisy." } }
          ],
          "npcs": [
            { "id": "mayor", "name": { "fr": "Odile", "en": "Odile" }, "description": { "fr": "La mairesse.", "en": "The mayor." }, "location": "town",
              "secret": { "fr": "Elle doit de l'argent.", "en": "She owes money." } },
            { "id": "brute", "name": { "fr": "Brac", "en": "Brac" }, "description": { "fr": "Un fier-à-bras.", "en": "A bully." }, "creature": "wolf" }
          ]
        }
        """;

    private const string AdventureJson = """
        {
          "id": "debts",
          "world": "vale",
          "title": { "fr": "Les dettes", "en": "Debts" },
          "summary": { "fr": "Des dettes.", "en": "Debts." },
          "hook": { "fr": "Accroche.", "en": "Hook." },
          "background": { "fr": "Fond.", "en": "Background." },
          "npcs": [ { "id": "kid", "name": { "fr": "Lou", "en": "Lou" }, "description": { "fr": "Un gamin.", "en": "A kid." } } ],
          "scenes": [
            { "id": "a", "title": { "fr": "A", "en": "A" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." },
              "place": "inn", "npcs": ["mayor", "kid"],
              "encounters": [ { "name": { "fr": "Bagarre", "en": "Brawl" }, "description": { "fr": "Brac frappe.", "en": "Brac hits." },
                "foes": [ { "creature": "wolf", "npc": "brute" }, { "creature": "rat", "count": 2 } ] } ],
              "exits": [ { "scene": "b", "when": { "fr": "Il part.", "en": "They leave." } } ] },
            { "id": "b", "title": { "fr": "B", "en": "B" }, "goal": { "fr": "Fin.", "en": "End." }, "notes": { "fr": "Notes.", "en": "Notes." } }
          ]
        }
        """;

    private static readonly WorldDefinition World = JsonSerializer.Deserialize<WorldDefinition>(WorldJson, Adventure.JsonOptions)!;
    private static readonly Adventure Debts = Adventure.Parse(AdventureJson);
    private static readonly FakeRules Rules = new() { Adventures = [Debts], Worlds = [World] };

    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-world-reference-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    private static WorldDefinition? Worlds(string id) => id == World.Id ? World : null;

    private static Adventure Edit(Func<JsonElement, object> change) =>
        Adventure.Parse(JsonSerializer.Serialize(change(JsonDocument.Parse(AdventureJson).RootElement)));

    private static IReadOnlyList<string> Errors(Adventure adventure) => adventure.Validate(Rules, Worlds);

    [Fact]
    public void References_ToTheWorld_AreValid()
    {
        Assert.Empty(Errors(Debts));
        // Without the worlds, the references cannot be checked.
        Assert.Contains("debts: the world \"vale\" was not given to check the references.", Debts.Validate(Rules));
    }

    [Fact]
    public void BrokenReferences_AreReported()
    {
        static Adventure WithScene(string sceneJson, string? world = "vale", string npcs = """[ { "id": "kid", "name": { "fr": "Lou", "en": "Lou" }, "description": { "fr": "Un gamin.", "en": "A kid." } } ]""") =>
            Adventure.Parse($$"""
                { "id": "x", {{(world is null ? "" : $"\"world\": \"{world}\",")}} "title": { "fr": "X", "en": "X" }, "summary": { "fr": "X", "en": "X" },
                  "hook": { "fr": "X", "en": "X" }, "background": { "fr": "X", "en": "X" }, "npcs": {{npcs}},
                  "scenes": [ { "id": "a", "title": { "fr": "A", "en": "A" }, "goal": { "fr": "X", "en": "X" }, "notes": { "fr": "X", "en": "X" }, {{sceneJson}} } ] }
                """);

        Assert.Contains("x/a: unknown place \"tower\" in the world \"vale\".", Errors(WithScene("\"place\": \"tower\"")));
        Assert.Contains("x/a: unknown NPC \"ghost\".", Errors(WithScene("\"npcs\": [\"ghost\"]")));
        Assert.Contains("x/a: the place \"inn\" refers to a world, but the adventure names no \"world\".", Errors(WithScene("\"place\": \"inn\"", world: null)));
        Assert.Contains("x/a: unknown NPC \"mayor\" (a world's NPCs can be referred to only when the adventure names its \"world\").",
            Errors(WithScene("\"npcs\": [\"mayor\"]", world: null)));
        Assert.Contains("x/a: a scene has either a \"place\" of the world or a \"location\" of its own, not both.",
            Errors(WithScene("""  "place": "inn", "location": { "name": { "fr": "Ici", "en": "Here" }, "description": { "fr": "X", "en": "X" } }""")));
        Assert.Contains("x: unknown world \"atlantis\".", Errors(WithScene("\"npcs\": []", world: "atlantis")));
        Assert.Contains("x: the NPC \"mayor\" is the world's: refer to it by id in the scenes instead of redefining it.",
            Errors(WithScene("\"npcs\": []", npcs: """[ { "id": "mayor", "name": { "fr": "Odile", "en": "Odile" }, "description": { "fr": "X", "en": "X" } } ]""")));
        Assert.Contains("x: the NPC \"odile\" has the name of the world's NPC \"mayor\" (fr): refer to \"mayor\" instead.",
            Errors(WithScene("\"npcs\": []", npcs: """[ { "id": "odile", "name": { "fr": "Odile", "en": "Odile" }, "description": { "fr": "X", "en": "X" } } ]""")));
        var foes = Errors(WithScene("""  "encounters": [ { "description": { "fr": "X", "en": "X" }, "foes": [ { "creature": "wolf", "npc": "nobody" }, { "creature": "wolf", "count": 2, "npc": "brute" } ] } ]"""));
        Assert.Contains("x/a: the foe wolf is the unknown NPC \"nobody\".", foes);
        Assert.Contains("x/a: the foe NPC \"brute\" must have a count of 1.", foes);
        Assert.Contains("x/a: the foe NPC \"brute\" is a wolf in the world, not a rat.",
            Errors(WithScene("""  "encounters": [ { "description": { "fr": "X", "en": "X" }, "foes": [ { "creature": "rat", "npc": "brute" } ] } ]""")));
    }

    [Fact]
    public void ACampaign_PlaysOnlyAdventuresOfItsWorld()
    {
        var other = World with { Id = "other" };
        var campaign = new CampaignDefinition
        {
            Id = "c", World = "other", Title = new("C", "C"), Summary = new("C", "C"), Adventures = ["debts"],
        };

        Assert.Contains("c: the adventure \"debts\" is written for the world \"vale\".", campaign.Validate(other, id => id == "debts" ? Debts : null, Rules));
        Assert.Empty((campaign with { World = "vale" }).Validate(World, id => id == "debts" ? Debts : null, Rules));
    }

    [Fact]
    public void Bind_GivesTheScenesTheWorldsPlacesAndNpcs()
    {
        var bound = Debts.Bind(new ResolvedSetting(World, null));

        var scene = bound.FindScene("a")!;
        Assert.Equal("L'auberge", scene.Location!.Name.French);
        Assert.Equal("Noisy.", scene.Location.Description.English);
        var mayor = bound.FindNpc("mayor")!;
        Assert.True(mayor.FromWorld);
        Assert.Equal("She owes money.", mayor.Secret!.English);
        Assert.True(bound.FindNpc("brute")!.FromWorld);
        Assert.False(bound.FindNpc("kid")!.FromWorld);
        // The written adventure is untouched; an adventure without references is not copied.
        Assert.Null(Debts.FindScene("a")!.Location);
        var plain = Edit(root => new { id = "plain", title = root.GetProperty("title"), summary = root.GetProperty("summary"), hook = root.GetProperty("hook"),
            background = root.GetProperty("background"), scenes = new[] { root.GetProperty("scenes")[1] } });
        Assert.Same(plain, plain.Bind(new ResolvedSetting(World, null)));
    }

    [Fact]
    public void AnAdventureAlone_IsPlayedInItsWorld()
    {
        var library = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("test"));

        var (setting, adventure) = library.Setup(null, null, "debts");

        Assert.Equal("vale", setting!.World!.Id);
        Assert.Equal("debts", adventure!.Id);
        Assert.Throws<LocalizedException>(() => new SettingLibrary(new FakeRules { Adventures = [Debts], Worlds = [World, World with { Id = "other" }] }, new Rpg.Storage.SavesDatabase(_saves).Space("test"))
            .Setup("other", null, "debts"));
    }

    [Fact]
    public void ThePrompt_DescribesTheScenesWorldPlaceAndNpcs_WithTheirState()
    {
        var (setting, adventure) = new SettingLibrary(Rules, new Rpg.Storage.SavesDatabase(_saves).Space("test")).Setup(null, null, "debts");
        var session = GameSession.Create("g", "G", Rules, Ana, Language.French, seed: 1, adventure: adventure, setting: setting);
        var engine = new GameEngine(session, Rules, new ScriptedProvider([]));

        string Prompt() => GmPrompts.System(session, Rules, Ana, WorldActions.Definitions(Language.French), engine.Adventure);

        Assert.Contains("Lieu : L'auberge — Bruyante. (change_location avec ce nom)", Prompt());
        Assert.Contains("- Odile (PNJ du monde) [indifférent] : La mairesse. Secret : Elle doit de l'argent.", Prompt());
        Assert.Contains("- Lou [indifférent] : Un gamin.", Prompt());
        Assert.Contains("Brac — 1 × wolf", Prompt());

        session.World.FindNpc("Odile")!.Status = NpcStatus.Dead;
        session.World.FindNpc("Brac")!.Status = NpcStatus.Dead;

        Assert.Contains("- Odile (PNJ du monde) [indifférent, mort] : La mairesse.", Prompt());
        // A dead NPC no longer fights: the planned fight goes on without them.
        Assert.DoesNotContain("Brac — 1 × wolf", Prompt());
        Assert.Equal(["2 × rat"], AdventureActions.Foes(engine.Adventure!, engine.Adventure!.FindScene("a")!.Encounters[0], session.Adventure!, session.World)
            .Select(f => $"{f.Count} × {f.Creature}"));
    }

    [Fact]
    public void AKilledNpc_IsRecordedDead_EvenWhenNotIntroducedYet()
    {
        var bound = Debts.Bind(new ResolvedSetting(World, null));
        var world = WorldState.From(new ResolvedSetting(World, null), Language.French);

        var brute = AdventureActions.NpcState(bound, world, "Brac");
        var kid = AdventureActions.NpcState(bound, world, "Lou");

        Assert.Equal("brute", brute!.SourceId);
        Assert.Equal("Un gamin.", kid!.Description);
        Assert.Contains(kid, world.Npcs);
        Assert.Null(AdventureActions.NpcState(bound, world, "Personne"));
    }

    private static IPlayerCharacter Ana => Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0)));
}
