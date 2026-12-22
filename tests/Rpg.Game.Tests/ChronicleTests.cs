using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Chronicle;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The world chronicle: scenes traced by the engine, each game's chronicle, archived when it is deleted, the links across games.</summary>
public class ChronicleTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession(string id, ulong seed = 7)
    {
        var session = GameSession.Create(id, $"Partie {id}", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: seed);
        var world = session.World;
        world.Locations.Clear();
        world.Locations.Add(new Location { Id = "town", SourceId = "town", Name = "Moulinet", Description = "Un bourg." });
        world.Locations.Add(new Location { Id = "inn", SourceId = "inn", Name = "Auberge du Saule", Description = "Une auberge.", ParentId = "town" });
        world.Locations.Add(new Location { Id = "lair", SourceId = "lair", Name = "Antre secret", Description = "L'antre.", Visited = false, Secret = "Un dragon dort." });
        world.CurrentLocationId = "inn";
        world.Npcs.Add(new Npc { Id = "odile", SourceId = "odile", Name = "Odile", Description = "La mairesse.", Met = true, LocationId = "town", Secret = "Elle trahit le Val." });
        world.Npcs.Add(new Npc { Id = "brann", SourceId = "brann", Name = "Brann", Description = "L'aubergiste.", Met = true, LocationId = "inn" });
        world.Npcs.Add(new Npc { Id = "mage", Name = "Aldric", Description = "Un mage.", LocationId = "lair", Met = false });
        return session;
    }

    private static string Answer(string narration) => JsonSerializer.Serialize(new { narration, actions = Array.Empty<object>() });

    [Fact]
    public async Task TheEngine_TracesWhereEachSceneTookPlace_AndWhoWasThere()
    {
        var session = NewSession("g");
        var engine = new GameEngine(session, Rules, new ScriptedProvider([Answer("Brann essuie un verre.")]));

        await engine.PlayAsync("Je salue l'aubergiste.");

        var scene = session.Story.CurrentScene;
        Assert.Equal(["inn"], scene.Places);
        // Odile lives in town, not at the inn; Aldric was never met.
        Assert.Equal(["brann"], scene.People);
    }

    [Fact]
    public void AGamesChronicle_OutlivesTheGame()
    {
        var store = new MemoryDocumentStore();
        var repository = new GameRepository(store);
        var session = NewSession("g");
        var scene = session.Story.CurrentScene;
        scene.Title = "La veillée";
        scene.Summary = "Ana écouta Brann parler de l'Antre secret.";
        scene.Places.Add("inn");
        scene.People.Add("brann");
        session.Story.StartScene();
        repository.Save(session);

        var games = new ChronicleArchive(store).Load("free")!.Games;
        var game = Assert.Single(games);
        Assert.False(game.Deleted);
        var archived = game.Chronicle.Scenes[0];
        Assert.Equal(["inn"], archived.Places);
        Assert.Equal(["brann"], archived.People);
        // Named in the summary: the lair, a place the player now heard of.
        Assert.Equal(["lair"], archived.NamedPlaces);

        repository.Delete(session);
        Assert.True(Assert.Single(new ChronicleArchive(store).Load("free")!.Games).Deleted);
    }

    [Fact]
    public void ASavedGame_IsReadFromItsSave_NotFromAChronicleKeptBefore()
    {
        var store = new MemoryDocumentStore();
        var session = NewSession("g");
        var repository = new GameRepository(store);
        repository.Save(session);
        // Earlier versions wrote the chronicle of a game at each save: deleting the game writes the same document.
        repository.Delete(session);
        session.Turn = 3;
        repository.Save(session);

        var game = Assert.Single(new ChronicleArchive(store).Load("free")!.Games);

        Assert.Equal(("g", 3), (game.Chronicle.GameId, game.Chronicle.Turn));
        Assert.False(game.Deleted);
    }

    [Fact]
    public void ANewGameReusingADeletedGamesId_KeepsBothChronicles()
    {
        var store = new MemoryDocumentStore();
        var repository = new GameRepository(store);
        var first = NewSession("g", seed: 1);
        repository.Save(first);
        repository.Delete(first);
        repository.Save(NewSession("g", seed: 2));

        var games = new ChronicleArchive(store).Load("free")!.Games;

        Assert.Equal(2, games.Count);
        Assert.Single(games, g => g.Deleted);
    }

    [Fact]
    public void APlace_IsLinkedAcrossGames_ToItsPeopleAndScenes()
    {
        var store = new MemoryDocumentStore();
        var repository = new GameRepository(store);
        foreach (var id in new[] { "a", "b" })
        {
            var session = NewSession(id);
            var scene = session.Story.CurrentScene;
            scene.Title = $"Soirée {id}";
            scene.Summary = $"Ana but avec Brann ({id}).";
            scene.Places.Add("inn");
            scene.People.Add("brann");
            session.Story.StartScene();
            repository.Save(session);
        }
        var chronicle = new ChronicleArchive(store).Load("free")!;

        // The town holds the inn: the scenes at the inn took place in town too.
        var town = Assert.Single(chronicle.Places("Moulinet", ChronicleView.GameMaster));
        Assert.Equal(2, town.Count);
        Assert.All(town, t => Assert.Single(t.ScenesHere));
        Assert.All(town, t => Assert.Equal(["Odile"], t.Inhabitants.Select(p => p.Name)));

        var brann = Assert.Single(chronicle.People("brann", ChronicleView.GameMaster, game: "a"));
        Assert.Equal("Auberge du Saule", Assert.Single(brann).Place!.Name);
        Assert.Single(Assert.Single(brann).ScenesWith);
        Assert.Equal(2, chronicle.Search("Brann", ChronicleView.Player).Count);
    }

    [Fact]
    public void ThePlayersView_KnowsNeitherSecretsNorUnknownEntities()
    {
        var store = new MemoryDocumentStore();
        new GameRepository(store).Save(NewSession("g"));
        var chronicle = new ChronicleArchive(store).Load("free")!;

        Assert.Empty(chronicle.Places("Antre secret", ChronicleView.Player));
        Assert.Empty(chronicle.People("Aldric", ChronicleView.Player));
        Assert.Single(chronicle.Places("Antre secret", ChronicleView.GameMaster));
        var odile = Assert.Single(Assert.Single(chronicle.People("Odile", ChronicleView.Player)));
        Assert.NotNull(odile.Glossary);
        Assert.DoesNotContain("trahit", JsonSerializer.Serialize(odile.Glossary));
    }

    [Fact]
    public void TheWorldKey_IsTheWorldsId_ElseTheAdventures()
    {
        var session = GameSession.Create("w", "W", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French,
            seed: 1, setting: new GameSetting { World = new WorldDefinition { Id = "vale", Title = new("Le Val", "The Vale"), Summary = new("Une vallée.", "A valley."), Description = new("Paisible.", "Quiet.") } });

        Assert.Equal("vale", GameChronicle.WorldKey(session));
        Assert.Equal(GameChronicle.FreeGames, GameChronicle.WorldKey(NewSession("g")));
    }
}
