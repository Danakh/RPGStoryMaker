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
    [InlineData("a\b")]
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
}
