using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Where games are kept (<see cref="IDocumentStore"/>) and how saves of older formats are read (<see cref="SaveMigrations"/>).</summary>
public sealed class StorageTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rpg-store-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private static GameSession NewSession()
    {
        var rules = new FakeRules();
        return GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7);
    }

    [Fact]
    public void FileStore_KeepsOneJsonFilePerDocument()
    {
        var store = new FileDocumentStore(_directory);
        Assert.Empty(store.List("games"));
        Assert.Null(store.Read("games", "b"));

        store.Write("games", "b", "{\"n\":1}");
        store.Write("games", "a", "{}");
        store.Write("games", "b", "{\"n\":2}");

        Assert.Equal(["a", "b"], store.List("games").Select(d => d.Id));
        Assert.Equal("{\"n\":2}", store.Read("games", "b"));
        Assert.True(File.Exists(Path.Combine(_directory, "games", "b.json")));
        Assert.Equal(Path.Combine(_directory, "games"), store.Describe("games"));
        Assert.All(store.List("games"), d => Assert.Equal(DateTimeKind.Utc, d.Updated.Kind));
        // Sub-folders (the automatic player's reports) and other files are not documents.
        Directory.CreateDirectory(Path.Combine(_directory, "games", "reports"));
        File.WriteAllText(Path.Combine(_directory, "games", "reports", "c.json"), "{}");
        File.WriteAllText(Path.Combine(_directory, "games", "notes.txt"), "");
        Assert.Equal(2, store.List("games").Count);

        store.Delete("games", "b");
        store.Delete("games", "b");
        Assert.False(store.Exists("games", "b"));
        Assert.Empty(store.List("characters"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("../other")]
    [InlineData("sub/game")]
    [InlineData("a\\b")]
    [InlineData("a\bb")]
    [InlineData("a:b")]
    public void FileStore_RefusesIdsThatAreNotANameInTheCollection(string id)
    {
        var store = new FileDocumentStore(_directory);
        store.Write("games", "other", "{}");

        Assert.False(store.Exists("games", id));
        Assert.Null(store.Read("games", id));
        Assert.Throws<ArgumentException>(() => store.Write("games", id, "{}"));
        Assert.Throws<ArgumentException>(() => store.Delete("games", id));
    }

    [Fact]
    public void ASave_CarriesTheCurrentFormat()
    {
        var json = JsonNode.Parse(GameRepository.Serialize(NewSession()))!.AsObject();

        Assert.Equal(SaveMigrations.Current, json[SaveMigrations.FormatProperty]!.GetValue<int>());
    }

    [Fact]
    public void ASaveWithoutFormat_IsFormat1_AndIsUpgradedWhenRead()
    {
        var json = JsonNode.Parse(GameRepository.Serialize(NewSession()))!.AsObject();
        json.Remove(SaveMigrations.FormatProperty);

        var session = GameRepository.Deserialize(json.ToJsonString());

        Assert.Equal(SaveMigrations.Current, session.Format);
        Assert.Equal("test", session.Id);
    }

    [Fact]
    public void AFormat1Save_HasItsCharacterAndCompanions_TurnedIntoTheParty()
    {
        var json = JsonNode.Parse(GameRepository.Serialize(NewSession()))!.AsObject();
        var hero = json["party"]![0]!["character"]!.DeepClone();
        json.Remove("party");
        json.Remove(SaveMigrations.FormatProperty);
        json["character"] = hero;
        json["companions"] = new JsonArray(new JsonObject
        {
            ["id"] = "bo", ["npcId"] = "bo", ["tactics"] = "healer",
            ["character"] = JsonSerializer.SerializeToNode(new FakeCharacter.State("Bo", 0)),
        });

        var session = GameRepository.Deserialize(json.ToJsonString());

        Assert.Equal(["hero", "bo"], session.Party.Select(m => m.Id));
        Assert.Equal("Ana", session.Character.GetProperty("Name").GetString());
        var companion = Assert.Single(session.Companions);
        Assert.Equal(("bo", "healer"), (companion.NpcId, companion.Tactics));
        Assert.Equal("Bo", companion.Character.GetProperty("Name").GetString());
    }

    [Fact]
    public void AFormat2Save_HasThePlacesTheGmMadeKnown_Known()
    {
        var session = NewSession();
        session.World.Locations.Add(new World.Location { Id = "tour", Name = "Tour", Description = "", Visited = false });
        session.World.Locations.Add(new World.Location { Id = "port", Name = "Port", Description = "", SourceId = "port", Visited = false });
        session.World.Locations.Add(new World.Location { Id = "pont", Name = "Pont", Description = "" });
        var json = JsonNode.Parse(GameRepository.Serialize(session))!.AsObject();
        json[SaveMigrations.FormatProperty] = 2;
        foreach (var location in json["world"]!["locations"]!.AsArray())
            location!.AsObject().Remove("known");

        var world = GameRepository.Deserialize(json.ToJsonString()).World;

        Assert.Equal(["tour"], world.Locations.Where(l => l.Known).Select(l => l.Id));
        Assert.Equal(["pont", "tour"], world.Locations.Where(l => l.InGlossary).Select(l => l.Id).Order());
    }

    [Fact]
    public void Upgrade_AppliesTheStepsFromTheSaveFormat_InOrder()
    {
        Action<JsonObject>[] steps =
        [
            save => save["trace"] = save["trace"]!.GetValue<string>() + "→2",
            save => save["trace"] = save["trace"]!.GetValue<string>() + "→3",
        ];
        var old = new JsonObject { ["trace"] = "1" };
        var middle = new JsonObject { ["format"] = 2, ["trace"] = "2" };
        var current = new JsonObject { ["format"] = 3, ["trace"] = "3" };

        SaveMigrations.Upgrade(old, steps);
        SaveMigrations.Upgrade(middle, steps);
        SaveMigrations.Upgrade(current, steps);

        Assert.Equal("1→2→3", old["trace"]!.GetValue<string>());
        Assert.Equal("2→3", middle["trace"]!.GetValue<string>());
        Assert.Equal("3", current["trace"]!.GetValue<string>());
        Assert.All(new[] { old, middle, current }, save => Assert.Equal(3, save["format"]!.GetValue<int>()));
    }

    [Theory]
    [InlineData("99")]
    [InlineData("0")]
    [InlineData("\"new\"")]
    public void ASaveOfAnUnknownFormat_IsRefused(string format)
    {
        var json = JsonNode.Parse(GameRepository.Serialize(NewSession()))!.AsObject();
        json[SaveMigrations.FormatProperty] = JsonNode.Parse(format);

        Assert.Throws<InvalidDataException>(() => GameRepository.Deserialize(json.ToJsonString()));
    }

    /// <summary>A turn saved with the save from before it can be undone: the game comes back as it was, the player's text with it.</summary>
    [Fact]
    public async Task Undo_PutsTheGameBackAsBeforeItsLastTurns()
    {
        var games = new GameRepository(new FileDocumentStore(_directory));
        var rules = new FakeRules();
        var session = NewSession();
        games.Save(session);
        Assert.False(games.CanUndo(session));
        Assert.Null(games.Undo(session.Id));

        var provider = new Rpg.AI.ScriptedProvider(["{\"narration\": \"Le moulin grince.\", \"actions\": []}", "{\"narration\": \"Le meunier sourit.\", \"actions\": []}",
            "{\"narration\": \"Il pleut.\", \"actions\": []}"]);
        async Task Turn(Func<GameEngine, Task> play)
        {
            var current = games.Find(session.Id);
            var before = GameRepository.Serialize(current);
            int events = current.Log.Count;
            var engine = new GameEngine(current, rules, provider);
            await play(engine);
            games.Save(engine.Session, before, events);
        }
        await Turn(e => e.StartAsync());
        await Turn(e => e.PlayAsync("Je salue le meunier."));
        await Turn(e => e.PlayAsync("Je regarde le ciel."));
        Assert.True(games.CanUndo(games.Find(session.Id)));

        var (game, input) = games.Undo(session.Id)!.Value;
        Assert.Equal("Je regarde le ciel.", input);
        Assert.Equal(1, game.Turn);
        Assert.Equal("Le meunier sourit.", game.Log.OfType<GmNarrated>().Last().Narration);
        Assert.Equal(GameRepository.Serialize(game), GameRepository.Serialize(games.Find(session.Id)));

        // Undone again: back before the opening (no input to give back).
        Assert.Equal("Je salue le meunier.", games.Undo(session.Id)!.Value.Input);
        var (opening, none) = games.Undo(session.Id)!.Value;
        Assert.Null(none);
        Assert.False(opening.IsStarted);
        Assert.Null(games.Undo(session.Id));
    }

    /// <summary>Undo points kept are bounded; a game played on without them (the CLI) cannot be put back to an older turn.</summary>
    [Fact]
    public void Undo_KeepsTheLastTurnsOnly_AndNotOverTurnsSavedWithoutThem()
    {
        var games = new GameRepository(new FileDocumentStore(_directory));
        var session = NewSession();
        for (int i = 0; i < GameRepository.MaxUndo + 3; i++)
        {
            var before = GameRepository.Serialize(session);
            int events = session.Log.Count;
            session.Log.Add(new PlayerActed($"Action {i}"));
            games.Save(session, before, events);
        }
        Assert.Equal(GameRepository.MaxUndo, new FileDocumentStore(_directory).List(Collections.Undo).Count);
        // A turn that logged nothing keeps no undo point.
        games.Save(session, GameRepository.Serialize(session), session.Log.Count);
        Assert.Equal(GameRepository.MaxUndo, new FileDocumentStore(_directory).List(Collections.Undo).Count);

        session.Log.Add(new PlayerActed("Joué ailleurs"));
        games.Save(session);
        Assert.False(games.CanUndo(session));
        Assert.Null(games.Undo(session.Id));
        Assert.Empty(new FileDocumentStore(_directory).List(Collections.Undo));
        Assert.Equal("Joué ailleurs", ((PlayerActed)games.Find(session.Id).Log[^1]).Text);
    }

    [Fact]
    public void DeletingAGame_DeletesItsUndoPoints()
    {
        var games = new GameRepository(new FileDocumentStore(_directory));
        var session = NewSession();
        var before = GameRepository.Serialize(session);
        session.Log.Add(new PlayerActed("Action"));
        games.Save(session, before, 0);
        games.Delete(session);
        Assert.Empty(new FileDocumentStore(_directory).List(Collections.Undo));
    }
}
