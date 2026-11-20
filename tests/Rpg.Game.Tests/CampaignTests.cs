using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>A campaign chains its adventures: the end of one ends the chapter, then the next one starts.</summary>
public class CampaignTests
{
    private const string WorldJson = """
        {
          "id": "vale",
          "title": { "fr": "Le Val", "en": "The Vale" },
          "summary": { "fr": "Une vallée.", "en": "A valley." },
          "description": { "fr": "Un val paisible.", "en": "A quiet vale." },
          "locations": [ { "id": "town", "kind": "settlement", "name": { "fr": "Moulinet", "en": "Millton" }, "description": { "fr": "Un bourg.", "en": "A town." } } ]
        }
        """;

    private const string CampaignJson = """
        {
          "id": "vale-saga",
          "world": "vale",
          "title": { "fr": "La saga du Val", "en": "The Vale Saga" },
          "summary": { "fr": "Deux aventures.", "en": "Two adventures." },
          "start": "town",
          "adventures": ["first", "second", "third"]
        }
        """;

    private static Adventure OneScene(string id, string fr, string en, string scene) => Adventure.Parse($$"""
        {
          "id": "{{id}}",
          "title": { "fr": "{{fr}}", "en": "{{en}}" },
          "summary": { "fr": "Résumé.", "en": "Summary." },
          "hook": { "fr": "Accroche de {{fr}}.", "en": "Hook of {{en}}." },
          "background": { "fr": "Fond.", "en": "Background." },
          "quest": { "title": { "fr": "Quête {{fr}}", "en": "Quest {{en}}" }, "goal": { "fr": "Réussir.", "en": "Succeed." } },
          "scenes": [ { "id": "only", "title": { "fr": "{{scene}}", "en": "{{scene}}" }, "goal": { "fr": "But.", "en": "Goal." }, "notes": { "fr": "Notes.", "en": "Notes." } } ]
        }
        """);

    private static readonly Adventure First = OneScene("first", "Le rat", "The rat", "Le moulin");
    private static readonly Adventure Second = OneScene("second", "Le loup", "The wolf", "La forêt");
    private static readonly Adventure Third = OneScene("third", "Le dragon", "The dragon", "La montagne");
    private static readonly FakeRules Rules = new() { Adventures = [First, Second, Third] };

    private static GameSession NewGame(Adventure? start = null, Adventure? first = null)
    {
        var setting = new GameSetting
        {
            World = JsonSerializer.Deserialize<WorldDefinition>(WorldJson, Adventure.JsonOptions),
            Campaign = JsonSerializer.Deserialize<CampaignDefinition>(CampaignJson, Adventure.JsonOptions),
            Adventures = [first ?? First, Second, Third],
        };
        return GameSession.Create("saga", "Saga", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 5, adventure: start, setting: setting);
    }

    private static string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });

    private static string GmIn(string scene, string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions, scene });

    [Fact]
    public void Setting_GivesTheNextAdventureAndThePosition()
    {
        var setting = NewGame().Setting!;

        Assert.Equal("second", setting.NextAdventure("first", [])!.Id);
        Assert.Equal("third", setting.NextAdventure("first", ["second"])!.Id);
        Assert.Null(setting.NextAdventure("third", []));
        Assert.Equal((2, 3), setting.CampaignPosition("second"));
        Assert.Null(new GameSetting { Adventures = [First] }.NextAdventure("first", []));
    }

    [Fact]
    public async Task TheAdventuresOwnCompanions_StayBehindWhenItEnds()
    {
        var withBoy = First with
        {
            Npcs = [new AdventureNpc { Id = "toby", Name = new("Tobie", "Toby"), Description = new("Un garçon.", "A boy."), Attitude = Rpg.Game.World.NpcAttitude.Friendly }],
        };
        var provider = new ScriptedProvider([
            GmIn("Le moulin", "Le moulin grince.",
                new { type = "create_npc", name = "Tobie", description = "Un garçon.", attitude = "amical" },
                new { type = "npc_follow", name = "Tobie", party = "rejoint le personnage" }),
            GmIn("(fin de l'aventure)", "Le rat s'enfuit pour de bon."),
            Gm("Le meunier vous remercie."),
            "Résumé du moulin.",
            "Résumé du chapitre du rat.",
            GmIn("La forêt", "Quelques jours plus tard, des hurlements montent de la forêt."),
        ]);
        var engine = new GameEngine(NewGame(first: withBoy), Rules, provider);
        await engine.StartAsync();
        Assert.True(engine.Session.World.FindNpc("Tobie")!.Following);

        var outcome = await engine.PlayAsync("Je chasse le rat.");

        Assert.Equal("second", engine.Session.Adventure!.AdventureId);
        var toby = engine.Session.World.FindNpc("Tobie")!;
        Assert.False(toby.Following);
        Assert.Equal("town", toby.LocationId);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Tobie quitte le personnage (reste à : Moulinet)");
    }

    [Fact]
    public async Task ConcludingAnAdventure_StartsTheNextOneInANewChapter()
    {
        var provider = new ScriptedProvider([
            GmIn("Le moulin", "Le moulin grince."),
            GmIn("(fin de l'aventure)", "Le rat s'enfuit pour de bon."),
            Gm("Le meunier vous remercie."),
            "Résumé du moulin.",
            "Résumé du chapitre du rat.",
            GmIn("La forêt", "Quelques jours plus tard, des hurlements montent de la forêt."),
        ]);
        var engine = new GameEngine(NewGame(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je chasse le rat.");

        Assert.Equal("second", engine.Session.Adventure!.AdventureId);
        Assert.Equal("only", engine.Session.Adventure.SceneId);
        Assert.False(engine.Session.Adventure.Completed);
        Assert.Same(Second, engine.Adventure);
        Assert.Equal(["first"], engine.Session.CompletedAdventures);
        Assert.Equal(["Quête Le rat", "Quête Le loup"], engine.Session.World.Quests.Select(q => q.Title));
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Aventure terminée : « Le rat »");
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Fin du chapitre « Le rat ».");
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Nouvelle aventure : « Le loup »");
        Assert.Equal("Quelques jours plus tard, des hurlements montent de la forêt.", outcome.Outputs.Last(o => o.Kind == GameOutputKind.Narration).Text.French);
        Assert.Equal("second", Assert.Single(engine.Session.Log.OfType<AdventureStarted>()).AdventureId);
        Assert.Equal(2, engine.Session.Story.Chapters.Count);
        Assert.True(engine.Session.Story.Chapters[0].IsEnded);

        var opening = provider.Requests[^1];
        Assert.Contains("la campagne continue avec l'aventure « Le loup ». Accroche : Accroche de Le loup.", opening.Messages[^1].Content);
        // Days pass between two adventures: the character recovered, the GM is told.
        Assert.Equal(1, ((FakeCharacter)engine.Character).Current.Downtimes);
        Assert.Contains("Entre les deux aventures, le personnage a récupéré : Ana se repose.", opening.Messages[^1].Content);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Ana se repose.");
        Assert.Contains(engine.Session.Log.OfType<ActionApplied>(), e => e.Type == GameEngine.DowntimeType);
        Assert.Contains("Aventures de la campagne : 1. Le rat (terminée) ; 2. Le loup (en cours) ; 3. Le dragon (à venir)", opening.Messages[0].Content);
        Assert.Contains("La for", opening.JsonSchema!.Schema.GetRawText()); // "ê" is escaped
        Assert.DoesNotContain("Le moulin", opening.JsonSchema.Schema.GetRawText());

        // Saved and reloaded: the game goes on with the second adventure.
        var loaded = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(engine.Session)), Rules, new ScriptedProvider([]));
        Assert.Equal("second", loaded.Adventure!.Id);
        Assert.Equal(["first"], loaded.Session.CompletedAdventures);
    }

    [Fact]
    public async Task TheNextAdventuresOpening_MovesTheClockOnToTheHourItsTextSays()
    {
        var nightfall = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [OpeningConditions.TimeField] = "tombée de la nuit", ["narration"] = "Des hurlements montent de la forêt au crépuscule.",
            ["actions"] = Array.Empty<object>(), ["scene"] = "La forêt",
        });
        var provider = new ScriptedProvider([
            GmIn("Le moulin", "Le moulin grince."),
            GmIn("(fin de l'aventure)", "Le rat s'enfuit pour de bon."),
            Gm("Le meunier vous remercie."),
            "Résumé du moulin.",
            "Résumé du chapitre du rat.",
            nightfall,
        ]);
        var engine = new GameEngine(NewGame(), Rules, provider);
        await engine.StartAsync();
        // The game's own opening offered the field too; not answered, the clock stays at 8 am.
        Assert.Contains($"\"{OpeningConditions.TimeField}\"", provider.Requests[0].JsonSchema!.Schema.GetRawText());
        Assert.Equal(GameTime.StartMinutes, engine.Session.Story.Time);

        await engine.PlayAsync("Je chasse le rat.");

        Assert.Contains($"\"{OpeningConditions.TimeField}\"", provider.Requests[^1].JsonSchema!.Schema.GetRawText());
        // A day of downtime, then on to the next nightfall: day 2 at 8 pm.
        Assert.Equal(GameTime.MinutesPerDay + 20 * 60, engine.Session.Story.Time);
        Assert.Contains(engine.Session.Log.OfType<ActionApplied>(), e => e.Type == GameEngine.OpeningType && e.Note.French.StartsWith("Moment : jour 2, soir (vers 20 h)."));
        Assert.Equal(engine.Session.Story.Time, GameRepository.Deserialize(GameRepository.Serialize(engine.Session)).Story.Time);
    }

    [Fact]
    public async Task EndingTheFinalScene_EndsTheChapter_BeforeTheNextAdventure()
    {
        var provider = new ScriptedProvider([
            GmIn("Le moulin", "Le moulin grince."),
            GmIn("Le moulin", "Le rat est mort.", new { type = "end_scene", title = "La fin du rat" }),
            "Résumé du moulin.",
            "Résumé du chapitre du rat.",
            GmIn("La forêt", "La forêt vous attend."),
        ]);
        var engine = new GameEngine(NewGame(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("J'écrase le rat.");

        Assert.Equal("second", engine.Session.Adventure!.AdventureId);
        var chapter = engine.Session.Story.Chapters[0];
        Assert.True(chapter.IsEnded);
        Assert.Equal("Le rat", chapter.Title);
        Assert.Equal("Résumé du chapitre du rat.", chapter.Summary);
        Assert.Single(chapter.Scenes); // the empty scene after the GM's scene end is dropped
        Assert.Equal(2, engine.Session.Story.Chapters.Count);
        Assert.Equal(2, engine.Session.Story.CurrentScene.Number);
    }

    [Fact]
    public async Task AfterTheLastAdventure_TheGameGoesOnAsFreePlay()
    {
        var provider = new ScriptedProvider([
            GmIn("La montagne", "Le dragon dort."),
            GmIn("(fin de l'aventure)", "Le dragon est vaincu."),
            Gm("Le Val est sauvé."),
            "Résumé de la montagne.",
            "Résumé du chapitre du dragon.",
            Gm("Vous vous reposez."),
        ]);
        var engine = new GameEngine(NewGame(Third), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("J'attaque le dragon.");

        Assert.Equal("third", engine.Session.Adventure!.AdventureId);
        Assert.True(engine.Session.Adventure.Completed);
        Assert.Empty(engine.Session.Log.OfType<AdventureStarted>());
        await engine.PlayAsync("Je me repose.");
        Assert.Contains("L'aventure écrite est terminée", provider.Requests[^1].Messages[0].Content);
    }
}
