using System.Text.Json;
using Rpg.AI;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// A scene written by the author model when the player leaves the adventure's frame ("scene" = out of the frame): added to
/// the game's copy of the adventure with its way back, played like any scene, bounded by the rule system; without a scene,
/// the character stays where they are.
/// </summary>
public class GeneratedSceneTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    private const string Inn = "L'auberge du Saule Penché";

    private static string Gm(string narration, string scene) =>
        JsonSerializer.Serialize(new { narration, actions = Array.Empty<object>(), scene, check = "aucun", fight = "aucun", rewards = Array.Empty<string>(), intents = Array.Empty<string>(), remaining = Array.Empty<string>(), suggestions = new[] { "regarder autour de soi" } });

    private static string Scene(int xp, string exit = "forest") => JsonSerializer.Serialize(new
    {
        id = "anything",
        title = "Le vieux moulin en amont",
        goal = "Fouiller le moulin abandonné en amont du hameau.",
        notes = "Un moulin en ruine, des traces de petits pieds nus : les gobelins y cachent du grain. Rien sur Tobie ici ; la piste mène vers la colline.",
        location = new { name = "Vieux moulin", description = "Une ruine moussue au bord de l'eau." },
        plannedRewards = new[] { new { label = "Cachette des gobelins trouvée", grants = new object[] { new { type = "award_xp", amount = xp } } } },
        exits = new[] { new { scene = exit, when = "Le personnage suit la piste vers la colline." } },
    });

    private static (GameEngine Engine, ScriptedProvider Gm, ScriptedProvider Author) Start(bool generate, params string[] authorAnswers) =>
        Start(
        [
            Gm("Vous entrez dans l'auberge.", Inn),
            Gm("Vous remontez la rivière vers le vieux moulin.", AdventureActions.OffScriptLabel.French),
            Gm("Le moulin se dresse devant vous.", "Le vieux moulin en amont"),
            Gm("Vous restez à l'auberge.", Inn),
        ], generate, authorAnswers);

    private static (GameEngine Engine, ScriptedProvider Gm, ScriptedProvider Author) Start(string[] gmAnswers, bool generate, string[] authorAnswers)
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, null, "willowford-shrine");
        var session = GameSession.Create("gen", "Gen", Rules, Rules.Characters(new Rpg.Game.Storage.MemoryDocumentStore()).Load("Thorin"), Language.French, 2,
            adventure: adventure, setting: setting);
        var gm = new ScriptedProvider(gmAnswers);
        var author = new ScriptedProvider(authorAnswers);
        var summaries = new ScriptedProvider(Enumerable.Repeat("Résumé.", 10));
        var engine = new GameEngine(session, Rules, new ModelSet(gm, summaries, author), new GameEngineOptions { GenerateScenes = generate });
        return (engine, gm, author);
    }

    [Fact]
    public async Task OutOfTheFrame_TheAuthorWritesADetour_WithItsWayBack()
    {
        var (engine, gm, author) = Start(true, Scene(10));
        await engine.StartAsync();
        // The "scene" field offers the way out of the frame, and the reminder says when.
        var schema = gm.Requests[0].JsonSchema!.Schema.GetRawText();
        Assert.Contains("hors du cadre", schema); // JSON escapes the accents

        await engine.PlayAsync("Je remonte la rivière jusqu'au vieux moulin abandonné.");

        var progress = engine.Session.Adventure!;
        Assert.Equal("generated-1", progress.SceneId);
        var copy = engine.Session.Setting!.FindAdventure("willowford-shrine")!;
        var written = copy.FindScene("generated-1")!;
        Assert.Equal("Le vieux moulin en amont", written.Title.French);
        // Ways: from the inn to it (the player's intent), from it back to the inn and on to the forest.
        Assert.Contains(copy.FindScene("inn")!.Exits, e => e.Scene == "generated-1" && e.When.French.Contains("vieux moulin"));
        Assert.Contains(written.Exits, e => e.Scene == "inn");
        Assert.Contains(written.Exits, e => e.Scene == "forest");
        Assert.Contains(engine.Session.Log.OfType<SceneGenerated>(), e => e.SceneId == "generated-1");
        // The inn's planned rewards are not lost by the detour.
        Assert.Empty(engine.Session.Log.OfType<RewardsForgone>());
        // The author read the adventure and the intent; the shipped adventure is untouched.
        Assert.Contains("Grisk", author.Requests[0].Messages[^1].Content);
        Assert.Contains("vieux moulin abandonné", author.Requests[0].Messages[^1].Content);
        Assert.Null(Rules.Adventures.Single(a => a.Id == "willowford-shrine").FindScene("generated-1"));

        // Saved and loaded back with its scene.
        var back = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(engine.Session)), Rules, gm);
        Assert.Equal("Le vieux moulin en amont", back.Adventure!.FindScene("generated-1")!.Title.French);
    }

    /// <summary>The way to the scene was an empty text: the game could be saved, not read again (bench of 2026-12-29).</summary>
    [Fact]
    public async Task OutOfTheFrame_BeforeThePlayerSaysAnything_TheGameCanStillBeReadAgain()
    {
        var (engine, gm, _) = Start(
        [
            Gm("Vous remontez la rivière vers le vieux moulin.", AdventureActions.OffScriptLabel.French),
            Gm("Le moulin se dresse devant vous.", "Le vieux moulin en amont"),
        ], true, [Scene(10)]);
        await engine.StartAsync();

        Assert.Equal("generated-1", engine.Session.Adventure!.SceneId);
        var back = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(engine.Session)), Rules, gm);
        Assert.Contains(back.Adventure!.FindScene("inn")!.Exits, e => e.Scene == "generated-1" && e.When.French.Contains("Le vieux moulin en amont"));
    }

    [Fact]
    public async Task AScene_BeyondTheDetoursBounds_IsSentBack()
    {
        var (engine, _, author) = Start(true, Scene(5000), Scene(10));
        await engine.StartAsync();

        await engine.PlayAsync("Je remonte la rivière jusqu'au vieux moulin abandonné.");

        Assert.Equal(2, author.Requests.Count);
        Assert.Contains("5000 PX", author.Requests[1].Messages[^1].Content);
        Assert.Equal("generated-1", engine.Session.Adventure!.SceneId);
        Assert.NotEmpty(GeneratedScenes.Guide([1]).French);
    }

    [Fact]
    public async Task ADetour_ThatSkipsScenes_IsSentBack()
    {
        // From the inn, the ruins are two scenes away (past the Bramble Path): the detour may only lead to the inn or the forest.
        var (engine, _, author) = Start(true, Scene(10, exit: "ruins"), Scene(10));
        await engine.StartAsync();

        await engine.PlayAsync("Je remonte la rivière jusqu'au vieux moulin abandonné.");

        Assert.Contains("Sorties possibles de la nouvelle scène : inn (L'auberge du Saule Penché), forest (Le sentier des Ronces)", author.Requests[0].Messages[^1].Content);
        Assert.Equal(2, author.Requests.Count);
        Assert.Contains("la sortie vers « ruins » saute des scènes de l'aventure : seulement vers « inn », « forest »", author.Requests[1].Messages[^1].Content);
        Assert.Equal("generated-1", engine.Session.Adventure!.SceneId);
    }

    [Fact]
    public async Task WithoutAScene_TheCharacterStays_AndTheGmImprovises()
    {
        var (engine, _, _) = Start(true, "pas du JSON", "toujours pas");
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je remonte la rivière jusqu'au vieux moulin abandonné.");

        Assert.Equal("inn", engine.Session.Adventure!.SceneId);
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Warning && o.Text.French.Contains("Aucune scène"));
        Assert.Null(engine.Session.Setting!.FindAdventure("willowford-shrine")!.FindScene("generated-1"));
    }

    [Fact]
    public async Task InTheFinalScene_OutOfTheFrameIsNotOffered()
    {
        // A detour adds an exit to the scene it leaves: from the final scene the adventure would have no final scene left.
        var (engine, gm, _) = Start(true);
        var adventure = engine.Session.Setting!.FindAdventure("willowford-shrine")!;
        engine.Session.Adventure!.SceneId = adventure.Scenes.First(s => s.IsFinal).Id;
        await engine.StartAsync();
        Assert.DoesNotContain("hors du cadre", gm.Requests[0].JsonSchema!.Schema.GetRawText());
    }

    [Fact]
    public async Task WithoutTheOption_OutOfTheFrameIsNotOffered()
    {
        var (engine, gm, _) = Start(false);
        await engine.StartAsync();
        Assert.DoesNotContain("hors du cadre", gm.Requests[0].JsonSchema!.Schema.GetRawText());
    }
}
