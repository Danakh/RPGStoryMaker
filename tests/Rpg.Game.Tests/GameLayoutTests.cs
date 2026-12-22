using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Storage;

namespace Rpg.Game.Tests;

/// <summary>How a saved game is laid out (<see cref="GameLayout"/>): a short state, and entries written once.</summary>
public sealed class GameLayoutTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rpg-layout-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private static readonly FakeRules Rules = new();

    /// <summary>A game with the content of a campaign, none of its adventures being followed (scenes then end when the GM says so); "Le meunier ment." is only in that content.</summary>
    private static GameSession NewSession()
    {
        static Adventure Adventure(string id) => new()
        {
            Id = id, Title = LocalizedText.Invariant(id), Summary = LocalizedText.Invariant(id), Hook = LocalizedText.Invariant("Accroche."),
            Background = LocalizedText.Invariant("Le meunier ment."),
            Scenes = [new AdventureScene { Id = "a", Title = LocalizedText.Invariant("Le moulin"), Goal = LocalizedText.Invariant("But."), Notes = LocalizedText.Invariant("Notes.") }],
        };
        var world = new WorldDefinition { Id = "vale", Title = LocalizedText.Invariant("Le Val"), Summary = LocalizedText.Invariant("Une vallée."), Description = LocalizedText.Invariant("Un val.") };
        var campaign = new CampaignDefinition { Id = "shadows", World = "vale", Title = LocalizedText.Invariant("Ombres"), Summary = LocalizedText.Invariant("Des ombres."),
            Hook = LocalizedText.Invariant("Un appel."), Background = LocalizedText.Invariant("Fond."), Adventures = ["one", "two"] };
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7,
            adventure: null, setting: new GameSetting { World = world, Campaign = campaign, Adventures = [Adventure("one"), Adventure("two")] });
        session.Adventure = null;
        return session;
    }

    private static string Answer(string narration, string actions = "") => $"{{\"narration\": \"{narration}\", \"actions\": [{actions}]}}";

    /// <summary>One turn as the web plays it: the game read from its save, played, saved with its undo point.</summary>
    private static async Task Turn(GameRepository games, string input, params string[] answers)
    {
        var session = games.Find("test");
        var before = games.Checkpoint(session);
        var engine = new GameEngine(session, Rules, new ScriptedProvider(answers));
        await engine.PlayAsync(input);
        games.Save(engine.Session, before);
        // What was saved is what was played.
        Assert.Equal(GameRepository.Serialize(engine.Session), GameRepository.Serialize(games.Find("test")));
    }

    private static List<string> Kinds(IDocumentStore store) =>
        [.. store.ReadEntries(Collections.Games, "test").Select(e => JsonNode.Parse(e)!).Select(e => (string?)e["part"] ?? "event")];

    [Fact]
    public async Task ATurn_WritesTheState_AndWhatIsNewOnly()
    {
        var store = new MemoryDocumentStore();
        var games = new GameRepository(store);
        games.Save(NewSession());
        Assert.Equal(["world", "campaign", "adventure", "adventure"], Kinds(store));

        await Turn(games, "Je salue le meunier.", Answer("Le meunier grogne."));
        await Turn(games, "Je pars.", Answer("La route est longue.", "{\"type\": \"end_scene\", \"title\": \"Au moulin\"}"), "Ana a vu le meunier.");
        await Turn(games, "Je marche.", Answer("Il pleut."));

        var state = store.Read(Collections.Games, "test")!;
        Assert.DoesNotContain("Le meunier ment.", state);
        Assert.DoesNotContain("Le meunier grogne.", state);
        Assert.Contains("Ana a vu le meunier.", state);
        // Once: the scene being played is not written again as the current one.
        Assert.Equal(2, state.Split("Il pleut.").Length);
        Assert.Equal(["world", "campaign", "adventure", "adventure", "scene"], Kinds(store).Where(k => k != "event"));

        // The whole game as one JSON, as the steps of the formats read it.
        var whole = GameLayout.Whole(state, store.ReadEntries(Collections.Games, "test"));
        Assert.Equal(GameRepository.Serialize(games.Find("test")), GameRepository.Serialize(GameRepository.FromNode(whole)));
    }

    [Fact]
    public async Task UndoingATurn_TakesItsEntriesAway()
    {
        var store = new MemoryDocumentStore();
        var games = new GameRepository(store);
        games.Save(NewSession());
        await Turn(games, "Je salue le meunier.", Answer("Le meunier grogne."));
        var before = GameRepository.Serialize(games.Find("test"));
        int entries = store.CountEntries(Collections.Games, "test");

        // A turn that ends the scene and adds a scene to the adventure (as a scene generated in play does).
        var session = games.Find("test");
        var checkpoint = games.Checkpoint(session);
        session.Setting!.Adventures[0] = session.Setting.Adventures[0] with { Title = LocalizedText.Invariant("Détour") };
        var engine = new GameEngine(session, Rules, new ScriptedProvider([Answer("Adieu.", "{\"type\": \"end_scene\", \"title\": \"Au moulin\"}"), "Ana est partie."]));
        await engine.PlayAsync("Je pars.");
        games.Save(session, checkpoint);
        Assert.Equal(["world", "campaign", "adventure", "adventure", "adventure", "scene"], Kinds(store).Where(k => k != "event"));
        Assert.Equal(["Détour", "two"], games.Find("test").Setting!.Adventures.Select(a => a.Title.French));

        Assert.Equal("Je pars.", games.Undo("test")!.Value.Input);

        Assert.Equal(before, GameRepository.Serialize(games.Find("test")));
        Assert.Equal(entries, store.CountEntries(Collections.Games, "test"));
        // The turn played again is written over the undone one.
        await Turn(games, "Je reste.", Answer("La nuit tombe.", "{\"type\": \"end_scene\", \"title\": \"La nuit\"}"), "Ana est restée.");
        Assert.Equal("Je reste.", games.Undo("test")!.Value.Input);
        Assert.Equal("Je salue le meunier.", games.Undo("test")!.Value.Input);
    }

    /// <summary>A save of format 3 (its content and past exchanges in the state, only events as entries) is read, undone, then written as this version does.</summary>
    [Fact]
    public async Task AGameOfAnOlderFormat_IsPlayedOn()
    {
        var store = new MemoryDocumentStore();
        void WriteFormat3(string collection, string id, GameSession session, IReadOnlyList<string> events)
        {
            var state = JsonNode.Parse(GameRepository.Serialize(session))!.AsObject();
            state.Remove("log");
            state["format"] = 3;
            store.Write(collection, id, state.ToJsonString(), null, 0, events);
        }
        var session = NewSession();
        await new GameEngine(session, Rules, new ScriptedProvider([Answer("Adieu.", "{\"type\": \"end_scene\", \"title\": \"Au moulin\"}"), "Ana est partie."])).PlayAsync("Je pars.");
        WriteFormat3(Collections.Undo, $"test.000001.{session.Log.Count}.{session.Log.Count + 1}", session, []);
        var older = GameRepository.Serialize(session);
        session.Log.Add(new PlayerActed("Je marche."));
        WriteFormat3(Collections.Games, "test", session, [.. JsonNode.Parse(GameRepository.Serialize(session))!["log"]!.AsArray().Select(e => e!.ToJsonString())]);
        var games = new GameRepository(store);

        Assert.Equal(GameRepository.Serialize(session), GameRepository.Serialize(games.Find("test")));
        Assert.True(games.CanUndo(games.Find("test")));
        Assert.Equal("Je marche.", games.Undo("test")!.Value.Input);
        Assert.Equal(older, GameRepository.Serialize(games.Find("test")));

        await Turn(games, "Je reviens.", Answer("Le meunier grogne."));
        Assert.Equal(["world", "campaign", "adventure", "adventure", "scene"], Kinds(store).Where(k => k != "event"));
        Assert.Equal("Je reviens.", games.Undo("test")!.Value.Input);
        Assert.Equal(older, GameRepository.Serialize(games.Find("test")));
        Assert.False(games.CanUndo(games.Find("test")));
    }

    /// <summary>What a save leaves out is computed from the rest: everything that is read back is written.</summary>
    [Fact]
    public void ASave_LeavesOutWhatIsComputed_NothingElse()
    {
        var plain = new JsonSerializerOptions(GameRepository.JsonOptions) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        var seen = new HashSet<Type>();
        void Check(Type type)
        {
            if (!seen.Add(type))
                return;
            var whole = plain.GetTypeInfo(type);
            foreach (var derived in whole.PolymorphismOptions?.DerivedTypes ?? [])
                Check(derived.DerivedType);
            if (whole.ElementType is { } element)
                Check(element);
            var written = GameRepository.JsonOptions.GetTypeInfo(type).Properties.Select(p => p.Name).ToHashSet();
            foreach (var property in whole.Properties)
            {
                bool readBack = property.Set is not null || property.AssociatedParameter is not null;
                Assert.True(readBack == written.Contains(property.Name), $"{type.Name}.{property.Name}");
                if (readBack)
                    Check(property.PropertyType);
            }
        }
        Check(typeof(GameSession));
        Assert.True(seen.Count > 100);
    }

    /// <summary>Two programs on the same saves: the last one to save has its game whole, never a mix of the two.</summary>
    [Fact]
    public void AGameSavedElsewhereSince_IsWrittenWhole()
    {
        var games = new GameRepository(new SavesDatabase(_directory).Space("test"));
        var elsewhere = new GameRepository(new SavesDatabase(_directory).Space("test"));
        games.Save(NewSession());
        var here = games.Find("test");
        var before = games.Checkpoint(here);
        var there = elsewhere.Find("test");
        there.Log.Add(new PlayerActed("Ailleurs"));
        there.Log.Add(new PlayerActed("Encore ailleurs"));
        elsewhere.Save(there);

        here.Log.Add(new PlayerActed("Ici"));
        games.Save(here, before);

        Assert.Equal(GameRepository.Serialize(here), GameRepository.Serialize(elsewhere.Find("test")));
        Assert.False(games.CanUndo(here));
    }
}
