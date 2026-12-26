using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// A shipped campaign or adventure played from its first scene to its last without a model: the walkthrough game master
/// (<see cref="WalkthroughGameMaster"/>) names every planned check, fight and reward of each scene and takes its way out, the
/// automatic player follows its suggestions, fights and makes the level choices. One scripted run per adventure, whatever
/// the content becomes: a scene that cannot be left, a planned roll the rules refuse or a fight that never ends fails here.
/// Walks are long: the tests are spread over one class per campaign, which xUnit runs at the same time.
/// </summary>
internal sealed record Walkthrough(AutoPlayStop Stop, AutoPlayReport Report, GameEngine Engine)
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    public GameSession Session => Engine.Session;

    public string Describe() => $"{Stop.Reason} {Stop.Detail}\n" + AutoPlayReportWriter.Markdown(Report, Engine.Session);

    /// <summary>A campaign (or one adventure) played by a pregenerated character, with its suggested companion or alone.</summary>
    public static async Task<Walkthrough> Play(string classId, ulong seed, string? campaign, string? adventure, bool companion, bool fights = true,
        Language language = Language.French, int maxInputs = 400, Func<GameSession, bool>? until = null, Action<GameSession>? prepare = null)
    {
        var library = new SettingLibrary(Rules, new MemoryDocumentStore());
        var (setting, start) = library.Setup(null, campaign, adventure);
        // A campaign starts with its first adventure.
        int level = (start ?? setting!.Adventures[0]).Level;
        var hero = Builds.AtLevel(Pregenerated.OfClass(classId)!, level, Rules.Catalog);
        IReadOnlyList<NewCompanion> companions = companion
            ? [new NewCompanion(Rules.CreateCharacter(Builds.AtLevel(Pregenerated.CompanionFor(hero), level, Rules.Catalog)))]
            : [];
        var session = GameSession.Create("walk", "Walk", Rules, Rules.CreateCharacter(hero), language, seed, adventure: start, setting: setting,
            companions: companions);
        prepare?.Invoke(session);
        // Saved after each step as an interface does, each save adding to the one before.
        var games = new GameRepository(new MemoryDocumentStore());
        games.Save(session);
        var gm = new WalkthroughGameMaster { Fights = fights };
        var report = new AutoPlayReport { GameId = session.Id, Language = language };
        var recorder = new AutoPlayRecorder(report);
        var recorded = recorder.Record(gm, "gm");
        // A walk that only has to come to something stops there.
        using var reached = new CancellationTokenSource();
        var player = new AutoPlayer(
            () => gm.Engine = new GameEngine(games.Find(session.Id), Rules, recorded, options: new GameEngineOptions { NarrateEncounterHighlights = false }),
            s =>
            {
                games.Save(s);
                if (until?.Invoke(s) == true)
                    reached.Cancel();
            }, new SuggestionPolicy(seed), recorder, new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = maxInputs });
        var stop = await player.RunAsync(reached.Token);
        Assert.Equal(GameRepository.Serialize(gm.Engine!.Session), GameRepository.Serialize(games.Find(session.Id)));
        return new Walkthrough(stop, report, gm.Engine);
    }

    /// <summary>Answers are only sent back by nets (a reward that needs an item put down, a request to a companion the walk ignores), never for their format or their actions.</summary>
    public void AssertOnlyNetsSentAnswersBack() => Assert.All(Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
}
