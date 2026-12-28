using Rpg.AI;
using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Hosting;
using Rpg.Server.Data;

namespace Rpg.Server;

/// <summary>
/// An account of the server for its <see cref="GameHost"/>: games, characters and content in the account's spaces of the saves
/// database (<see cref="AccountSaves"/>), the quotas set in Soroto Server, the model calls recorded
/// when the administration shows them, errors kept for Soroto Server's activity tab.
/// </summary>
public sealed class AccountSpace(int accountId, string saves, Func<AccountQuotas> quotas, Func<bool> recordModelCalls, RecentErrors? errors) : IPlayerSpace
{
    public int AccountId => accountId;

    public string Id => accountId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public IDocumentStore Store(string systemId) => AccountSaves.Store(saves, systemId, accountId);

    public HostQuotas Quotas => quotas() is var q ? new HostQuotas(q.Games, q.Characters, q.Contents) : HostQuotas.Unlimited;

    public bool RecordModelCalls => recordModelCalls();

    public void ReportError(Exception error) => errors?.Add(accountId, error);
}

/// <summary>Creates the <see cref="GameHost"/> of an account (registered scoped for the signed-in account of a request).</summary>
public sealed class GameHostFactory(IEnumerable<IGameRules> rules, IAccountModels models, IConfiguration configuration, ServerSettingsService serverSettings,
    AdminSettingsStore admin, LlmTraceStore traces, RecentErrors errors, IImageModels? images = null)
{
    /// <summary>Configuration "Saves", else RPG_SAVES_DIR, else "saves" (relative to the working directory, like the CLI).</summary>
    public static string SavesOf(IConfiguration configuration) =>
        configuration["Saves"] ?? Environment.GetEnvironmentVariable("RPG_SAVES_DIR") ?? "saves";

    /// <summary>Configuration "Game:SuggestActions" (default true): the GM suggests 2 or 3 next actions in each answer;
    /// "Game:CheckSceneRewards" (default false): leaving an adventure scene, the GM applies its forgotten rewards;
    /// "Game:GenerateScenes" (default true): out of an adventure's frame, the author model writes a scene;
    /// "Game:WriteIntroduction" (default true): at the start, the author model writes the hero's family or summoner;
    /// "Game:RewriteQuests" (default true): the author model fits the texts of an accepted quest to the game;
    /// "Game:WriteMaps" (default true): the author model draws the map of a place where a fight on a map breaks out;
    /// "Game:ReadIntents" (default true): a short call per input sorts what the player attempts, for the checks of the GM's answer;
    /// "Game:ReviewAnswers" (default: true at the low quality): the GM's model reads each answer again before the player does;
    /// "Game:Quality" (low or medium, default medium): how much the engine asks of the GM model (<see cref="Rpg.Game.GmQuality"/>).</summary>
    private readonly Rpg.Game.GameEngineOptions _engineOptions = new()
    {
        SuggestActions = configuration.GetValue("Game:SuggestActions", true),
        CheckSceneRewards = configuration.GetValue("Game:CheckSceneRewards", false),
        GenerateScenes = configuration.GetValue("Game:GenerateScenes", true),
        WriteIntroduction = configuration.GetValue("Game:WriteIntroduction", true),
        RewriteQuests = configuration.GetValue("Game:RewriteQuests", true),
        WriteMaps = configuration.GetValue("Game:WriteMaps", true),
        ReadIntents = configuration.GetValue("Game:ReadIntents", true),
        ReviewAnswers = configuration.GetValue("Game:ReviewAnswers", Rpg.Game.GmQualities.Reviews(QualityOf(configuration))),
        Quality = QualityOf(configuration),
    };

    private static Rpg.Game.GmQuality QualityOf(IConfiguration configuration) =>
        Rpg.Game.GmQualities.Parse(configuration.GetValue<string>("Game:Quality")) ?? Rpg.Game.GmQuality.Medium;

    public GameHost For(int accountId) => new(rules, models.For(accountId),
        new AccountSpace(accountId, SavesOf(configuration), serverSettings.Quotas, () => admin.Current.ShowLlmTrace, errors), _engineOptions, traces, images);
}
