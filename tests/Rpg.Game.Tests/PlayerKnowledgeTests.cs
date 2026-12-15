using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Settings;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>What the player knows of their game: the journal, the world map, the player's notes.</summary>
public class PlayerKnowledgeTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession()
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7);
        var world = session.World;
        world.Locations.Clear();
        world.Locations.Add(new Location { Id = "vale", Name = "Le Val", Description = "Une vallée.", Kind = LocationKind.Region, Secret = "Un dragon dort dessous." });
        world.Locations.Add(new Location { Id = "town", Name = "Moulinet", Description = "Un bourg.", ParentId = "vale",
            Links = [new LocationLink("tower", "une journée"), new LocationLink("lair", "deux jours")] });
        world.Locations.Add(new Location { Id = "tower", Name = "Tour de Ventbrume", Description = "Une tour.", Visited = false, Known = true });
        world.Locations.Add(new Location { Id = "lair", Name = "Antre secret", Description = "L'antre du dragon.", Visited = false });
        world.CurrentLocationId = "town";
        world.Npcs.Add(new Npc { Id = "odile", Name = "Odile", Description = "La mairesse.", Met = true, LocationId = "town", Secret = "Elle trahit le Val." });
        world.Npcs.Add(new Npc { Id = "mage", Name = "Aldric", Description = "Un mage.", LocationId = "tower", Met = false });
        world.Quests.Add(new Quest { Id = "done", Title = "Les rats", Status = QuestStatus.Completed });
        world.Quests.Add(new Quest { Id = "ring", Title = "L'anneau perdu", Notes = ["Odile l'a vu au moulin."] });
        world.Facts.Add(new Fact("L'anneau est en or.", [Fact.QuestSubject("ring")]));
        var chapter = session.Story.Chapters[0];
        chapter.Scenes[0].Summary = "Ana arriva à Moulinet.";
        chapter.Scenes[0].Title = "Arrivée";
        session.Story.StartScene();
        return session;
    }

    [Fact]
    public void TheJournal_ShowsQuestsAndStory_ButNothingTheGmAloneKnows()
    {
        var session = NewSession();

        var journal = PlayerKnowledge.Journal(session);

        Assert.Equal(["L'anneau perdu", "Les rats"], journal.Quests.Select(q => q.Title));
        Assert.Equal(["L'anneau est en or."], journal.Quests[0].Facts);
        Assert.Equal(["Odile l'a vu au moulin."], journal.Quests[0].Notes);
        var scenes = Assert.Single(journal.Chapters).Scenes;
        Assert.Equal("Ana arriva à Moulinet.", scenes[0].Summary);
        Assert.Null(scenes[1].Summary);
        Assert.DoesNotContain(journal.Glossary.Npcs, n => n.Name == "Aldric");
        Assert.DoesNotContain(journal.Glossary.Places, p => p.Name == "Antre secret");
        var text = JsonSerializer.Serialize(journal);
        Assert.DoesNotContain("dragon", text);
        Assert.DoesNotContain("trahit", text);
    }

    [Fact]
    public void TheMap_HoldsKnownPlacesAndTheWaysBetweenThem()
    {
        var map = PlayerKnowledge.Map(NewSession());

        Assert.Equal(["vale", "town", "tower"], map.Places.Select(p => p.Id));
        Assert.Equal("town", map.Here);
        Assert.Equal("vale", map.Places.Single(p => p.Id == "town").Within);
        Assert.False(map.Places.Single(p => p.Id == "tower").Visited);
        // The way to the unknown lair is not drawn, nor nesting as a way.
        var way = Assert.Single(map.Ways);
        Assert.Equal(("tower", "town", "une journée"), (way.From, way.To, way.Travel));
    }

    [Fact]
    public async Task TheStory_TellsWhatThePlayerSaw_InMarkdown()
    {
        var session = NewSession();
        var provider = new ScriptedProvider([JsonSerializer.Serialize(new { narration = "Le bourg dort.\n# Pas un titre", actions = Array.Empty<object>() })]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.PlayAsync("Je regarde *autour*.");

        var story = PlayerKnowledge.Story(session, "Ana");
        var brief = PlayerKnowledge.Story(session, "Ana", details: false);

        Assert.StartsWith("# Test\n", story.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("*Avec Ana", story);
        Assert.Contains("> **Ana** — Je regarde \\*autour\\*.", story);
        Assert.Contains("Le bourg dort.\n\\# Pas un titre", story.ReplaceLineEndings("\n"));
        Assert.DoesNotContain("dragon", story);
        Assert.DoesNotContain("trahit", story);
        Assert.True(brief.Length <= story.Length);
    }

    [Fact]
    public async Task Notes_AreWrittenChangedAndRemoved_AndTheGmNeverReadsThem()
    {
        var session = NewSession();
        var provider = new ScriptedProvider([JsonSerializer.Serialize(new { narration = "Le bourg.", actions = Array.Empty<object>() })]);
        var engine = new GameEngine(session, Rules, provider);

        PlayerKnowledge.WriteNote(session, null, "Méfiance envers Odile.");
        PlayerKnowledge.WriteNote(session, null, "Acheter des torches.");
        PlayerKnowledge.WriteNote(session, 1, "Acheter de l'huile.");
        await engine.PlayAsync("Je regarde autour.");
        var notes = PlayerKnowledge.WriteNote(session, 0, "");

        Assert.Equal(["Acheter de l'huile."], notes.Select(n => n.Text));
        Assert.DoesNotContain(provider.Requests.SelectMany(r => r.Messages), m => m.Content.Contains("Méfiance", StringComparison.Ordinal));
        Assert.Throws<LocalizedException>(() => PlayerKnowledge.WriteNote(session, null, "  "));
        Assert.Throws<LocalizedException>(() => PlayerKnowledge.WriteNote(session, 5, "x"));
        Assert.Throws<LocalizedException>(() => PlayerKnowledge.WriteNote(session, null, new string('a', PlayerKnowledge.MaxNoteLength + 1)));
    }

    [Fact]
    public void Notes_AreKeptInTheSave()
    {
        var session = NewSession();
        PlayerKnowledge.WriteNote(session, null, "Une note.");
        var store = new Storage.MemoryDocumentStore("test");
        var games = new GameRepository(store);
        games.Save(session);

        Assert.Equal("Une note.", Assert.Single(games.Find(session.Id).Story.Notes).Text);
    }
}
