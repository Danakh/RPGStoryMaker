using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

public class AdventureTests
{
    private const string Json = """
        // A three-scene adventure: village → (woods | cave) → cave (final).
        {
          "id": "test-adventure",
          "title": { "fr": "Le rat du moulin", "en": "The Mill Rat" },
          "summary": { "fr": "Un rat géant.", "en": "A giant rat." },
          "hook": { "fr": "Le meunier appelle à l'aide.", "en": "The miller calls for help." },
          "background": { "fr": "Le rat vit dans la grotte.", "en": "The rat lives in the cave." },
          "quest": { "title": { "fr": "Chasser le rat", "en": "Hunt the rat" }, "goal": { "fr": "Tuer le rat.", "en": "Kill the rat." } },
          "npcs": [
            { "id": "miller", "name": { "fr": "Jacques", "en": "Jack" }, "description": { "fr": "Le meunier.", "en": "The miller." }, "attitude": "friendly",
              "secret": { "fr": "Il a peur du noir.", "en": "He fears the dark." } }
          ],
          "scenes": [
            { "id": "village", "title": { "fr": "Le village", "en": "The village" }, "goal": { "fr": "Parler au meunier.", "en": "Talk to the miller." },
              "notes": { "fr": "Le meunier explique.", "en": "The miller explains." },
              "location": { "name": { "fr": "Moulin", "en": "Mill" }, "description": { "fr": "Un vieux moulin.", "en": "An old mill." } },
              "npcs": ["miller"],
              "clues": [ { "fr": "Des traces mènent à la grotte.", "en": "Tracks lead to the cave." } ],
              "exits": [
                { "scene": "woods", "when": { "fr": "Il part par les bois.", "en": "They go through the woods." } },
                { "scene": "cave", "when": { "fr": "Il va droit à la grotte.", "en": "They go straight to the cave." } }
              ] },
            { "id": "woods", "title": { "fr": "Les bois", "en": "The woods" }, "goal": { "fr": "Traverser.", "en": "Cross." },
              "notes": { "fr": "Un loup.", "en": "A wolf." },
              "encounters": [ { "description": { "fr": "Le loup.", "en": "The wolf." }, "foes": [ { "creature": "wolf" } ] } ],
              "exits": [ { "scene": "cave", "when": { "fr": "Il sort des bois.", "en": "They leave the woods." } } ] },
            { "id": "cave", "title": { "fr": "La grotte", "en": "The cave" }, "goal": { "fr": "Tuer le rat.", "en": "Kill the rat." },
              "notes": { "fr": "Le rat attaque.", "en": "The rat attacks." },
              "encounters": [ { "description": { "fr": "Le rat.", "en": "The rat." }, "foes": [ { "creature": "rat", "count": 2, "distance": "near" } ] } ],
              "rewards": { "fr": "50 pièces.", "en": "50 coins." } }
          ]
        }
        """;

    private static readonly Adventure Sample = Adventure.Parse(Json);
    private static readonly FakeRules Rules = new() { Adventures = [Sample] };

    private static GameSession NewSession(Language language = Language.French) =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            language, seed: 7, adventure: Sample);

    private static string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });

    private static object Next(string scene) => new { type = "next_scene", scene };

    [Fact]
    public void Sample_IsValid() => Assert.Empty(Sample.Validate(Rules));

    [Fact]
    public void Validate_FindsStructuralErrors()
    {
        var broken = Sample with
        {
            Id = "Bad Id",
            Scenes =
            [
                Sample.Scenes[0] with { Npcs = ["ghost"], Exits = [new AdventureExit("nowhere", LocalizedText.Invariant("x"))] },
                Sample.Scenes[1] with { Encounters = [new AdventureEncounter(LocalizedText.Invariant("x"), [new AdventureFoe("dragon")])] },
                Sample.Scenes[2] with { Exits = [new AdventureExit("woods", LocalizedText.Invariant("x"))] },
            ],
        };

        var errors = broken.Validate(Rules);

        Assert.Contains(errors, e => e.Contains("lowercase slug"));
        Assert.Contains(errors, e => e.Contains("unknown NPC \"ghost\""));
        Assert.Contains(errors, e => e.Contains("unknown scene \"nowhere\""));
        Assert.Contains(errors, e => e.Contains("unknown creature dragon"));
        Assert.Contains(errors, e => e.Contains("no final scene"));
        Assert.Contains(errors, e => e.Contains("woods: unreachable"));
    }

    [Fact]
    public void Parse_RequiresBothLanguages()
    {
        var json = Json.Replace("""{ "fr": "Un rat géant.", "en": "A giant rat." }""", """{ "fr": "Un rat géant." }""");
        Assert.ThrowsAny<Exception>(() => Adventure.Parse(json));
    }

    [Fact]
    public void Create_StartsAtTheFirstScene_WithTheQuest()
    {
        var session = NewSession(Language.English);

        Assert.Equal("test-adventure", session.Adventure!.AdventureId);
        Assert.Equal("village", session.Adventure.SceneId);
        Assert.Equal(["village"], session.Adventure.Visited);
        var quest = Assert.Single(session.World.Quests);
        Assert.Equal("Hunt the rat", quest.Title);
        Assert.Equal(["Kill the rat."], quest.Notes);
    }

    [Fact]
    public async Task Opening_PresentsTheHook_AndThePromptDetailsTheCurrentSceneOnly()
    {
        var provider = new ScriptedProvider([Gm("Le moulin grince.")]);
        var engine = new GameEngine(NewSession(), Rules, provider);

        await engine.StartAsync();

        var request = Assert.Single(provider.Requests);
        var system = request.Messages[0].Content;
        Assert.Contains("## Aventure : Le rat du moulin", system);
        Assert.Contains("Le rat vit dans la grotte.", system);
        Assert.Contains("### Scène en cours : Le village", system);
        Assert.Contains("- Jacques [amical] : Le meunier. Secret : Il a peur du noir.", system);
        Assert.Contains("Des traces mènent à la grotte.", system);
        Assert.Contains("Il part par les bois. → next_scene « Les bois »", system);
        Assert.Contains("next_scene", system);
        Assert.DoesNotContain("Le rat attaque.", system);
        Assert.Contains("Le meunier appelle à l'aide.", request.Messages[1].Content);
        Assert.Contains("Aventure : scène « Le village »", request.Messages[^1].Content);
    }

    [Fact]
    public async Task NextScene_EndsTheSceneAndHasTheGmPresentTheNextOne()
    {
        var provider = new ScriptedProvider([
            Gm("Le moulin grince."),
            Gm("Vous partez vers la grotte.", Next("La grotte")),
            "Résumé du village.",
            Gm("La grotte est sombre.", new { type = "change_location", location = "Grotte", description = "Humide." }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je vais à la grotte.");

        Assert.Equal("cave", engine.Session.Adventure!.SceneId);
        Assert.Equal(["village", "cave"], engine.Session.Adventure.Visited);
        var ended = Assert.Single(engine.Session.Story.Chapters[0].Scenes, s => s.IsEnded);
        Assert.Equal("Le village", ended.Title);
        Assert.Equal("Résumé du village.", ended.Summary);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Aventure : « La grotte »");
        Assert.Equal("La grotte est sombre.", outcome.Outputs.Last(o => o.Kind == GameOutputKind.Narration).Text.French);
        Assert.Single(engine.Session.Log.OfType<AdventureSceneStarted>(), e => e.SceneId == "cave");

        // The new scene is presented with its own notes.
        var last = provider.Requests[^1];
        Assert.Contains("### Scène en cours : La grotte", last.Messages[0].Content);
        Assert.Contains("Le rat attaque.", last.Messages[0].Content);
        Assert.Contains("2 × rat", last.Messages[0].Content);
        Assert.Contains("C'est la dernière scène", last.Messages[0].Content);
        Assert.Contains("Nouvelle scène de l'aventure : « La grotte »", last.Messages[1].Content);
    }

    [Fact]
    public async Task NextScene_TowardAnotherThanAnExit_IsSentBackForCorrection()
    {
        var provider = new ScriptedProvider([
            Gm("Le moulin grince."),
            Gm("Vous partez.", Next("Le village")),
            Gm("Vous restez au moulin."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je reste.");

        Assert.Equal("village", engine.Session.Adventure!.SceneId);
        var correction = provider.Requests[^1].Messages[^1].Content;
        Assert.Contains("« Le village » n'est pas une suite de la scène « Le village »", correction);
        Assert.Contains("« Les bois », « La grotte »", correction);
    }

    [Fact]
    public async Task EndingTheFinalScene_CompletesTheAdventure()
    {
        var provider = new ScriptedProvider([
            Gm("Le moulin grince."),
            Gm("Vous partez vers la grotte.", Next("La grotte")),
            "Résumé du village.",
            Gm("La grotte est sombre."),
            Gm("Le rat est mort, le meunier vous remercie.", new { type = "end_chapter", title = "Le rat du moulin" }),
            "Résumé de la grotte.",
            "Résumé du chapitre.",
            Gm("Une nouvelle journée commence."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je vais à la grotte.");

        var outcome = await engine.PlayAsync("Je rentre au moulin.");

        Assert.True(engine.Session.Adventure!.Completed);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Aventure terminée : « Le rat du moulin »");
        Assert.Single(engine.Session.Log.OfType<AdventureCompleted>());

        // Free play afterwards: the prompt no longer details scenes, next_scene is refused.
        await engine.PlayAsync("Je me repose.");
        var system = provider.Requests[^1].Messages[0].Content;
        Assert.Contains("L'aventure écrite est terminée", system);
        Assert.DoesNotContain("Scène en cours", system);
        Assert.Equal("L'aventure est terminée : il n'y a plus de scène suivante.",
            AdventureActions.Resolve(GmAction.Create("next_scene", new { scene = "Les bois" }), Sample, engine.Session.Adventure).Error?.French);
    }

    [Fact]
    public void Progress_SurvivesSaving()
    {
        var session = NewSession();
        session.Adventure!.SceneId = "woods";
        session.Adventure.Visited.Add("woods");

        var loaded = GameRepository.Deserialize(GameRepository.Serialize(session));

        Assert.Equal("woods", loaded.Adventure!.SceneId);
        Assert.Equal(["village", "woods"], loaded.Adventure.Visited);
        Assert.Equal("woods", new GameEngine(loaded, Rules, new ScriptedProvider([])).Session.Adventure!.SceneId);
    }

    [Fact]
    public void LoadingAGameWhoseAdventureIsGone_Fails()
    {
        var session = NewSession();
        var ex = Assert.Throws<LocalizedException>(() => new GameEngine(session, new FakeRules(), new ScriptedProvider([])));
        Assert.Contains("test-adventure", ex.Text.English);
    }

    [Fact]
    public async Task FreePlay_HasNoAdventureAction()
    {
        var provider = new ScriptedProvider([Gm("Bonjour.")]);
        var session = GameSession.Create("free", "Libre", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 1);
        var engine = new GameEngine(session, Rules, provider);

        await engine.StartAsync();

        Assert.Null(engine.Adventure);
        Assert.DoesNotContain(engine.Actions, a => a.Type == AdventureActions.NextScene);
        Assert.DoesNotContain("## Aventure", provider.Requests[0].Messages[0].Content);
    }
}
