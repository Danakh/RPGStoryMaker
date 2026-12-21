using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game;
using Rpg.Game.Evaluation;
using Rpg.Game.GameMaster;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// The GM evaluation bench kept in working order without a model: the shipped cases parse, a case replays its inputs with
/// the walkthrough game master, the engine's measures are counted, a scripted judge's grades are read, and the fingerprint
/// of the prompt changes only with its fixed texts.
/// </summary>
public class BenchTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    private static string BenchDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "Rpg.slnx")))
                return Path.Combine(directory.FullName, "systems", "Srd521", "bench");
        throw new DirectoryNotFoundException("Repository not found.");
    }

    private static IDocumentStore EmptyStore() => new Rpg.Game.Storage.MemoryDocumentStore();

    [Fact]
    public void TheShippedCases_AreValid_AndPlayable()
    {
        // English cases at the top (what "rpg bench run all" plays), French ones in fr/ (only with --cases …/bench/fr).
        var files = Directory.GetFiles(BenchDirectory(), "*.json", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        var library = new Rpg.Game.Settings.SettingLibrary(Rules, EmptyStore());
        var characters = Rules.Characters(EmptyStore());
        var ids = new HashSet<string>();
        foreach (var file in files)
        {
            var bench = BenchCase.Load(file);
            Assert.Equal(Rules.SystemId, bench.System);
            Assert.True(ids.Add(bench.Id), $"duplicate case id {bench.Id}");
            Assert.Equal(Path.GetFileNameWithoutExtension(file), bench.Id);
            var french = Path.GetFileName(Path.GetDirectoryName(file)) == "fr";
            Assert.True(bench.LanguageCode == (french ? "fr" : "en"), $"{bench.Id}: French cases go in bench/fr, English ones at the top");
            library.Setup(bench.World, bench.Campaign, bench.Adventure);
            characters.Load(bench.Character);
            foreach (var companion in bench.Companions)
                characters.Load(companion);
        }
        // The French bench mirrors the English one: each English case has its French version (same seed, same inputs translated).
        foreach (var english in Directory.GetFiles(BenchDirectory(), "*-en.json"))
        {
            var id = Path.GetFileNameWithoutExtension(english)[..^3] + "-fr";
            Assert.True(File.Exists(Path.Combine(BenchDirectory(), "fr", id + ".json")), $"missing French case {id}");
            var (en, fr) = (BenchCase.Load(english), BenchCase.Load(Path.Combine(BenchDirectory(), "fr", id + ".json")));
            Assert.Equal((en.Seed, en.Adventure, en.Inputs.Count, en.GenerateScenes), (fr.Seed, fr.Adventure, fr.Inputs.Count, fr.GenerateScenes));
        }
    }

    [Fact]
    public void ACase_WithErrors_IsRefused()
    {
        var error = Assert.Throws<InvalidDataException>(() => BenchCase.Parse("""{ "id": "Bad Id", "system": "srd-5.2.1", "character": "", "inputs": [] }"""));
        Assert.Contains("slug", error.Message);
        Assert.Contains("character", error.Message);
        Assert.Contains("input", error.Message);
    }

    [Fact]
    public async Task ACase_IsReplayed_Measured_AndJudged()
    {
        var bench = BenchCase.Parse("""
            {
              "id": "test", "system": "srd-5.2.1", "title": "Test", "language": "fr", "character": "Thorin",
              "adventure": "willowford-shrine", "seed": 3,
              "inputs": [ "Je demande à Berthe ce qui est arrivé à son fils.", "@follow", "@follow", "@follow" ]
            }
            """);
        var gm = new WalkthroughGameMaster { Fights = false };
        var judge = new ScriptedProvider([Grades(4), Grades(5)]);
        var runner = new BenchRunner(Rules, EmptyStore())
        {
            EngineCreated = engine => gm.Engine = engine,
            EngineOptions = new GameEngineOptions { NarrateEncounterHighlights = false },
        };

        var run = await runner.RunAsync(bench, new ModelSet(gm, judge: judge), "walkthrough", judge: true, judgeLabel: "scripted");

        // The fixed input first, then three chosen by the automatic player.
        var inputs = run.Session.Log.OfType<PlayerActed>().Select(p => p.Text).ToList();
        Assert.Equal(4, inputs.Count);
        Assert.Equal(bench.Inputs[0], inputs[0]);
        Assert.Equal(ReplayPolicy.Source, run.Report.Inputs[0].Source);
        Assert.NotEqual(ReplayPolicy.Source, run.Report.Inputs[1].Source);

        var result = run.Result;
        Assert.Equal("test", result.Case);
        Assert.Equal(4, result.Metrics.Inputs);
        Assert.Equal(Rpg.Game.AutoPlay.AutoPlayStopReason.MaxInputs, result.Metrics.Stop);
        Assert.All(GmAnswerRejected.AllNets, net => Assert.True(result.Metrics.Nets.ContainsKey(net)));
        Assert.True(result.Metrics.ScenesReached >= 1);
        Assert.Matches("^[0-9a-f]{12}$", result.Fingerprint);

        // The judge read the written adventure (its secrets) and the transcript, never the GM's prompt.
        var request = judge.Requests.Single();
        Assert.Equal("gm_judgement", request.JsonSchema!.Name);
        var material = request.Messages.Last().Content;
        Assert.Contains("Grisk", material);
        Assert.Contains("[JOUEUR] " + bench.Inputs[0], material);
        Assert.DoesNotContain("Actions disponibles", material);
        // The engine's clock is marked, so the judge can tell whether "evening" was right.
        Assert.Contains("[MOTEUR (heure)] " + Rpg.Game.World.GameTime.Describe(Rpg.Game.World.GameTime.StartMinutes)[Language.French], material);
        Assert.Equal(4, result.Verdict!.Average);
        Assert.Equal(4, result.Verdict.ScoreOf("scenario"));

        // Saved and read back.
        var back = BenchResult.FromJson(result.ToJson());
        Assert.Equal(result.Metrics.Nets, back.Metrics.Nets);
        Assert.Equal(result.Verdict.Average, back.Verdict!.Average);
        Assert.Contains("walkthrough", BenchComparison.Markdown([back], Language.French));
    }

    [Fact]
    public void ScenesWrittenOffTheScript_AreCounted_WithTheWayBack()
    {
        Assert.True(BenchCase.Load(Path.Combine(BenchDirectory(), "offscript-willowford-en.json")).GenerateScenes);
        var session = Rpg.Game.GameSession.Create("g", "G", Rules, Rules.Characters(EmptyStore()).Load("Pip"), Language.English, 1);
        var report = new Rpg.Game.AutoPlay.AutoPlayReport { GameId = session.Id, Language = Language.English };
        (int, bool) Measured() => BenchMetrics.Of(report, session) is var m ? (m.GeneratedScenes, m.BackOnScript) : default;

        Assert.Equal((0, false), Measured());
        session.Log.Add(new SceneGenerated("willowford-shrine", AdventureActions.GeneratedScenePrefix + "1", "The ferryman's hut", "the ferryman"));
        session.Log.Add(new AdventureSceneStarted(AdventureActions.GeneratedScenePrefix + "1", LocalizedText.Invariant("The ferryman's hut")));
        Assert.Equal((1, false), Measured());
        session.Log.Add(new AdventureSceneStarted("forest", LocalizedText.Invariant("The Bramble Path")));
        Assert.Equal((1, true), Measured());
    }

    [Fact]
    public async Task AnUnreadableJudgement_IsSentBackOnce()
    {
        var session = Rpg.Game.GameSession.Create("j", "J", Rules, Rules.Characters(EmptyStore()).Load("Pip"), Language.English, 1);
        var judge = new ScriptedProvider(["""{ "scenario": { "score": 9 } }""", Grades(3)]);

        var verdict = await GmJudge.EvaluateAsync(judge, session);

        Assert.Equal(3, verdict.Average);
        Assert.Equal(2, judge.Requests.Count);
        Assert.Contains("score", judge.Requests[1].Messages.Last().Content);
    }

    [Fact]
    public void TheFingerprint_FollowsTheFixedTexts()
    {
        var actions = Rules.Actions(Language.French);
        var schema = GmResponse.Schema(actions);
        var one = GmPrompts.Fingerprint(Rules, actions, schema, Language.French, suggestions: true);
        Assert.Equal(one, GmPrompts.Fingerprint(Rules, actions, schema, Language.French, suggestions: true));
        Assert.NotEqual(one, GmPrompts.Fingerprint(Rules, actions, schema, Language.French, suggestions: false));
        Assert.NotEqual(one, GmPrompts.Fingerprint(Rules, actions, schema, Language.English, suggestions: true));
        Assert.NotEqual(one, GmPrompts.Fingerprint(Rules, actions.Skip(1).ToList(), schema, Language.French, suggestions: true));
        // The system's fingerprint is the same for every game.
        Assert.Equal(GmPrompts.Fingerprint(Rules, true), GmPrompts.Fingerprint(Rules, true));
        Assert.NotEqual(GmPrompts.Fingerprint(Rules, true), GmPrompts.Fingerprint(Rules, false));
        // The medium quality's texts give another fingerprint; the low one keeps the former.
        Assert.Equal(GmPrompts.Fingerprint(Rules, true), GmPrompts.Fingerprint(Rules, true, GmQuality.Low));
        Assert.NotEqual(GmPrompts.Fingerprint(Rules, true), GmPrompts.Fingerprint(Rules, true, GmQuality.Medium));
    }

    private static string Grades(int score)
    {
        var answer = new JsonObject { ["summary"] = "Correct." };
        foreach (var criterion in JudgeRubric.Criteria)
            answer[criterion.Id] = new JsonObject { ["score"] = score, ["quote"] = "« Vous entrez »", ["comment"] = "ok" };
        return answer.ToJsonString();
    }
}
