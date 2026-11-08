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
/// The models of an account, role by role ("gm", "summarizer", "author"). The game master: the account's choice
/// (<see cref="AccountService.ModelChoices"/>: Server Test Model, or a module of its bridge), else the first ready module of its
/// connected bridge, else Server Test Model when ORACLE Server offers it; nothing → a clear <see cref="LlmException"/> before any
/// call. The summarizer and the author use their own choice, else the game master's model. No model runs on the server except
/// Server Test Model.
/// </summary>
public sealed class AccountModels(AccountService accounts, BridgeRegistry bridges, IHubContext<BridgeHub> hub,
    IHttpClientFactory httpClients, IConfiguration configuration, ServerSettingsService serverSettings) : IAccountModels
{
    public const string GameMasterRole = "gm";
    public const string SummarizerRole = "summarizer";
    public const string AuthorRole = "author";

    public static readonly IReadOnlyList<string> Roles = [GameMasterRole, SummarizerRole, AuthorRole];

    /// <summary>Configuration "Bridge:CallTimeout" (default 10 minutes): longest wait for one answer of a bridge.</summary>
    private TimeSpan BridgeTimeout => configuration.GetValue("Bridge:CallTimeout", TimeSpan.FromMinutes(10));

    public IGameMasterModels For(int accountId) => new Models(this, accountId);

    /// <summary>
    /// The module each role uses now (a bridge module id, <see cref="ModelChoice.ServerTestModule"/>, or null when nothing is
    /// available) — what <see cref="For"/> would call.
    /// </summary>
    public IReadOnlyDictionary<string, string?> Effective(int accountId)
    {
        var choices = accounts.ModelChoices(accountId);
        var gm = choices.GetValueOrDefault(GameMasterRole) ?? DefaultModule(accountId);
        return Roles.ToDictionary(r => r, r => r == GameMasterRole ? gm : choices.GetValueOrDefault(r) ?? gm);
    }

    /// <summary>Without a choice: the first ready module of the bridge (else its first one), else Server Test Model if offered.</summary>
    private string? DefaultModule(int accountId)
    {
        if (bridges.Find(accountId) is { Modules.Count: > 0 } bridge)
            return (bridge.Modules.FirstOrDefault(m => m.Ready) ?? bridge.Modules[0]).Id;
        return serverSettings.ServerTestModel().Enabled ? ModelChoice.ServerTestModule : null;
    }

    private ILlmProvider Provider(int accountId, string? module)
    {
        if (module is null)
            throw new LlmException(
                "Aucun modèle d’IA n’est disponible pour votre compte : lancez le pont ORACLE sur votre ordinateur (page Outils pour l’installer).",
                "No AI model is available for your account: start the ORACLE bridge on your computer (Tools page to install it).",
                failure: LlmFailure.NotFound);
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

    private sealed class Models(AccountModels owner, int accountId) : IGameMasterModels
    {
        private readonly IReadOnlyDictionary<string, string?> _effective = owner.Effective(accountId);

        public ILlmProvider GameMaster() => new DeferredProvider(() => owner.Provider(accountId, _effective[GameMasterRole]));

        public ILlmProvider? Summarizer() => _effective[SummarizerRole] == _effective[GameMasterRole] ? null
            : new DeferredProvider(() => owner.Provider(accountId, _effective[SummarizerRole]));

        public ILlmProvider Author() => new DeferredProvider(() => owner.Provider(accountId, _effective[AuthorRole]));
    }
}

/// <summary>
/// A provider found on its first call: opening or creating a game needs no model, and "no model available" is only reported when a
/// model is really needed.
/// </summary>
public sealed class DeferredProvider(Func<ILlmProvider> resolve) : ILlmProvider
{
    private ILlmProvider? _provider;

    private ILlmProvider Provider => _provider ??= resolve();

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) => Provider.CompleteAsync(request, cancellationToken);

    public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => Provider.StreamAsync(request, cancellationToken);

    public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Provider.ListModelsAsync(cancellationToken);
}
