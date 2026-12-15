using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The solo oracle: closed questions answered by the engine's dice, random events and the chaos factor.</summary>
public class OracleTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession(ulong seed = 7, GameOptions? options = null) =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: seed,
            options: options ?? GameOptions.With([GameOptions.OracleId, GameOptions.RandomEventsId]));

    private static string Gm(string narration, params object[] actions) =>
        JsonSerializer.Serialize(new { narration, actions });

    [Theory]
    [InlineData("? Le garde est-il corrompu ?", "Le garde est-il corrompu ?", OracleLikelihood.Uncertain)]
    [InlineData("?Le garde ment-il", "Le garde ment-il", OracleLikelihood.Uncertain)]
    [InlineData("?= Le garde ment-il", "Le garde ment-il", OracleLikelihood.Uncertain)]
    [InlineData("?+ Il pleut ?", "Il pleut ?", OracleLikelihood.Likely)]
    [InlineData("  ?++ Il pleut ?", "Il pleut ?", OracleLikelihood.VeryLikely)]
    [InlineData("?- Un dragon ?", "Un dragon ?", OracleLikelihood.Unlikely)]
    [InlineData("?--Un dragon ?", "Un dragon ?", OracleLikelihood.VeryUnlikely)]
    public void AnInputStartingWithAQuestionMark_IsAnOracleQuestion(string input, string question, OracleLikelihood likelihood)
    {
        Assert.True(Oracle.TryParse(input, out var parsed));
        Assert.Equal((question, likelihood), (parsed.Question, parsed.Likelihood));
        Assert.Equal(input.TrimStart().Length > 1 && input.TrimStart()[1] is '+' or '-' or '=', parsed.Stated);
        Assert.True(Oracle.TryParse(Oracle.Input(question, likelihood), out var again));
        Assert.Equal(new OracleQuestion(question, likelihood), again);
        Assert.True(Oracle.TryParse(Oracle.Input(question), out var unstated));
        Assert.Equal(new OracleQuestion(question, OracleLikelihood.Uncertain) { Stated = false }, unstated);
    }

    [Theory]
    [InlineData("Je demande au garde s'il est corrompu ?")]
    [InlineData("?")]
    [InlineData("?+")]
    [InlineData("?+- ambigu")]
    public void OtherInputs_AreNot(string input) => Assert.False(Oracle.TryParse(input, out _));

    [Theory]
    [InlineData(OracleLikelihood.Uncertain, 1, OracleAnswer.YesAnd)]
    [InlineData(OracleLikelihood.Uncertain, 10, OracleAnswer.YesAnd)]
    [InlineData(OracleLikelihood.Uncertain, 11, OracleAnswer.Yes)]
    [InlineData(OracleLikelihood.Uncertain, 40, OracleAnswer.Yes)]
    [InlineData(OracleLikelihood.Uncertain, 41, OracleAnswer.YesBut)]
    [InlineData(OracleLikelihood.Uncertain, 50, OracleAnswer.YesBut)]
    [InlineData(OracleLikelihood.Uncertain, 51, OracleAnswer.NoBut)]
    [InlineData(OracleLikelihood.Uncertain, 60, OracleAnswer.NoBut)]
    [InlineData(OracleLikelihood.Uncertain, 61, OracleAnswer.No)]
    [InlineData(OracleLikelihood.Uncertain, 90, OracleAnswer.No)]
    [InlineData(OracleLikelihood.Uncertain, 91, OracleAnswer.NoAnd)]
    [InlineData(OracleLikelihood.Uncertain, 100, OracleAnswer.NoAnd)]
    [InlineData(OracleLikelihood.VeryLikely, 18, OracleAnswer.YesAnd)]
    [InlineData(OracleLikelihood.VeryLikely, 72, OracleAnswer.Yes)]
    [InlineData(OracleLikelihood.VeryLikely, 73, OracleAnswer.YesBut)]
    [InlineData(OracleLikelihood.VeryLikely, 92, OracleAnswer.NoBut)]
    [InlineData(OracleLikelihood.VeryLikely, 98, OracleAnswer.No)]
    [InlineData(OracleLikelihood.VeryLikely, 99, OracleAnswer.NoAnd)]
    [InlineData(OracleLikelihood.VeryUnlikely, 2, OracleAnswer.YesAnd)]
    [InlineData(OracleLikelihood.VeryUnlikely, 9, OracleAnswer.YesBut)]
    [InlineData(OracleLikelihood.VeryUnlikely, 11, OracleAnswer.NoBut)]
    public void TheAnswer_FollowsTheD100(OracleLikelihood likelihood, int roll, OracleAnswer answer) =>
        Assert.Equal(answer, Oracle.Answer(likelihood, roll));

    [Fact]
    public void AYes_ComesUpExactlyAsOftenAsTheChance()
    {
        foreach (var likelihood in Enum.GetValues<OracleLikelihood>())
        {
            var answers = Enumerable.Range(1, 100).Select(roll => Oracle.Answer(likelihood, roll)).ToList();
            Assert.Equal(Oracle.Chance(likelihood), answers.Count(a => a >= OracleAnswer.YesBut));
            // From the best answer to the worst as the die rises.
            Assert.True(answers.Zip(answers.Skip(1)).All(p => p.First >= p.Second));
            Assert.Equal(6, answers.Distinct().Count());
        }
    }

    [Theory]
    [InlineData(33, 5, true)]
    [InlineData(55, 5, true)]
    [InlineData(66, 5, false)]
    [InlineData(99, 9, true)]
    [InlineData(11, 1, true)]
    [InlineData(22, 1, false)]
    [InlineData(10, 9, false)]
    [InlineData(100, 9, false)]
    [InlineData(34, 9, false)]
    public void ADoubleWithinTheChaosFactor_TriggersAnEvent(int roll, int chaos, bool triggers) =>
        Assert.Equal(triggers, Oracle.TriggersEvent(roll, chaos));

    [Theory]
    [InlineData(5, 2, 0, 6)]
    [InlineData(5, 1, 1, 4)]
    [InlineData(5, 0, 2, 4)]
    [InlineData(5, 2, 1, 5)]
    [InlineData(5, 0, 0, 5)]
    [InlineData(9, 3, 0, 9)]
    [InlineData(1, 0, 3, 1)]
    public void TheChaosFactor_RisesWhenEverythingSucceeds_AndFallsWithFailures(int chaos, int successes, int failures, int after) =>
        Assert.Equal(after, Oracle.AdjustChaos(chaos, successes, failures));

    [Fact]
    public void AnEvent_IsDrawnFromTheGenericTables()
    {
        var drawn = Oracle.DrawEvent(new ScriptedRandomSource(1, 24, 24));

        Assert.Equal("npcActs", drawn.Focus);
        Assert.Equal("échanger", drawn.Action.French);
        Assert.Equal("authority", drawn.Subject.English);
        Assert.Contains("inspiration", Oracle.EventNote(drawn).English);
    }

    /// <summary>The first d100 a new game with that seed rolls.</summary>
    private static int FirstRoll(ulong seed) => SeededRandomSource.FromState(NewSession(seed).Random).NextInt(1, 100);

    [Fact]
    public async Task AQuestion_IsAnsweredByTheDice_AndGivenToTheGmAsTheTruth()
    {
        var provider = new ScriptedProvider([Gm("Un garde."), Gm("Le garde détourne les yeux en empochant une bourse.")]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        int roll = FirstRoll(7);
        var expected = Oracle.Answer(OracleLikelihood.Likely, roll);

        await engine.StartAsync();
        var outcome = await engine.PlayAsync("?+ Le garde est-il corrompu ?");

        Assert.Equal(GameOutputKind.Roll, outcome.Outputs[0].Kind);
        Assert.Equal($"Oracle (probable, d100 = {roll}) : {Oracle.Label(expected).French}", outcome.Outputs[0].Text.French);
        var answered = Assert.Single(engine.Session.Log.OfType<OracleAnswered>());
        Assert.Equal(("Le garde est-il corrompu ?", OracleLikelihood.Likely, roll, expected),
            (answered.Question, answered.Likelihood, answered.Roll, answered.Answer));
        Assert.Contains(engine.Session.World.Facts, f => f.Text == Oracle.Fact(Language.French, "Le garde est-il corrompu ?", expected));

        var told = provider.Requests[1].Messages[^1].Content;
        Assert.Contains("Le garde est-il corrompu ?", told);
        Assert.Contains(Oracle.Label(expected).French.ToUpperInvariant(), told);
        Assert.Contains(GameHistory.Replay(engine.Session), o => o.Kind == GameOutputKind.Roll && o.Text.French == outcome.Outputs[0].Text.French);

        // Saved and read again: the answer, its fact and the chaos factor stay.
        var copy = GameRepository.Deserialize(GameRepository.Serialize(engine.Session));
        Assert.Equal(expected, copy.Log.OfType<OracleAnswered>().Single().Answer);
        Assert.Equal(Oracle.DefaultChaos, copy.Story.Chaos);
    }

    [Fact]
    public async Task ADoubleWithinTheChaosFactor_AlsoGivesTheGmARandomEvent()
    {
        ulong seed = Enumerable.Range(1, 5000).Select(s => (ulong)s).First(s => Oracle.TriggersEvent(FirstRoll(s), Oracle.MaxChaos));
        var session = NewSession(seed);
        session.Story.Chaos = Oracle.MaxChaos;
        var provider = new ScriptedProvider([Gm("Un garde."), Gm("Un cri retentit.")]);
        var engine = new GameEngine(session, Rules, provider);

        await engine.StartAsync();
        var outcome = await engine.PlayAsync("? Le garde dort-il ?");

        var answered = Assert.Single(engine.Session.Log.OfType<OracleAnswered>());
        Assert.NotNull(answered.RandomEvent);
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Note && o.Text.French.StartsWith("Événement aléatoire"));
        Assert.Contains("Événement aléatoire tiré par le moteur", provider.Requests[1].Messages[^1].Content);
    }

    [Theory]
    [InlineData(1, Oracle.DefaultChaos + 1)]
    [InlineData(30, Oracle.DefaultChaos - 1)]
    public async Task AtTheEndOfAScene_TheChaosFactorFollowsItsRolls(int dc, int chaos)
    {
        var provider = new ScriptedProvider([
            Gm("Un mur."),
            Gm("Vous tentez l'escalade.", new { type = "roll", dc }),
            Gm("Vous arrivez en haut, ou pas.", new { type = "end_scene", title = "Le mur" }),
            "Ana tenta d'escalader le mur."]);
        var engine = new GameEngine(NewSession(), Rules, provider);

        await engine.StartAsync();
        await engine.PlayAsync("J'escalade le mur.");
        await engine.RollAsync();

        Assert.Equal(2, engine.Session.Story.CurrentChapter.Scenes.Count);
        Assert.Equal(chaos, engine.Session.Story.Chaos);
    }

    [Fact]
    public async Task WithoutTheOption_AQuestionMarkIsAnOrdinaryInput_AndTheChaosFactorStays()
    {
        var provider = new ScriptedProvider([
            Gm("Un garde."),
            Gm("Vous l'observez.", new { type = "roll", dc = 1 }),
            Gm("Il bâille.", new { type = "end_scene", title = "Le garde" }),
            "Ana observa le garde."]);
        var engine = new GameEngine(NewSession(options: new GameOptions()), Rules, provider);

        await engine.StartAsync();
        await engine.PlayAsync("? Le garde est-il corrompu ?");
        await engine.RollAsync();

        Assert.Empty(engine.Session.Log.OfType<OracleAnswered>());
        Assert.Empty(engine.Session.Log.OfType<RandomEventDrawn>());
        Assert.DoesNotContain("Oracle", provider.Requests[1].Messages[^1].Content);
        Assert.Equal(Oracle.DefaultChaos, engine.Session.Story.Chaos);
        Assert.Empty(new GameOptions().Enabled);
    }

    [Fact]
    public async Task AnOption_IsTurnedOnAndOffDuringTheGame_AndLogged()
    {
        var engine = new GameEngine(NewSession(options: new GameOptions()), Rules, new ScriptedProvider([Gm("Un garde."), Gm("Il hoche la tête.")]));
        await engine.StartAsync();

        Assert.Equal("Option « Oracle » activée.", engine.SetOption("oracle", true).French);
        Assert.Equal(LocalizedText.Empty, engine.SetOption("Oracle", true));
        engine.SetOption("randomEvents", true);
        Assert.Equal("Option \"Random events\" off.", engine.SetOption("random-events", false).English);
        Assert.Throws<LocalizedException>(() => engine.SetOption("unknown-option", true));
        await engine.PlayAsync("?+ Le garde est-il corrompu ?");

        Assert.Single(engine.Session.Log.OfType<OracleAnswered>());
        Assert.Equal([GameOptions.OracleId], engine.Session.Options.Enabled);
        Assert.Equal(3, engine.Session.Log.OfType<OptionChanged>().Count());
        Assert.Contains(GameHistory.Replay(engine.Session), o => o.Text.French == "Option « Oracle » activée.");
        var copy = GameRepository.Deserialize(GameRepository.Serialize(engine.Session));
        Assert.True(copy.Options.Oracle);
        Assert.False(copy.Options.RandomEvents);
    }

    [Fact]
    public async Task TheOracleAlone_NeverDrawsAnEvent()
    {
        ulong seed = Enumerable.Range(1, 5000).Select(s => (ulong)s).First(s => Oracle.TriggersEvent(FirstRoll(s), Oracle.MaxChaos));
        var session = NewSession(seed, GameOptions.With([GameOptions.OracleId]));
        session.Story.Chaos = Oracle.MaxChaos;
        var engine = new GameEngine(session, Rules, new ScriptedProvider([Gm("Un garde."), Gm("Il dort.")]));

        await engine.StartAsync();
        await engine.PlayAsync("? Le garde dort-il ?");

        Assert.Null(Assert.Single(engine.Session.Log.OfType<OracleAnswered>()).RandomEvent);
    }

    [Fact]
    public async Task WithRandomEvents_ANewSceneMayStartWithAnEvent_GivenToTheGm()
    {
        // The first die of these games is the d10 of the new scene (no roll before it).
        ulong seed = Enumerable.Range(1, 5000).Select(s => (ulong)s)
            .First(s => Oracle.TriggersSceneEvent(SeededRandomSource.FromState(NewSession(s).Random).NextInt(1, 10), Oracle.MaxChaos));
        var session = NewSession(seed, GameOptions.With([GameOptions.RandomEventsId]));
        session.Story.Chaos = Oracle.MaxChaos;
        var provider = new ScriptedProvider([
            Gm("Une auberge."),
            Gm("Vous partez.", new { type = "end_scene", title = "L'auberge" }),
            "Ana quitta l'auberge.",
            Gm("Sur la route, un cavalier surgit.")]);
        var engine = new GameEngine(session, Rules, provider);

        await engine.StartAsync();
        var outcome = await engine.PlayAsync("Je pars.");
        await engine.PlayAsync("Je marche.");

        var drawn = Assert.Single(engine.Session.Log.OfType<RandomEventDrawn>());
        Assert.Contains(outcome.Outputs, o => o.Text.French == drawn.Note.French);
        Assert.Contains("pour cette nouvelle scène", provider.Requests[3].Messages[^1].Content + string.Join("\n", provider.Requests[3].Messages.Select(m => m.Content)));
        Assert.Contains(GameHistory.Replay(engine.Session), o => o.Text.French == drawn.Note.French);
    }

    [Fact]
    public void TheSceneEvent_ComesMoreOftenWithChaos()
    {
        Assert.Equal(0, Enumerable.Range(1, 10).Count(d10 => Oracle.TriggersSceneEvent(d10, 1)));
        Assert.Equal(2, Enumerable.Range(1, 10).Count(d10 => Oracle.TriggersSceneEvent(d10, Oracle.DefaultChaos)));
        Assert.Equal(4, Enumerable.Range(1, 10).Count(d10 => Oracle.TriggersSceneEvent(d10, Oracle.MaxChaos)));
    }

    [Theory]
    [InlineData("oracle,random-events", true, true)]
    [InlineData("Oracle", true, false)]
    [InlineData("", false, false)]
    public void Options_AreReadFromTheirIds(string ids, bool oracle, bool events)
    {
        var options = GameOptions.With(ids.Split(','));
        Assert.Equal((oracle, events), (options.Oracle, options.RandomEvents));
    }
}

/// <summary>The rest of the oracle: the likelihood judged by the GM, and the judge model checking the narration.</summary>
public class OracleJudgeTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession(GameOptions options) =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7,
            options: options);

    private static string Gm(string narration) => JsonSerializer.Serialize(new { narration, actions = Array.Empty<object>() });

    [Fact]
    public async Task AQuestionWithoutLikelihood_IsJudgedByTheGm_WhenTheOptionIsOn()
    {
        var provider = new ScriptedProvider([Gm("Un garde."), """{ "likelihood": "très probable" }""", Gm("Il empoche la bourse.")]);
        var engine = new GameEngine(NewSession(GameOptions.With([GameOptions.OracleId, GameOptions.GmLikelihoodId])), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("? Le garde accepte-t-il le pot-de-vin ?");

        Assert.Equal("oracle_likelihood", provider.Requests[1].JsonSchema!.Name);
        Assert.Contains("pot-de-vin", provider.Requests[1].Messages[^1].Content);
        Assert.Equal(OracleLikelihood.VeryLikely, Assert.Single(engine.Session.Log.OfType<OracleAnswered>()).Likelihood);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Le MJ estime la réponse très probable.");
    }

    [Fact]
    public async Task AStatedLikelihood_OrTheOptionOff_CallsNoModel()
    {
        var provider = new ScriptedProvider([Gm("Un garde."), Gm("Il hésite."), Gm("Il refuse.")]);
        var engine = new GameEngine(NewSession(GameOptions.With([GameOptions.OracleId, GameOptions.GmLikelihoodId])), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("?= Le garde accepte-t-il ?");
        engine.SetOption("gm-likelihood", false);
        await engine.PlayAsync("? Le garde accepte-t-il ?");

        Assert.Equal(3, provider.Requests.Count);
        Assert.All(engine.Session.Log.OfType<OracleAnswered>(), a => Assert.Equal(OracleLikelihood.Uncertain, a.Likelihood));
    }

    [Fact]
    public async Task TheJudge_SendsBackANarrationCrossingALine_Once()
    {
        var provider = new ScriptedProvider([
            Gm("Une crypte."), """{ "respected": true, "problem": "" }""",
            Gm("Une araignée géante tombe du plafond."), """{ "respected": false, "problem": "La narration montre une araignée." }""",
            Gm("Une pierre tombe du plafond.")]);
        var engine = new GameEngine(NewSession(GameOptions.With([GameOptions.JudgeChecksId, "lines=araignées"])), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("J'avance.");

        Assert.Equal("narration_check", provider.Requests[3].JsonSchema!.Name);
        Assert.Contains("araignées", provider.Requests[3].Messages[^1].Content);
        Assert.Contains("Une araignée géante", provider.Requests[3].Messages[^1].Content);
        var rejected = Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Equal([GmAnswerRejected.Judge], rejected.Nets);
        Assert.Contains("Le juge relève : La narration montre une araignée.", provider.Requests[4].Messages[^1].Content);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Une pierre tombe du plafond.");
        Assert.Equal(0, provider.RemainingResponses);
    }

    [Fact]
    public async Task TheJudge_ChecksTheOraclesAnswer_AndStaysQuietWithNothingToCheck()
    {
        var provider = new ScriptedProvider([Gm("Un garde."), Gm("Il dort."), """{ "respected": true, "problem": "" }"""]);
        var engine = new GameEngine(NewSession(GameOptions.With([GameOptions.OracleId, GameOptions.JudgeChecksId])), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("?= Le garde dort-il ?");

        Assert.Equal(3, provider.Requests.Count);
        Assert.Contains("Réponse de l'oracle, à tenir : ", provider.Requests[2].Messages[^1].Content);
    }
}
