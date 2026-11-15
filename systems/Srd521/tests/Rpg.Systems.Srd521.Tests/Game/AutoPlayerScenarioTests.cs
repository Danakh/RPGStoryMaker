using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// The automatic player through the first adventure, over the GM answers of the class scenarios
/// (systems/Srd521/scenarios/sanctuaire-*.json): its own inputs (the generic one, the scripts give no suggestions), the
/// fights played by the SRD's automatic turn, rolls confirmed, the level reached at the end and its choices made.
/// </summary>
public class AutoPlayerScenarioTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    private sealed record AutoRun(AutoPlayStop Stop, AutoPlayReport Report, GameEngine Engine, int ResponsesLeft)
    {
        public CharacterSheet Sheet => ((Srd521PlayerCharacter)Engine.Character).Sheet;

        public string Describe() => $"{Stop.Reason} {Stop.Detail}\n" + AutoPlayReportWriter.Markdown(Report, Engine.Session);
    }

    private static async Task<AutoRun> Play(string file, CharacterSheet sheet, ulong seed)
    {
        var script = ScenarioScript.Load(Path.Combine(ClassScenarioTests.RepositoryRoot(), "systems", "Srd521", "scenarios", file));
        var adventure = Rules.Adventures.Single(a => a.Id == script.Adventure);
        var session = GameSession.Create("auto", adventure.Title.French, Rules, Rules.CreateCharacter(sheet), Language.French, seed, script.Premise, adventure);
        var save = GameRepository.Serialize(session);
        var provider = script.CreateProvider();
        var report = new AutoPlayReport { GameId = session.Id, Language = Language.French };
        var recorder = new AutoPlayRecorder(report);
        var gm = recorder.Record(provider, "gm");
        GameEngine? engine = null;
        var player = new AutoPlayer(
            () => engine = new GameEngine(GameRepository.Deserialize(save), Rules, gm, options: new GameEngineOptions { NarrateEncounterHighlights = false }),
            s => save = GameRepository.Serialize(s), new SuggestionPolicy(seed), recorder, new AutoPlayerOptions { MaxConsecutiveFailures = 1 });
        var stop = await player.RunAsync();
        return new AutoRun(stop, report, engine!, provider.RemainingResponses);
    }

    [Fact]
    public async Task Fighter_PlaysTheShrineToTheEnd()
    {
        var run = await Play("sanctuaire-guerrier-fr.json", Combat.FightTests.Thorin(), seed: 3);

        Assert.True(run.Stop.Reason == AutoPlayStopReason.Completed && run.ResponsesLeft == 0, run.Describe());
        var summary = AutoPlaySummary.Of(run.Report);
        // The inn left without its planned reward: asked once, then forgone; the rest beside the zombie: asked once, then kept.
        Assert.Equal(2, summary.RejectedAnswers);
        Assert.Equal(1, summary.Nets[GmAnswerRejected.MissedRewards]);
        Assert.Equal(1, summary.Nets[GmAnswerRejected.PeacefulNearFoe]);
        Assert.Equal(3, summary.Fights);
        Assert.Equal(4, summary.ScenesReached);
        Assert.Equal(1, summary.AdventuresCompleted);
        Assert.Equal(1, summary.LevelUps);
        Assert.True(summary.EncounterCommands >= 3);
        Assert.True(summary.Rolls >= 2);
        Assert.Equal(2, run.Sheet.Level);
        // The scripts give no suggestions: the generic input, then heading for an exit of the scene when it is sent again.
        Assert.All(run.Report.Inputs, i => Assert.Contains(i.Source, new[] { AutoPlayInputSource.Fallback, AutoPlayInputSource.Exit }));
        Assert.Equal(AutoPlayInputSource.Fallback, run.Report.Inputs[0].Source);
        Assert.Contains(run.Report.Events, e => e.Kind == AutoPlayEventKind.Action && e.Text.StartsWith("rest"));
    }

    [Fact]
    public async Task Wizard_PlaysTheShrine_AndMakesHerLevelChoices()
    {
        var run = await Play("sanctuaire-magicien-fr.json", Characters.MagicTests.Elora(), seed: 2);

        Assert.True(run.Stop.Reason == AutoPlayStopReason.Completed && run.ResponsesLeft == 0, run.Describe());
        Assert.Equal(2, run.Sheet.Level);
        Assert.Null(run.Engine.Character.PendingChoices);
        Assert.True(run.Report.ChoicesMade >= 1, run.Describe());
        Assert.Contains(run.Report.Events, e => e.Kind == AutoPlayEventKind.Choices);
    }
}
