using Microsoft.AspNetCore.SignalR;
using Rpg.AI;
using Rpg.Server.Data;

namespace Rpg.Server;

/// <summary>The models one account's games talk to.</summary>
public interface IGameMasterModels
{
    ILlmProvider GameMaster();

    /// <summary>Model for scene and chapter summaries; null to use the game master's.</summary>
    ILlmProvider? Summarizer() => null;

    /// <summary>Model writing worlds, campaigns and adventures (content creation).</summary>
    ILlmProvider Author() => GameMaster();
}

/// <summary>The models of each account (replaced by scripted models in tests).</summary>
public interface IAccountModels
{
    IGameMasterModels For(int accountId);
}

/// <summary>
/// The models of an account, role by role ("gm", "summarizer", "author"): its choice (<see cref="AccountService.ModelChoices"/>)
/// — Server Test Model, or a module of its bridge —; without a choice, the first ready module of its connected bridge; without
/// a bridge, the game master falls back to the server's LLM settings (<see cref="LlmSettingsStore"/>, until the web page of
/// the player's models replaces them). The summarizer and the author use the game master's model unless chosen.
/// </summary>
public sealed class AccountModels(AccountService accounts, BridgeRegistry bridges, IHubContext<BridgeHub> hub, LlmSettingsStore settings,
    IHttpClientFactory httpClients, IConfiguration configuration, ServerSettingsService serverSettings) : IAccountModels
{
    public const string GameMasterRole = "gm";
    public const string SummarizerRole = "summarizer";
    public const string AuthorRole = "author";

    /// <summary>Configuration "Bridge:CallTimeout" (default 10 minutes): longest wait for one answer of a bridge.</summary>
    private TimeSpan BridgeTimeout => configuration.GetValue("Bridge:CallTimeout", TimeSpan.FromMinutes(10));

    public IGameMasterModels For(int accountId) => new Models(this, accountId);

    /// <summary>The provider of a module choice, or null when there is no choice.</summary>
    internal ILlmProvider? Chosen(int accountId, string role)
    {
        if (!accounts.ModelChoices(accountId).TryGetValue(role, out var module))
            return null;
        if (module == ModelChoice.ServerTestModule)
        {
            // Read on every call: ORACLE Server may turn it off or change it while the server runs.
            var test = serverSettings.ServerTestModel();
            if (!test.Enabled)
                throw new LlmException("Server Test Model est désactivé sur ce serveur : choisissez un modèle de votre pont dans les Outils.",
                    "Server Test Model is turned off on this server: choose a model of your bridge in the Tools.", failure: LlmFailure.NotFound);
            return LlmProviderFactory.Create(new LlmProviderOptions
            {
                Kind = LlmProviderKind.ServerTestModel,
                BaseUrl = Endpoints.ServerTestUrl(configuration, serverSettings),
                Model = test.Model,
            }, httpClients.CreateClient());
        }
        return new BridgeProvider(bridges, hub, accountId, module, BridgeTimeout);
    }

    internal ILlmProvider GameMaster(int accountId)
    {
        if (Chosen(accountId, GameMasterRole) is { } chosen)
            return chosen;
        if (bridges.Find(accountId) is { Modules.Count: > 0 } bridge)
            return new BridgeProvider(bridges, hub, accountId, (bridge.Modules.FirstOrDefault(m => m.Ready) ?? bridge.Modules[0]).Id, BridgeTimeout);
        return new SettingsGameMasterModels(settings, httpClients).GameMaster();
    }

    internal bool HasBridge(int accountId) => bridges.Find(accountId) is not null;

    internal IGameMasterModels Fallback() => new SettingsGameMasterModels(settings, httpClients);

    private sealed class Models(AccountModels owner, int accountId) : IGameMasterModels
    {
        public ILlmProvider GameMaster() => owner.GameMaster(accountId);

        public ILlmProvider? Summarizer() => owner.Chosen(accountId, SummarizerRole)
            ?? (!owner.HasBridge(accountId) ? owner.Fallback().Summarizer() : null);

        public ILlmProvider Author() => owner.Chosen(accountId, AuthorRole)
            ?? (!owner.HasBridge(accountId) ? owner.Fallback().Author() : GameMaster());
    }
}

/// <summary>Models from the server's LLM settings (<see cref="LlmSettingsStore"/>): the fallback of accounts without a bridge.</summary>
public sealed class SettingsGameMasterModels(LlmSettingsStore settings, IHttpClientFactory httpClients) : IGameMasterModels
{
    public ILlmProvider GameMaster() => LlmProviderFactory.Create(settings.Get(ModelRole.GameMaster), httpClients.CreateClient());

    public ILlmProvider? Summarizer() => settings.UsesGameMaster(ModelRole.Summarizer)
        ? null
        : LlmProviderFactory.Create(settings.Get(ModelRole.Summarizer), httpClients.CreateClient());

    public ILlmProvider Author() => LlmProviderFactory.Create(settings.Get(ModelRole.Author), httpClients.CreateClient());
}
