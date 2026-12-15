using Rpg.AI;
using Rpg.Server.Data;

namespace Rpg.Server;

/// <summary>The models of each account, by role (replaced by scripted models in tests).</summary>
public interface IAccountModels
{
    IModelSet For(int accountId);
}

/// <summary>
/// The models of an account, role by role ("gm", "summarizer", "author", "key-moments"). The game master: the account's choice
/// (<see cref="AccountService.ModelChoices"/>: Server Test Model, or a module of its bridge), else the first ready module of its
/// connected bridge, else Server Test Model when Soroto Server offers it; nothing → a clear <see cref="LlmException"/> before any
/// call. The summarizer and the author use their own choice, else the game master's model. No model runs on the server except
/// Server Test Model.
/// </summary>
public sealed class AccountModels(AccountService accounts, IModelModules modules,
    IHttpClientFactory httpClients, IConfiguration configuration, ServerSettingsService serverSettings) : IAccountModels
{
    public const string GameMasterRole = "gm";
    public const string SummarizerRole = "summarizer";
    public const string AuthorRole = "author";
    public const string KeyMomentsRole = "key-moments";

    public static readonly IReadOnlyList<string> Roles = [GameMasterRole, SummarizerRole, AuthorRole, KeyMomentsRole];

    /// <summary>Server Test Model is offered: turned on in Soroto Server, never in local mode (the models are the machine's own).</summary>
    public bool OffersServerTestModel => !modules.Local && serverSettings.ServerTestModel().Enabled;

    /// <summary>Where the models come from: the bridge, or this machine in local mode.</summary>
    public IModelModules Modules => modules;

    public IModelSet For(int accountId) => new Models(this, accountId);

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
        if (modules.Find(accountId) is { Modules.Count: > 0 } host)
            return (host.Modules.FirstOrDefault(m => m.Ready) ?? host.Modules[0]).Id;
        return OffersServerTestModel ? ModelChoice.ServerTestModule : null;
    }

    private ILlmProvider Provider(int accountId, string? module)
    {
        if (module is null)
            throw modules.Local
                ? new LlmException(
                    "Aucun modèle d’IA n’est configuré : ajoutez-en un dans la fenêtre de Soroto (icône de la zone de notification).",
                    "No AI model is set up: add one in the Soroto window (notification area icon).",
                    failure: LlmFailure.NotFound)
                : new LlmException(
                    "Aucun modèle d’IA n’est disponible pour votre compte : lancez le pont Soroto sur votre ordinateur (page Outils pour l’installer).",
                    "No AI model is available for your account: start the Soroto bridge on your computer (Tools page to install it).",
                    failure: LlmFailure.NotFound);
        if (module == ModelChoice.ServerTestModule)
        {
            // Read on every call: Soroto Server may turn it off or change it while the server runs.
            var test = serverSettings.ServerTestModel();
            if (!OffersServerTestModel)
                throw new LlmException("Server Test Model est désactivé sur ce serveur : choisissez un modèle de votre pont dans les Outils.",
                    "Server Test Model is turned off on this server: choose a model of your bridge in the Tools.", failure: LlmFailure.NotFound);
            return LlmProviderFactory.Create(new LlmProviderOptions
            {
                Kind = LlmProviderKind.ServerTestModel,
                BaseUrl = Endpoints.ServerTestUrl(configuration, serverSettings),
                Model = test.Model,
            }, httpClients.CreateClient());
        }
        return modules.Provider(accountId, module);
    }

    /// <summary>The name of a role in the account's choices and in the API.</summary>
    public static string RoleName(ModelRole role) => role switch
    {
        ModelRole.Summarizer => SummarizerRole,
        ModelRole.Author => AuthorRole,
        ModelRole.KeyMoments => KeyMomentsRole,
        _ => GameMasterRole,
    };

    /// <summary>One provider per module: roles sharing a module share the provider (the same instance).</summary>
    private sealed class Models(AccountModels owner, int accountId) : IModelSet
    {
        private readonly IReadOnlyDictionary<string, string?> _effective = owner.Effective(accountId);
        private readonly Dictionary<string, ILlmProvider> _providers = [];

        public ILlmProvider For(ModelRole role)
        {
            var module = _effective[RoleName(role)];
            if (!_providers.TryGetValue(module ?? "", out var provider))
                _providers[module ?? ""] = provider = new DeferredProvider(() => owner.Provider(accountId, module));
            return provider;
        }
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

    public Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default) => Provider.ContextTokensAsync(cancellationToken);

    public bool AllowsAdultContent => Provider.AllowsAdultContent;
}
