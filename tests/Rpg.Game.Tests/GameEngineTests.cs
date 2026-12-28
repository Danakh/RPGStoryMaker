using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Game.Storage;

namespace Rpg.Game.Tests;

public class GameEngineTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession(Language language = Language.French) =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), language, seed: 7);

    private static string Gm(string narration, params object[] actions) =>
        JsonSerializer.Serialize(new { narration, actions });

    private static (GameEngine Engine, ScriptedProvider Provider) Engine(params string[] answers)
    {
        var provider = new ScriptedProvider(answers);
        return (new GameEngine(NewSession(), Rules, provider), provider);
    }

    [Fact]
    public async Task Opening_AppliesWorldActions_AndRecordsTheAnswer()
    {
        var (engine, provider) = Engine(Gm("Une taverne.",
            new { type = "change_location", location = "Taverne", description = "Enfumée." },
            new { type = "create_npc", name = "Bob", description = "Tavernier.", attitude = "amical" },
            new { type = "update_quest", title = "Trouver Max", status = "en cours", note = "" }));

        var outcome = await engine.StartAsync();

        Assert.Equal(GameOutputKind.Narration, outcome.Outputs[0].Kind);
        Assert.Equal("Une taverne.", outcome.Outputs[0].Text.French);
        Assert.Equal("Taverne", engine.Session.World.CurrentLocation?.Name);
        Assert.Equal(NpcAttitude.Friendly, engine.Session.World.FindNpc("bob")?.Attitude);
        Assert.Equal(QuestStatus.Active, engine.Session.World.FindQuest("Trouver Max")?.Status);
        Assert.True(engine.Session.IsStarted);
        Assert.Empty(outcome.PendingRolls);

        // The request carries the schema and the system prompt lists every action.
        var request = Assert.Single(provider.Requests);
        Assert.NotNull(request.JsonSchema);
        Assert.Contains("gain_gold", request.Messages[0].Content);
        Assert.Contains("change_location", request.Messages[0].Content);
        Assert.Equal(LlmRole.User, request.Messages[^1].Role);
    }

    [Fact]
    public async Task UnchangedQuest_IsNotReported()
    {
        var quest = new { type = "update_quest", title = "Trouver Max", status = "en cours", note = "" };
        var (engine, _) = Engine(Gm("Début.", quest), Gm("Suite.", quest));

        await engine.StartAsync();
        var outcome = await engine.PlayAsync("J'attends.");

        Assert.Equal([GameOutputKind.Narration], outcome.Outputs.Select(o => o.Kind));
        Assert.Single(engine.Session.Log.OfType<ActionApplied>());
    }

    [Fact]
    public async Task InvalidAnswer_IsSentBackForCorrection()
    {
        var (engine, provider) = Engine(
            "pas du JSON",
            Gm("Bonjour.", new { type = "update_npc", name = "Inconnu", attitude = "hostile", note = "" }),
            Gm("Bonjour."));

        await engine.StartAsync();

        Assert.Equal(3, provider.Requests.Count);
        var correction = provider.Requests[2].Messages[^1];
        Assert.Equal(LlmRole.User, correction.Role);
        Assert.Contains("PNJ inconnu", correction.Content);
        Assert.Equal(LlmRole.Assistant, provider.Requests[2].Messages[^2].Role);
        Assert.Equal(2, engine.Session.Log.OfType<GmAnswerRejected>().Count());
        Assert.Single(engine.Session.Log.OfType<GmNarrated>());
    }

    [Fact]
    public async Task ANarration_WithLettersOfAnotherScript_IsSentBackOnce()
    {
        var (engine, provider) = Engine(Gm("Vous entrez dans la 酒馆 enfumée."), Gm("Vous entrez dans la taverne enfumée."));

        await engine.StartAsync();

        Assert.Equal(2, provider.Requests.Count);
        var rejected = Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Equal([GmAnswerRejected.ForeignScript], rejected.Nets);
        Assert.Contains("酒馆", provider.Requests[1].Messages[^1].Content);
        Assert.Equal("Vous entrez dans la taverne enfumée.", engine.Session.Log.OfType<GmNarrated>().Single().Narration);
        // Accents, ligatures and typography are Latin.
        Assert.Empty(ScriptCheck.ForeignLetters("Œuvre déjà vue — « ça » ! Æsir, ﬁn, 1 m 50, ⚔"));
        Assert.Equal(["Д", "а"], ScriptCheck.ForeignLetters("Да."));
    }

    [Fact]
    public async Task ARollInventedInTheNarration_IsSentBackOnce_AndItsLinesAreNeverKept()
    {
        const string block = "> 🎲 jet de dés\n> Sagesse (Investigation) contre DD 10 : **succès**\n>\n\n";
        var (engine, provider) = Engine(Gm("Une charrette."), Gm(block + "L'essieu est fissuré."), Gm(block + "L'essieu est fissuré."),
            Gm("> 🎲 jet de dés\n> Aucun\n>\n\nUne heure passe."));

        await engine.StartAsync();
        await engine.PlayAsync("Je vérifie la charrette.");
        await engine.PlayAsync("J'attends.");

        // The made-up roll is asked about once; "none" is only taken out.
        Assert.Equal([GmAnswerRejected.InventedRoll], Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Nets);
        Assert.Contains("un jet que le moteur n'a pas lancé (« jet de dés Sagesse (Investigation) contre DD 10", provider.Requests[2].Messages[^1].Content);
        Assert.Equal(["Une charrette.", "L'essieu est fissuré.", "Une heure passe."], engine.Session.Log.OfType<GmNarrated>().Select(n => n.Narration));
        Assert.DoesNotContain(provider.Requests[^1].Messages, m => m.Role == LlmRole.Assistant && m.Content.Contains("DD 10", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DiceLinesOfAnOlderGame_AreNotShownAgainToTheModel()
    {
        var (engine, provider) = Engine(Gm("Une charrette."), Gm("Rien de plus."));
        await engine.StartAsync();
        engine.Session.Story.CurrentScene.Transcript.Add(new TranscriptEntry(TranscriptRole.GameMaster, Gm("> 🎲 jet de dés\n> Aucun\n\nVous attendez.")));

        await engine.PlayAsync("J'attends.");

        var history = string.Join("\n", provider.Requests[^1].Messages.Where(m => m.Role == LlmRole.Assistant).Select(m => m.Content));
        Assert.Contains("Vous attendez.", history);
        Assert.DoesNotContain("jet de dés", history);
    }

    [Fact]
    public async Task TheNets_CheckTheCorrection_OfAnAnswerSentBackForAnError()
    {
        // Qwen4 often answers with an empty narration first: its correction must not slip past the nets.
        var (engine, provider) = Engine(Gm(""), Gm("Vous entrez dans la 酒馆 enfumée."), Gm("Vous entrez dans la taverne enfumée."));

        await engine.StartAsync();

        Assert.Equal(3, provider.Requests.Count);
        var rejected = engine.Session.Log.OfType<GmAnswerRejected>().ToList();
        Assert.Equal(2, rejected.Count);
        Assert.Empty(rejected[0].Nets);
        Assert.Equal([GmAnswerRejected.ForeignScript], rejected[1].Nets);
        Assert.Equal("Vous entrez dans la taverne enfumée.", engine.Session.Log.OfType<GmNarrated>().Single().Narration);
    }

    [Fact]
    public async Task AnEmptyAnswer_AnnouncingARollThatNothingAsksFor_IsToldSo()
    {
        // Qwen4 announced dice in "roll" and left the narration empty, with no action asking for them.
        var (engine, _) = Engine("""{ "roll": "jet de dés", "narration": "", "actions": [] }""", Gm("Vous entrez dans la taverne."));

        await engine.StartAsync();

        var error = engine.Session.Log.OfType<GmAnswerRejected>().Single().Errors.Single();
        Assert.Contains("« roll » vaut « jet de dés » sans que rien ne demande de jet", error);
        Assert.Contains("écris la narration", error);
    }

    private const string EmptyCellar = "La porte basse bat contre le chambranle. Des marches de pierre descendent vers une voûte trapue, aux murs "
        + "creusés de niches vides. Au centre, le sol a été remué : une tranchée à peine refermée. Le froid qui en monte grimpe contre vos tibias.";

    private static readonly object Spirit = new { type = "create_npc", name = "Aliénor Dormoy", attitude = "indifférent",
        description = "Une silhouette pâle comme une buée sur pierre mouillée ; robe d'un autre siècle, paumes ouvertes." };

    [Fact]
    public async Task AnNpcIntroduced_ButNotShown_IsSentBackOnce()
    {
        // The haunted cellar, 2026-12-24: the spirit was only in the engine's line.
        var shown = EmptyCellar + " Une silhouette pâle se tient au-dessus de la terre.";
        var (engine, _) = Engine(Gm(EmptyCellar, Spirit), Gm(shown, Spirit));

        await engine.StartAsync();

        var rejected = Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Equal([GmAnswerRejected.UnseenNpc], rejected.Nets);
        Assert.Contains("Aliénor Dormoy", rejected.Errors.Single());
        Assert.Equal(shown, engine.Session.Log.OfType<GmNarrated>().Single().Narration);
        Assert.True(engine.Session.World.FindNpc("Aliénor Dormoy")?.Met);
    }

    [Theory]
    [InlineData(" Aliénor vous attend.")]                       // named
    [InlineData(" Une femme en robe flotte au fond.")]          // someone, unnamed
    [InlineData(" « Qui trouble cette maison ? »")]             // heard
    [InlineData(" Une buée pâle flotte au-dessus de la terre.")] // what they are
    public async Task AnNpcIntroduced_AndShownInAnyWay_IsAccepted(string shown)
    {
        var (engine, _) = Engine(Gm(EmptyCellar + shown, Spirit));

        await engine.StartAsync();

        Assert.Empty(engine.Session.Log.OfType<GmAnswerRejected>());
    }

    [Fact]
    public async Task AnNpcAlreadyMet_CreatedAgain_NeedsNoShowing()
    {
        var (engine, _) = Engine(Gm("Aliénor.", Spirit), Gm(EmptyCellar, Spirit));

        await engine.StartAsync();
        await engine.PlayAsync("Je regarde la cave.");

        Assert.Empty(engine.Session.Log.OfType<GmAnswerRejected>());
    }

    [Theory]
    [InlineData("jet de dés", "sans que rien ne demande de jet")]
    [InlineData("combat", "sans que rien ne déclenche de combat")]
    public async Task ANarration_AnnouncingDiceThatNothingAsksFor_IsSentBackOnce(string roll, string expected)
    {
        // The Bramble Path, 2026-12-24: a sentence of setup, no roll, nothing happens.
        var setup = JsonSerializer.Serialize(new { roll, narration = "Vous posez un pied sur la marche.", actions = Array.Empty<object>() });
        var (engine, provider) = Engine(Gm("Un escalier."), setup, Gm("Vous arrivez en bas, dans une salle ronde."));

        await engine.StartAsync();
        await engine.PlayAsync("Je descends.");

        var rejected = Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Equal([GmAnswerRejected.UnaskedRoll], rejected.Nets);
        Assert.Contains(expected, rejected.Errors.Single());
        Assert.Equal(3, provider.Requests.Count);
        Assert.Equal("Vous arrivez en bas, dans une salle ronde.", engine.Session.Log.OfType<GmNarrated>().Last().Narration);
    }

    [Fact]
    public async Task DiceAnnouncedForNothing_SentAgainUnchanged_AreKeptAsNone_AndNotShownToTheGmAgain()
    {
        var setup = JsonSerializer.Serialize(new { roll = "jet de dés", narration = "Vous posez un pied sur la marche.", actions = Array.Empty<object>() });
        var (engine, provider) = Engine(Gm("Un escalier."), setup, setup, Gm("Une salle ronde."));

        await engine.StartAsync();
        await engine.PlayAsync("Je descends.");
        var scene = engine.Session.Story.CurrentChapter.Scenes[^1];
        Assert.DoesNotContain(scene.Transcript, e => e.Content.Contains("jet de dés", StringComparison.Ordinal));

        // An older save still holds the contradiction: it is mended when shown.
        int index = scene.Transcript.FindLastIndex(e => e.Role == TranscriptRole.GameMaster);
        scene.Transcript[index] = new TranscriptEntry(TranscriptRole.GameMaster, setup);
        await engine.PlayAsync("Je continue.");

        Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>());
        var shown = provider.Requests[^1].Messages.Where(m => m.Role == LlmRole.Assistant).ToList();
        Assert.Contains(shown, m => m.Content.Contains("Vous posez un pied", StringComparison.Ordinal));
        Assert.DoesNotContain(shown, m => m.Content.Contains("jet de dés", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DiceAnnounced_WithTheActionThatRolls_AreAccepted()
    {
        var (engine, provider) = Engine(Gm("Une porte."),
            JsonSerializer.Serialize(new { roll = "jet de dés", narration = "Vous poussez la porte.", actions = new[] { new { type = "roll", dc = 12 } } }));

        await engine.StartAsync();
        var outcome = await engine.PlayAsync("Je force la porte.");

        Assert.Equal(2, provider.Requests.Count);
        Assert.Single(outcome.PendingRolls);
        Assert.Empty(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Contains(engine.Session.Story.CurrentChapter.Scenes[^1].Transcript, e => e.Content.Contains("jet de dés", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AfterTooManyCorrections_KeepsNarrationAndRejectsInvalidActions()
    {
        var invalid = Gm("Il pleut.", new { type = "gain_gold", amount = 5 }, new { type = "update_npc", name = "Personne", attitude = "hostile", note = "" }, new { type = "fly" });
        var (engine, _) = Engine(invalid, invalid, invalid);

        var outcome = await engine.StartAsync();

        Assert.Equal("Il pleut.", outcome.Outputs[0].Text.French);
        Assert.Equal(5, ((FakeCharacter)engine.Character).Current.Gold);
        Assert.Equal(2, outcome.Outputs.Count(o => o.Kind == GameOutputKind.Warning));
        Assert.Equal(2, engine.Session.Log.OfType<ActionRejected>().Count());
    }

    [Fact]
    public async Task UnparsableAnswers_AreShownAsIs()
    {
        var (engine, _) = Engine("Texte libre 1", "Texte libre 2", "Texte libre 3");

        var outcome = await engine.StartAsync();

        Assert.Equal("Texte libre 3", outcome.Outputs[0].Text.French);
        Assert.Equal(GameOutputKind.Warning, outcome.Outputs[1].Kind);
    }

    [Fact]
    public async Task AnswerMayCreateAndUpdateTheSameNpc()
    {
        var (engine, provider) = Engine(Gm("Un garde.",
            new { type = "create_npc", name = "Garde", description = "Massif.", attitude = "indifférent" },
            new { type = "update_npc", name = "Garde", attitude = "hostile", note = "Il vous reconnaît." }));

        await engine.StartAsync();

        Assert.Single(provider.Requests);
        var npc = engine.Session.World.FindNpc("Garde")!;
        Assert.Equal(NpcAttitude.Hostile, npc.Attitude);
        Assert.Equal(["Il vous reconnaît."], npc.Notes);
    }

    [Fact]
    public async Task Roll_WaitsForThePlayer_ThenTheGmNarratesTheResult()
    {
        var (engine, provider) = Engine(
            Gm("Une porte."),
            Gm("Vous poussez la porte…", new { type = "roll", dc = 10 }),
            Gm("Elle cède !", new { type = "gain_gold", amount = 3 }));

        await engine.StartAsync();
        var asked = await engine.PlayAsync("Je force la porte.");

        var pending = Assert.Single(asked.PendingRolls);
        Assert.Equal("d20 DD 10", pending.Description.French);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.PlayAsync("Autre chose"));

        var rolled = await engine.RollAsync();

        Assert.Equal(GameOutputKind.Roll, rolled.Outputs[0].Kind);
        Assert.Empty(rolled.PendingRolls);
        Assert.Equal(3, ((FakeCharacter)engine.Character).Current.Gold);
        var resultMessage = provider.Requests[2].Messages[^1];
        Assert.StartsWith("[Moteur] Résultat des jets", resultMessage.Content);
        Assert.Single(engine.Session.Log.OfType<RollResolved>());

        // The dice state moved forward and is saved with the session.
        Assert.NotEqual(new SeededRandomSource(7).GetState(), engine.Session.Random);
    }

    [Fact]
    public async Task Conversation_AlternatesRoles()
    {
        var (engine, provider) = Engine(
            Gm("Début.", new { type = "gain_gold", amount = 1 }),
            Gm("Suite."));

        await engine.StartAsync();
        await engine.PlayAsync("J'attends.");

        var messages = provider.Requests[1].Messages;
        Assert.Equal(LlmRole.System, messages[0].Role);
        for (int i = 1; i < messages.Count; i++)
            Assert.NotEqual(messages[i - 1].Role, messages[i].Role);
        Assert.Equal(LlmRole.User, messages[^1].Role);
        // Engine reports and the player's input are merged into a single user message.
        Assert.Contains("+1 or", messages[^1].Content);
        Assert.Contains("J'attends.", messages[^1].Content);
    }

    /// <summary>
    /// With a model of its own for key moments, it answers the first answer of each scene (the opening included); the
    /// everyday GM answers the other turns, the summarizer the summaries.
    /// </summary>
    [Fact]
    public async Task KeyMoments_AreAnsweredByTheirOwnModel()
    {
        var gm = new ScriptedProvider([Gm("Vous quittez la ville.", new { type = "end_scene", title = "Départ" })]);
        var key = new ScriptedProvider([Gm("Début."), Gm("La route.")]);
        var summarizer = new ScriptedProvider(["Ana quitta la ville."]);
        var engine = new GameEngine(NewSession(), Rules, new ModelSet(gm, summarizer, keyMoments: key));

        await engine.StartAsync();
        await engine.PlayAsync("Je pars.");
        await engine.PlayAsync("Je marche.");

        Assert.Equal(2, key.Requests.Count);
        Assert.Single(gm.Requests);
        Assert.Single(summarizer.Requests);
    }

    [Fact]
    public async Task EndScene_SummarizesAndStartsANewScene()
    {
        var (engine, provider) = Engine(
            Gm("Début."),
            Gm("Vous quittez la ville.", new { type = "end_scene", title = "Départ" }),
            "Ana quitta la ville.",
            Gm("La route."));

        await engine.StartAsync();
        var outcome = await engine.PlayAsync("Je pars.");

        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Note && o.Text.French.Contains("Départ"));
        var scenes = engine.Session.Story.CurrentChapter.Scenes;
        Assert.Equal(2, scenes.Count);
        Assert.Equal("Ana quitta la ville.", scenes[0].Summary);
        Assert.Empty(scenes[1].Transcript);
        Assert.Null(provider.Requests[2].JsonSchema);

        await engine.PlayAsync("Je marche.");
        var prompt = provider.Requests[3].Messages;
        Assert.Contains("Ana quitta la ville.", prompt[0].Content);
        Assert.DoesNotContain(prompt.Skip(1), m => m.Content.Contains("Je pars."));
    }

    /// <summary>Actions without a word of narration, nothing after them to have the GM speak: it is asked to tell them.</summary>
    [Fact]
    public async Task ASilentAnswer_ThatEndsTheScene_IsToldBeforeTheSceneEnds()
    {
        var (engine, provider) = Engine(
            Gm("Début."),
            Gm("", new { type = "end_scene", title = "Départ" }, new { type = "change_location", location = "Brumelac", description = "Un port." }),
            Gm("Vous arrivez à Brumelac."),
            "Ana gagna Brumelac.");

        await engine.StartAsync();
        var outcome = await engine.PlayAsync("Je pars vers Brumelac.");

        var narration = Assert.Single(outcome.Outputs, o => o.Kind == GameOutputKind.Narration);
        Assert.Equal("Vous arrivez à Brumelac.", narration.Text.French);
        var told = outcome.Outputs.ToList();
        Assert.True(told.IndexOf(narration) < told.FindIndex(o => o.Text.French.Contains("Fin de la scène")));
        Assert.Equal(GmResponse.NarrationSchema.Name, provider.Requests[2].JsonSchema?.Name);
        Assert.Contains(GmPrompts.SilentAnswer(Language.French), provider.Requests[2].Messages[^1].Content);
        // The summary knows the arrival.
        Assert.Contains("Vous arrivez à Brumelac.", provider.Requests[3].Messages[^1].Content);
        Assert.Equal("Brumelac", engine.Session.World.CurrentLocation?.Name);
        Assert.Equal(2, engine.Session.Story.CurrentChapter.Scenes.Count);
        Assert.Contains(engine.Session.Log.OfType<GmNarrated>(), n => n.Narration == "Vous arrivez à Brumelac.");
    }

    [Fact]
    public async Task ASilentAnswer_ThatOnlyActs_IsTold()
    {
        var (engine, provider) = Engine(
            Gm("Début."),
            Gm("", new { type = "change_location", location = "Brumelac", description = "Un port." }),
            Gm("Les quais sont déserts."));

        await engine.StartAsync();
        var outcome = await engine.PlayAsync("Je vais au port.");

        Assert.Equal("Les quais sont déserts.", Assert.Single(outcome.Outputs, o => o.Kind == GameOutputKind.Narration).Text.French);
        Assert.Equal(3, provider.Requests.Count);
        Assert.Single(engine.Session.Story.CurrentChapter.Scenes);
    }

    [Fact]
    public async Task EndChapter_SummarizesTheChapter()
    {
        var (engine, _) = Engine(
            Gm("Fin.", new { type = "end_chapter", title = "Prologue" }),
            "Résumé de scène.",
            "Résumé de chapitre.");

        await engine.StartAsync();

        var story = engine.Session.Story;
        Assert.Equal(2, story.Chapters.Count);
        Assert.Equal("Résumé de chapitre.", story.Chapters[0].Summary);
        Assert.Equal("Prologue", story.Chapters[0].Title);
        Assert.Equal(2, story.CurrentScene.Number);
    }

    [Fact]
    public async Task LongScene_IsClosedAutomatically()
    {
        var provider = new ScriptedProvider([Gm("Début."), Gm("Un."), Gm("Deux."), "Résumé auto."]);
        var engine = new GameEngine(NewSession(), Rules, provider, options: new GameEngineOptions { MaxSceneEntries = 5 });

        await engine.StartAsync();
        await engine.PlayAsync("a");
        await engine.PlayAsync("b");

        Assert.Equal("Résumé auto.", engine.Session.Story.CurrentChapter.Scenes[0].Summary);
        Assert.Equal("Scène 1", engine.Session.Story.CurrentChapter.Scenes[0].Title);
    }

    [Fact]
    public async Task LongScene_NextSceneStartsWithItsLastExchange()
    {
        var provider = new ScriptedProvider([Gm("Début."), Gm("Un."), Gm("Vous sortez sur la route."), "Résumé auto.", Gm("Suite.")]);
        var engine = new GameEngine(NewSession(), Rules, provider, options: new GameEngineOptions { MaxSceneEntries = 5 });

        await engine.StartAsync();
        await engine.PlayAsync("a");
        await engine.PlayAsync("je sors");
        await engine.PlayAsync("je marche");

        var carryOver = engine.Session.Story.CurrentChapter.Scenes[1].Transcript[0];
        Assert.Equal(TranscriptRole.Engine, carryOver.Role);
        Assert.Contains("« je sors »", carryOver.Content);
        Assert.Contains("« Vous sortez sur la route. »", carryOver.Content);
        // The GM's next call sees it before the player's new input.
        var last = provider.Requests[^1].Messages[^1].Content;
        Assert.True(last.IndexOf("Vous sortez sur la route.", StringComparison.Ordinal) < last.IndexOf("je marche", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Session_RoundTripsThroughJson()
    {
        var (engine, _) = Engine(Gm("Une porte.", new { type = "change_location", location = "Crypte", description = "Froide." }, new { type = "roll", dc = 12 }));
        await engine.StartAsync();

        var json = GameRepository.Serialize(engine.Session);
        var copy = GameRepository.Deserialize(json);

        Assert.Equal(json, GameRepository.Serialize(copy));
        Assert.Single(copy.PendingRolls);
        Assert.Equal("Crypte", copy.World.CurrentLocation?.Name);
        Assert.Contains(copy.Log, e => e is RollRequested);

        // A reloaded game resumes with the same dice.
        var resumed = new GameEngine(copy, Rules, new ScriptedProvider([Gm("Suite.")]));
        var original = new GameEngine(GameRepository.Deserialize(json), Rules, new ScriptedProvider([Gm("Suite.")]));
        Assert.Equal((await original.RollAsync()).Outputs[0].Text, (await resumed.RollAsync()).Outputs[0].Text);
    }

    [Fact]
    public void Repository_SavesListsAndFindsGames()
    {
        var directory = Path.Combine(Path.GetTempPath(), "rpg-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var repository = new GameRepository(new Rpg.Storage.SavesDatabase(directory).Space("test"));
            var session = NewSession();
            repository.Save(session);

            Assert.Equal("test-2", repository.NewId("Test"));
            Assert.Equal("test", repository.Find("TEST").Id);
            Assert.Single(repository.List());
            Assert.Throws<LocalizedException>(() => repository.Find("autre"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Response_ParsingToleratesCodeFences()
    {
        Assert.True(GmResponse.TryParse("```json\n{\"narration\": \"Salut\", \"actions\": [{\"type\": \"roll\", \"dc\": 5}]}\n```", out var response, out _));
        Assert.Equal("Salut", response.Narration);
        Assert.Equal(5, Assert.Single(response.Actions).GetInt("dc"));

        Assert.False(GmResponse.TryParse("{\"actions\": []}", out _, out var error));
        Assert.Contains("narration", error);
    }

    [Fact]
    public void Response_ANarrationEscapedTwice_IsReadBack()
    {
        // Claude Sonnet (bench of 2026-12-04): the quotes and paragraph breaks arrived as \" and \n in the text.
        var json = new System.Text.Json.Nodes.JsonObject
        {
            ["narration"] = "\\\"Hobb?\\\" He rolls the name around.\\n\\nHe has not said yes.",
            ["actions"] = new System.Text.Json.Nodes.JsonArray(),
        }.ToJsonString();

        Assert.True(GmResponse.TryParse(json, out var response, out _));
        Assert.Equal("\"Hobb?\" He rolls the name around.\n\nHe has not said yes.", response.Narration);

        Assert.True(GmResponse.TryParse("{\"narration\": \"Line one.\\nLine two.\", \"actions\": []}", out var plain, out _));
        Assert.Equal("Line one.\nLine two.", plain.Narration);
    }

    [Fact]
    public void Response_AWholeAnswerWrittenAsTheNarration_IsUnwrapped()
    {
        // Claude Haiku, asked for a narration only during a fight, wrote its usual answer as the narration.
        var inner = "{\"intents\":[],\"scene\":\"Les ruines\",\"narration\":\"Le gobelin s'effondre.\",\"actions\":[],\"rest\":\"aucun\"}";
        var outer = new System.Text.Json.Nodes.JsonObject { ["narration"] = inner, ["actions"] = new System.Text.Json.Nodes.JsonArray() }.ToJsonString();

        Assert.True(GmResponse.TryParse(outer, out var response, out _));
        Assert.Equal("Le gobelin s'effondre.", response.Narration);
        Assert.Equal("Les ruines", response.Scene);
        Assert.DoesNotContain("{", response.ToJson()[1..]);

        // A narration that only looks like braces stays as it is.
        Assert.True(GmResponse.TryParse("{\"narration\": \"{ un murmure }\", \"actions\": []}", out var plain, out _));
        Assert.Equal("{ un murmure }", plain.Narration);
    }

    [Fact]
    public void Schema_HasOneStrictVariantPerAction()
    {
        var engine = new GameEngine(NewSession(), Rules, new ScriptedProvider([]));
        var schema = GmResponse.Schema(engine.Actions).Schema;

        var variants = schema.GetProperty("properties").GetProperty("actions").GetProperty("items").GetProperty("anyOf").EnumerateArray().ToList();
        Assert.Equal(engine.Actions.Count, variants.Count);
        foreach (var variant in variants)
        {
            Assert.False(variant.GetProperty("additionalProperties").GetBoolean());
            var properties = variant.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order();
            var required = variant.GetProperty("required").EnumerateArray().Select(r => r.GetString()).Order();
            Assert.Equal(properties, required);
        }
    }

    [Fact]
    public async Task EnglishGame_UsesEnglishPrompts()
    {
        var provider = new ScriptedProvider([Gm("A tavern.", new { type = "create_npc", name = "Bob", description = "Barkeep.", attitude = "friendly" })]);
        var engine = new GameEngine(NewSession(Language.English), Rules, provider);

        await engine.StartAsync();

        Assert.StartsWith("You are the game master", provider.Requests[0].Messages[0].Content);
        Assert.StartsWith("[Engine]", provider.Requests[0].Messages[1].Content);
        Assert.Equal(NpcAttitude.Friendly, engine.Session.World.FindNpc("Bob")!.Attitude);
    }
}

/// <summary>Decision fields of the rule system (<see cref="Rpg.Game.Rules.GmDecision"/>): required in the schema, applied by the engine.</summary>
public class GmDecisionTests
{
    private static readonly FakeRules Rules = new() { WithPurseDecision = true };

    private static GameEngine Engine(ScriptedProvider provider) => new(
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7),
        Rules, provider);

    private static string Gm(string purse, string narration, params object[] actions) =>
        JsonSerializer.Serialize(new { purse, narration, actions });

    [Fact]
    public async Task ADecision_IsRequired_AndAppliesItsAction()
    {
        var provider = new ScriptedProvider([Gm("rien", "Une route."), Gm("bourse", "Une bourse traîne là.")]);
        var engine = Engine(provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je fouille le fossé.");

        Assert.Equal(5, ((FakeCharacter)engine.Character).Current.Gold);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "+5 or");
        var schema = provider.Requests[^1].JsonSchema!.Schema;
        Assert.Contains("purse", schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("Champ « purse »", provider.Requests[^1].Messages[^1].Content);
        Assert.Contains("\"purse\":\"bourse\"", engine.Session.Story.CurrentScene.Transcript.Last(e => e.Role == TranscriptRole.GameMaster).Content);
    }

    [Fact]
    public async Task ADecisionWhoseActionIsAlreadyInTheAnswer_IsNotAppliedTwice()
    {
        var engine = Engine(new ScriptedProvider([Gm("rien", "Une route."), Gm("bourse", "Une bourse.", new { type = "gain_gold", amount = 3 })]));
        await engine.StartAsync();

        await engine.PlayAsync("Je fouille le fossé.");

        Assert.Equal(3, ((FakeCharacter)engine.Character).Current.Gold);
    }

    [Fact]
    public async Task AnUnknownDecisionValue_IsSentBackForCorrection()
    {
        var provider = new ScriptedProvider([Gm("rien", "Une route."), Gm("trésor", "Un trésor !"), Gm("rien", "Rien.")]);
        var engine = Engine(provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je fouille.");

        Assert.Equal(0, ((FakeCharacter)engine.Character).Current.Gold);
        Assert.Contains("« purse » : « trésor » n'est pas une valeur possible", provider.Requests[^1].Messages[^1].Content);
    }
}

public class GmDecisionRepeatTests
{
    [Fact]
    public async Task ADecisionRepeatedWhenNarratingTheRolls_IsAppliedOnce()
    {
        var rules = new FakeRules { WithPurseDecision = true };
        var provider = new ScriptedProvider([
            JsonSerializer.Serialize(new { purse = "rien", narration = "Une route.", actions = Array.Empty<object>() }),
            JsonSerializer.Serialize(new { purse = "bourse", narration = "", actions = new object[] { new { type = "roll", dc = 5 } } }),
            JsonSerializer.Serialize(new { purse = "bourse", narration = "Vous comptez vos pièces.", actions = Array.Empty<object>() }),
        ]);
        var engine = new GameEngine(
            GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7),
            rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je fouille le fossé.");
        await engine.RollAsync();

        Assert.Equal(5, ((FakeCharacter)engine.Character).Current.Gold);
    }
}

/// <summary>The "intents" and "remaining" fields: what the GM leaves for later in the player's input.</summary>
public class RemainingIntentsTests
{
    private static readonly FakeRules Rules = new();

    private static GameEngine Engine(ScriptedProvider provider, GameEngineOptions? options = null) => new(
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7),
        Rules, provider, options: options);

    private static string Gm(string[] intents, string narration, string[] remaining, params object[] actions) =>
        JsonSerializer.Serialize(new { intents, narration, actions, remaining });

    [Fact]
    public async Task TheSchema_RequiresIntentsFirst_AndRemainingAfterTheActions()
    {
        var provider = new ScriptedProvider([Gm([], "Une taverne.", [])]);
        await Engine(provider).StartAsync();

        var schema = Assert.Single(provider.Requests).JsonSchema!.Schema;
        Assert.Equal(["intents", OpeningConditions.TimeField, "roll", "narration", "actions", "remaining", "suggestions"], schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("\"remaining\": [ … ]", provider.Requests[0].Messages[0].Content);
        Assert.Contains("« remaining » = celles qui attendent un jet", provider.Requests[0].Messages[^1].Content);
    }

    [Fact]
    public async Task WhatIsLeftAfterARoll_IsShownOnceThePlayerMayActAgain_AndClearedByTheNextInput()
    {
        var provider = new ScriptedProvider([
            Gm([], "Une taverne.", []),
            Gm(["fouiller la pièce", "parler à Bob"], "Vous fouillez.", ["parler à Bob"], new { type = "roll", dc = 10 }),
            Gm(["fouiller la pièce", "parler à Bob"], "Rien sous le lit.", ["parler à Bob"]),
            Gm(["parler à Bob"], "Bob sourit.", []),
        ]);
        var engine = Engine(provider);
        await engine.StartAsync();

        var asked = await engine.PlayAsync("Je fouille la pièce puis je parle à Bob.");
        Assert.Single(asked.PendingRolls);
        // Not yet: the roll comes first, and the next answer says what is still left.
        Assert.Empty(asked.Remaining!);
        Assert.DoesNotContain(asked.Outputs, o => o.Text.French.StartsWith("Le MJ s'arrête ici"));

        var rolled = await engine.RollAsync();
        // The GM is reminded of what the player had announced.
        Assert.Contains("Le joueur avait annoncé : fouiller la pièce ; parler à Bob.", provider.Requests[2].Messages[^1].Content);
        Assert.Equal(["parler à Bob"], rolled.Remaining);
        var note = rolled.Outputs[^1];
        Assert.Equal(GameOutputKind.Note, note.Kind);
        Assert.Equal("Le MJ s'arrête ici. Reste : « parler à Bob ».", note.Text.French);
        Assert.Equal(["parler à Bob"], engine.Session.Remaining);
        Assert.Contains(GameHistory.Replay(engine.Session), o => o.Text.French == note.Text.French);
        // The transcript keeps both fields, as the model wrote them.
        Assert.Contains("\"remaining\":[\"parler à Bob\"]", engine.Session.Story.CurrentScene.Transcript[^1].Content);

        var next = await engine.PlayAsync("Je parle à Bob.");
        Assert.Empty(next.Remaining!);
        Assert.Empty(engine.Session.Remaining);
        Assert.DoesNotContain(next.Outputs, o => o.Kind == GameOutputKind.Note);
    }

    [Fact]
    public async Task APartOfTheInputTheSystemSeesForgotten_IsSentBackOnce_AndTheGmMayKeepItsAnswer()
    {
        var forgetful = Gm(["prendre le trésor", "sortir"], "Vous sortez.", []);
        var provider = new ScriptedProvider([Gm([], "Une salle.", []), forgetful, """{ "intents": [{ "text": "prendre le trésor", "kind": "take" }, { "text": "sortir", "kind": "go" }] }""", forgetful]);
        var engine = Engine(provider, new GameEngineOptions { ReadIntents = true });
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je prends le trésor et je sors.");

        Assert.Equal(4, provider.Requests.Count);
        Assert.Contains("le joueur prend le trésor : gain_gold", provider.Requests[3].Messages[^1].Content);
        Assert.Equal("Vous sortez.", outcome.Outputs[0].Text.French);
        Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>());
    }

    [Fact]
    public async Task APartOfTheInputLeftForLater_IsNotSentBack()
    {
        var provider = new ScriptedProvider([
            Gm([], "Une salle.", []),
            Gm(["sortir", "prendre le trésor"], "Vous sortez.", ["prendre le trésor"]),
            """{ "intents": [{ "text": "prendre le trésor", "kind": "take" }, { "text": "sortir", "kind": "go" }] }""",
        ]);
        var engine = Engine(provider, new GameEngineOptions { ReadIntents = true });
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je sors puis je prends le trésor.");

        Assert.Equal(3, provider.Requests.Count);
        Assert.Equal(["prendre le trésor"], outcome.Remaining);
    }

    /// <summary>The GM leaves for later what the player never asked for (the scene's objective): it is not offered as their wish.</summary>
    [Fact]
    public async Task WhatThePlayerNeverAskedFor_IsNotLeftForLater()
    {
        var provider = new ScriptedProvider([
            Gm([], "Une rue.", ["trouver le repaire"]),
            Gm(["suivre le chemin"], "Une tannerie aux volets clos.", ["faire partir la bande", "ouvrir la porte"]),
        ]);
        var engine = Engine(provider);

        Assert.Empty((await engine.StartAsync()).Remaining!);
        var outcome = await engine.PlayAsync("Je suis le chemin jusqu'à la tannerie et j'ouvre.");

        Assert.Equal(["ouvrir la porte"], outcome.Remaining);
        Assert.Equal(["ouvrir la porte"], Assert.Single(engine.Session.Log.OfType<InputDeferred>()).Remaining);
    }
}

public class SuggestionTests
{
    private static readonly FakeRules Rules = new();

    private static GameEngine Engine(ScriptedProvider provider, bool suggest = true) => new(
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7),
        Rules, provider, options: new GameEngineOptions { SuggestActions = suggest });

    private static string Gm(string narration, string[] remaining, string[] suggestions, params object[] actions) =>
        JsonSerializer.Serialize(new { intents = Array.Empty<string>(), narration, actions, remaining, suggestions });

    [Fact]
    public async Task SuggestionsComeAfterWhatWasLeft_WithoutDuplicates_AndAreClearedByTheNextInput()
    {
        var provider = new ScriptedProvider([
            Gm("Une taverne.", [], ["parler à Bob", "commander une bière"]),
            Gm("Vous fouillez.", ["Parler à Bob"], ["parler à bob", "sortir", "sortir", "dormir", "dormir un peu", "chanter"]),
            Gm("Bob sourit.", [], []),
            """{ "suggestions": [] }""",
        ]);
        var engine = Engine(provider);

        var opening = await engine.StartAsync();
        Assert.Equal(["parler à Bob", "commander une bière"], opening.Suggestions);
        Assert.Contains("« suggestions » : 2 ou 3 actions courtes", provider.Requests[0].Messages[0].Content);
        Assert.Contains("« suggestions » = idées d'actions suivantes", provider.Requests[0].Messages[^1].Content);

        var searched = await engine.PlayAsync("Je fouille puis je parle à Bob.");
        Assert.Equal(["Parler à Bob"], searched.Remaining);
        Assert.Equal(["sortir", "dormir", "chanter"], searched.Suggestions);
        Assert.Equal(["Parler à Bob", "sortir", "dormir", "chanter"], searched.Choices);
        Assert.Equal(["sortir", "dormir", "chanter"], engine.Session.Suggestions);
        // The GM is reminded of its previous suggestions, to offer new ones.
        Assert.Contains("Tes suggestions précédentes : « parler à Bob », « commander une bière » ; propose des pistes nouvelles", provider.Requests[1].Messages[^1].Content);

        var next = await engine.PlayAsync("Je parle à Bob.");
        Assert.Empty(next.Suggestions!);
        Assert.Empty(engine.Session.Suggestions);
    }

    [Fact]
    public async Task SuggestionsAreNotOffered_WhileARollIsPending()
    {
        var provider = new ScriptedProvider([
            Gm("Une taverne.", [], ["fouiller"]),
            Gm("Vous fouillez.", [], [], new { type = "roll", dc = 10 }),
            Gm("Rien.", [], ["sortir"]),
        ]);
        var engine = Engine(provider);
        await engine.StartAsync();

        var asked = await engine.PlayAsync("Je fouille.");
        Assert.Empty(asked.Suggestions!);
        var rolled = await engine.RollAsync();
        Assert.Equal(["sortir"], rolled.Suggestions);
    }

    /// <summary>The GM narrates but suggests nothing: the suggestions are asked for alone, and stay out of the transcript.</summary>
    [Fact]
    public async Task EmptySuggestions_AreAskedForAlone()
    {
        var provider = new ScriptedProvider([
            Gm("Une taverne.", [], ["partir"]),
            Gm("Vous partez.", [], []),
            """{ "suggestions": ["visiter le port", "chercher une auberge"] }""",
        ]);
        var engine = Engine(provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je pars.");

        Assert.Equal(["visiter le port", "chercher une auberge"], outcome.Suggestions);
        Assert.Equal(GmResponse.SuggestionsSchema.Name, provider.Requests[2].JsonSchema?.Name);
        Assert.Contains(GmPrompts.MissingSuggestions(Language.French), provider.Requests[2].Messages[^1].Content);
        Assert.Contains("« partir »", provider.Requests[2].Messages[^1].Content);
        Assert.DoesNotContain(engine.Session.Story.CurrentScene.Transcript, e => e.Content.Contains("visiter le port"));
    }

    /// <summary>Neither narration nor suggestions, and the scene ends: both are asked for, the suggestions are kept.</summary>
    [Fact]
    public async Task ASilentAnswerThatEndsTheScene_GetsItsSuggestionsToo()
    {
        var provider = new ScriptedProvider([
            Gm("Une taverne.", [], ["partir"]),
            Gm("", [], [], new { type = "end_scene", title = "Départ" }),
            """{ "narration": "Vous arrivez au port.", "actions": [] }""",
            """{ "suggestions": ["visiter le port"] }""",
            "Ana partit.",
        ]);
        var engine = Engine(provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je pars.");

        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Narration && o.Text.French == "Vous arrivez au port.");
        Assert.Equal(["visiter le port"], outcome.Suggestions);
        Assert.Equal(2, engine.Session.Story.CurrentChapter.Scenes.Count);
    }

    [Fact]
    public async Task WhenDisabled_TheFieldIsNeitherAskedNorKept()
    {
        var provider = new ScriptedProvider([Gm("Une taverne.", [], ["sortir"])]);
        var engine = Engine(provider, suggest: false);

        var opening = await engine.StartAsync();

        Assert.Empty(opening.Suggestions!);
        var schema = provider.Requests[0].JsonSchema!.Schema;
        Assert.False(schema.GetProperty("properties").TryGetProperty("suggestions", out _));
        Assert.DoesNotContain("suggestions", provider.Requests[0].Messages[0].Content);
    }
}
