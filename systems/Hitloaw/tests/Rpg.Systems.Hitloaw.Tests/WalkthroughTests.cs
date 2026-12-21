using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>The shipped adventure played from its first scene to its last without a model, planned checks, fights and rewards included.</summary>
public class WalkthroughTests
{
    private static readonly HitloawGameRules Rules = HitloawGameRules.Instance;

    [Theory]
    [InlineData("Maren", Language.French, 1)]
    [InlineData("Sive", Language.English, 2)]
    [InlineData("Dorrik", Language.French, 3)]
    [InlineData("Ilwen", Language.English, 4)]
    public async Task TheAdventure_IsPlayedToItsEnd(string name, Language language, int seed)
    {
        var (setting, start) = new SettingLibrary(Rules, new MemoryDocumentStore()).Setup(null, null, "the-well-of-threewells");
        var hero = Pregenerated.All.Single(c => c.Name == name);
        var session = GameSession.Create("walk", "Walk", Rules, new HitloawCharacter(hero), language, (ulong)seed, adventure: start, setting: setting,
            companions: [new NewCompanion(new HitloawCharacter(Pregenerated.CompanionFor(hero)))]);
        var save = GameRepository.Serialize(session);
        var gm = new WalkthroughGameMaster();
        var report = new AutoPlayReport { GameId = session.Id, Language = language };
        var recorder = new AutoPlayRecorder(report);
        var recorded = recorder.Record(gm, "gm");
        var player = new AutoPlayer(
            () => gm.Engine = new GameEngine(GameRepository.Deserialize(save), Rules, recorded, options: new GameEngineOptions { NarrateEncounterHighlights = false }),
            s => save = GameRepository.Serialize(s), new SuggestionPolicy((ulong)seed), recorder, new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 200 });

        var stop = await player.RunAsync();

        var described = $"{stop.Reason} {stop.Detail}\n" + AutoPlayReportWriter.Markdown(report, gm.Engine!.Session);
        Assert.True(stop.Reason == AutoPlayStopReason.Completed, described);
        Assert.All(gm.Engine.Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
        Assert.True(((HitloawCharacter)gm.Engine.Character).Sheet.ManaStone > 0 || gm.Engine.Character.Level > 5, described);
    }
}
