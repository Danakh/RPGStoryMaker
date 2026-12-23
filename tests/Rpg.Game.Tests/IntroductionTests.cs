using System.Text.Json;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The people of the hero's introduction (family, summoner), written by the author model before the opening.</summary>
public class IntroductionTests
{
    private static readonly HeroOrigin Summoned = new(HeroOriginKind.Summoned, "une prêtresse, contre la peste");

    private static readonly string Opening =
        JsonSerializer.Serialize(new { narration = "Tout commence.", actions = Array.Empty<object>(), remaining = Array.Empty<string>(), suggestions = new[] { "Regarder autour de moi" } });

    private static object Person(string name, string tie, string place = "", bool alive = true, string secret = "") =>
        new { name, tie, description = "Des mains calleuses.", attitude = "amical", place, alive, secret };

    private static string People(params object[] people) => JsonSerializer.Serialize(new { people, story = "Ana a grandi au moulin." });

    private static GameEngine Engine(HeroOrigin? origin, ILlmProvider gm, ILlmProvider author, bool write = true, GameSession? session = null)
    {
        var rules = new FakeRules();
        session ??= Session(origin);
        return new GameEngine(session, rules, new ModelSet(gm, author: author), new GameEngineOptions { WriteIntroduction = write });
    }

    private static GameSession Session(HeroOrigin? origin)
    {
        var rules = new FakeRules();
        var character = JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0, Origin: origin));
        var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(character), Language.French, seed: 7);
        session.World.Locations.Add(new Location { Id = "moulin", Name = "Le Moulin", Description = "Un moulin." });
        session.World.Npcs.Add(new Npc { Id = "ysaline", Name = "Ysaline", Description = "Une prêtresse.", Met = false });
        return session;
    }

    [Theory]
    [InlineData(HeroOriginKind.Native)]
    [InlineData(HeroOriginKind.Reincarnated)]
    public async Task Family_IsAddedToTheWorld_BeforeTheOpening(HeroOriginKind kind)
    {
        var gm = new ScriptedProvider([Opening]);
        var author = new ScriptedProvider([People(Person("Mira", "sa mère", "Le Moulin", secret: "Elle doute."), Person("Toru", "son père", alive: false))]);
        var engine = Engine(new HeroOrigin(kind), gm, author);

        await engine.StartAsync();

        var mother = engine.Session.World.FindNpc("Mira")!;
        Assert.True(mother.Met);
        Assert.Equal("moulin", mother.LocationId);
        Assert.Equal(NpcAttitude.Friendly, mother.Attitude);
        Assert.Equal("Lien avec Ana : sa mère. Des mains calleuses.", mother.Description);
        Assert.Equal("Elle doute.", mother.Secret);
        Assert.Equal(NpcStatus.Dead, engine.Session.World.FindNpc("Toru")!.Status);
        // Canon: never folded with the facts of the older chapters.
        Assert.Contains(engine.Session.World.Facts, f => f.Chapter == 0 && f.Subjects.Count == 0 && f.Text.Contains("Mira (sa mère), Toru (son père, mort)"));
        Assert.Contains(engine.Session.World.Facts, f => f.Text == "Ana a grandi au moulin.");
        // The GM's very first call knows them.
        var prompt = string.Join("\n", Assert.Single(gm.Requests).Messages.Select(m => m.Content));
        Assert.Contains("La famille du personnage existe déjà dans le monde : Mira (sa mère)", prompt);
        Assert.Contains("- Mira [", prompt);
        Assert.Single(author.Requests);
    }

    [Fact]
    public async Task Summoner_AlreadyInTheWorld_KeepsTheirRecord()
    {
        var author = new ScriptedProvider([People(Person("Ysaline", "la prêtresse qui l'a invoquée"))]);
        var engine = Engine(Summoned, new ScriptedProvider([Opening]), author);

        await engine.StartAsync();

        var summoner = Assert.Single(engine.Session.World.Npcs);
        Assert.True(summoner.Met);
        Assert.Equal("Une prêtresse.", summoner.Description);
        Assert.Equal("Lien avec Ana : la prêtresse qui l'a invoquée", Assert.Single(summoner.Notes));
        Assert.Contains("une prêtresse, contre la peste", author.Requests[0].Messages[0].Content);
    }

    [Theory]
    [InlineData("Ysaline", "")]          // someone of the world is no parent
    [InlineData("Ana", "")]              // the hero's own name
    [InlineData("Mira", "Nulle Part")]   // an invented place
    public async Task WrongAnswer_IsCorrected(string name, string place)
    {
        var author = new ScriptedProvider([People(Person(name, "sa mère", place)), People(Person("Mira", "sa mère"))]);
        var engine = Engine(new HeroOrigin(HeroOriginKind.Native), new ScriptedProvider([Opening]), author);

        await engine.StartAsync();

        Assert.Equal(2, author.Requests.Count);
        Assert.Equal(["Ysaline", "Mira"], engine.Session.World.Npcs.Select(n => n.Name));
    }

    [Fact]
    public async Task FailedAuthor_OnlyWarns()
    {
        var engine = Engine(Summoned, new ScriptedProvider([Opening]), new ScriptedProvider(["rien", "toujours rien"]));

        var outcome = await engine.StartAsync();

        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Warning);
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Narration);
        Assert.Single(engine.Session.World.Npcs);
    }

    [Fact]
    public async Task HeroWithoutPeople_AsksNothing()
    {
        foreach (var (origin, write) in new (HeroOrigin?, bool)[] { (null, true), (new HeroOrigin(HeroOriginKind.Transported, "un champ"), true), (Summoned, false) })
        {
            var author = new ScriptedProvider([]);
            await Engine(origin, new ScriptedProvider([Opening]), author, write).StartAsync();
            Assert.Empty(author.Requests);
        }
    }

    /// <summary>The people are written, then the opening fails: the game is not started, and they are not written twice.</summary>
    [Fact]
    public async Task OpeningAskedAgain_KeepsThePeopleWritten()
    {
        var session = Session(new HeroOrigin(HeroOriginKind.Native));
        var author = new ScriptedProvider([People(Person("Mira", "sa mère"))]);
        await Assert.ThrowsAnyAsync<Exception>(() => Engine(null, new ScriptedProvider([]), author, session: session).StartAsync());
        var reloaded = GameRepository.Deserialize(GameRepository.Serialize(session));
        Assert.False(reloaded.IsStarted);

        var again = new ScriptedProvider([]);
        await Engine(null, new ScriptedProvider([Opening]), again, session: reloaded).StartAsync();

        Assert.Empty(again.Requests);
        Assert.Single(reloaded.World.Npcs, n => n.Name == "Mira");
    }
}
