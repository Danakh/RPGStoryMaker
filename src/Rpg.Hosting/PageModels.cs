using System.Runtime.CompilerServices;
using System.Text.Json;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>
/// The models of Soroto in the browser, set up in the page and kept in the visitor's browser (<paramref name="load"/> /
/// <paramref name="save"/>: a JSON text): OpenAI-compatible servers the page calls itself (OpenRouter, Ollama, LM Studio…, their
/// API key included) and the Soroto bridge of the visitor's computer (<see cref="BridgePageClient"/>: its modules). Without
/// either, nothing plays: every call is refused with a message that sends the player to the LLM page. Answers
/// <c>/api/models</c> as the server does, with the choice per role; as an <see cref="IModelSet"/>, each call goes to the model
/// its role uses at that moment.
/// </summary>
/// <param name="http">The client for the models' servers (in the browser: fetch).</param>
public sealed class PageModels(Func<string?>? load = null, Action<string>? save = null, HttpClient? http = null) : IModelSet, IImageModels
{
    private const string PagePrefix = "page-";
    private const string BridgePrefix = "bridge-";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The presets offered in the page: the servers a browser can call.</summary>
    public static IReadOnlyList<LlmPreset> Presets { get; } =
        [LlmPresets.OpenRouter, LlmPresets.Ollama, LlmPresets.LmStudio, LlmPresets.OpenAi, LlmPresets.LlamaCpp];

    /// <summary>The preset id of a server set by its address only.</summary>
    public const string CustomPreset = "openai-compatible";

    private sealed class Entry
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Preset { get; set; } = "";
        public string BaseUrl { get; set; } = "";
        public string Model { get; set; } = "";
        public string? ApiKey { get; set; }
        public int? ContextTokens { get; set; }
        /// <summary>Declared by the player: the model's terms allow adult content.</summary>
        public bool AdultContent { get; set; }
    }

    private sealed class Saved
    {
        public List<Entry> Models { get; set; } = [];
        public ImageModelSettings? Images { get; set; }
        public string? BridgeUrl { get; set; }
        public string? BridgeKey { get; set; }
        public Dictionary<string, string?> Choices { get; set; } = [];
    }

    private Saved? _loaded;

    /// <summary>Read on first use: the page reads the browser's storage after building the back end.</summary>
    private Saved _saved => _loaded ??= Load(load);
    private readonly HttpClient _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    private readonly Dictionary<string, LocalizedText?> _problems = [];

    /// <summary>The graphics card shared by the page's chat calls and its pictures.</summary>
    public GpuGate Gpu { get; } = new();

    private ImageModelSetup? _images;

    /// <summary>The page's image model (portraits): it frees the graphics card of the page's LM Studio and Ollama models.</summary>
    public ImageModelSetup Images => _images ??= new(() => _saved.Images, settings => { _saved.Images = settings; Save(); }, _http, LocalRuntimes, Gpu);

    /// <summary>The LM Studio and Ollama servers of the page's models.</summary>
    private IReadOnlyList<LocalChatRuntime> LocalRuntimes() => [.. _saved.Models
        .Select(m => m.Preset switch
        {
            "lmstudio" => new LocalChatRuntime(LocalRuntimeKind.LmStudio, m.BaseUrl),
            "ollama" => new LocalChatRuntime(LocalRuntimeKind.Ollama, m.BaseUrl),
            _ => null,
        })
        .OfType<LocalChatRuntime>()
        .DistinctBy(r => (r.Kind, LmStudioApi.Root(r.BaseUrl)))];

    public ImageModelChoice? Current => Images.Current;
    private BridgePageInfoDto? _bridge;
    private LocalizedText? _bridgeProblem;

    private static Saved Load(Func<string?>? load)
    {
        try
        {
            return load?.Invoke() is { Length: > 0 } text ? JsonSerializer.Deserialize<Saved>(text, Json) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    private void Save() => save?.Invoke(JsonSerializer.Serialize(_saved, Json));

    private static string GameMaster => ModelRole.GameMaster.Name();

    // ---- What the interface sees ----

    private IEnumerable<ModelOptionDto> Options(Language language)
    {
        foreach (var model in _saved.Models)
        {
            var problem = _problems.GetValueOrDefault(model.Id);
            yield return new(PagePrefix + model.Id, model.Name, model.Preset, model.Model, problem is null, problem?[language]);
        }
        if (_bridge is not null)
            foreach (var module in _bridge.Modules)
                yield return new(BridgePrefix + module.Id, module.Name, module.Kind, module.Model, module.Ready, module.Problem);
    }

    /// <summary>
    /// The model each role uses now: its choice, else the first ready model (a role other than the GM: the GM's); null when
    /// no model is set up or none answers.
    /// </summary>
    private Dictionary<string, string?> Effective(IReadOnlyList<ModelOptionDto> options)
    {
        string? Known(string? id) => id is not null && options.Any(o => o.Id == id) ? id : null;
        var gm = Known(_saved.Choices.GetValueOrDefault(GameMaster))
            ?? options.FirstOrDefault(o => o.Ready)?.Id;
        return ModelRoles.Chosen.ToDictionary(r => r, string? (r) => r == GameMaster ? gm : Known(_saved.Choices.GetValueOrDefault(r)) ?? gm);
    }

    public ModelsDto View(Language language)
    {
        var options = Options(language).ToList();
        return new ModelsDto(_bridge is not null, _bridge?.MachineName, options,
            ModelRoles.Chosen.ToDictionary(r => r, r => _saved.Choices.GetValueOrDefault(r)), Effective(options), Images: Images.View(language));
    }

    public PageModelsDto Settings(Language language) => new(
        [.. _saved.Models.Select(m => new PageModelDto(m.Id, m.Name, m.Preset, m.BaseUrl, m.Model, !string.IsNullOrEmpty(m.ApiKey), m.ContextTokens, m.AdultContent))],
        _saved.BridgeUrl is { } url ? new PageBridgeDto(url, _bridge is not null, _bridge?.MachineName, _bridgeProblem?[language]) : null);

    // ---- Changes ----

    public ModelsDto Choose(ModelChoiceRequest request, Language language)
    {
        if (!ModelRoles.Chosen.Contains(request.Role))
            throw new LocalizedException($"Rôle inconnu : {request.Role}.", $"Unknown role: {request.Role}.");
        if (request.Module is { } module && Options(language).All(o => o.Id != module))
            throw new LocalizedException($"Modèle inconnu : {module}.", $"Unknown model: {module}.");
        _saved.Choices[request.Role] = request.Module;
        Save();
        return View(language);
    }

    /// <summary>Adds or changes a model, then tests it.</summary>
    public async Task<PageModelsDto> SaveModelAsync(PageModelRequest request, Language language, CancellationToken cancellationToken = default)
    {
        var preset = request.Preset == CustomPreset ? null
            : Presets.FirstOrDefault(p => p.Id == request.Preset) ?? throw new LocalizedException(
                $"Type de modèle inconnu : {request.Preset}.", $"Unknown model type: {request.Preset}.");
        var url = (string.IsNullOrWhiteSpace(request.BaseUrl) ? preset?.BaseUrl : request.BaseUrl)?.Trim().TrimEnd('/');
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new LocalizedException("Adresse du serveur invalide (http:// ou https://).", "Invalid server address (http:// or https://).");
        if (string.IsNullOrWhiteSpace(request.Model))
            throw new LocalizedException("Indiquez le modèle (son identifiant sur le serveur).", "Give the model (its id on the server).");
        var entry = request.Id is { } id
            ? _saved.Models.FirstOrDefault(m => m.Id == id) ?? throw new LocalizedException($"Modèle inconnu : {id}.", $"Unknown model: {id}.")
            : new Entry { Id = NewId() };
        // The form sends back the name it shows: one made from the model follows the model, only a name the player typed is kept.
        bool automaticName = string.IsNullOrWhiteSpace(request.Name) || (request.Id is not null && request.Name.Trim() == AutomaticName(entry));
        entry.Preset = request.Preset;
        entry.BaseUrl = url;
        entry.Model = request.Model.Trim();
        entry.Name = automaticName ? AutomaticName(entry) : request.Name!.Trim();
        entry.ContextTokens = request.ContextTokens is > 0 ? request.ContextTokens : null;
        entry.AdultContent = request.AdultContent;
        if (request.ApiKey is not null)
            entry.ApiKey = string.IsNullOrWhiteSpace(request.ApiKey) ? null : request.ApiKey.Trim();
        if (preset is { RequiresApiKey: true } && entry.ApiKey is null)
            throw new LocalizedException($"{preset.DisplayName} demande une clé d’API.", $"{preset.DisplayName} needs an API key.");
        if (!_saved.Models.Contains(entry))
            _saved.Models.Add(entry);
        Save();
        await CheckAsync(entry, cancellationToken);
        return Settings(language);
    }

    private static string AutomaticName(Entry entry) =>
        $"{Presets.FirstOrDefault(p => p.Id == entry.Preset)?.DisplayName ?? new Uri(entry.BaseUrl).Host} — {entry.Model}";

    private string NewId()
    {
        for (int n = 1; ; n++)
            if (_saved.Models.All(m => m.Id != n.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public PageModelsDto DeleteModel(string id, Language language)
    {
        _saved.Models.RemoveAll(m => m.Id == id);
        _problems.Remove(id);
        foreach (var role in ModelRoles.Chosen)
            if (_saved.Choices.GetValueOrDefault(role) == PagePrefix + id)
                _saved.Choices[role] = null;
        Save();
        return Settings(language);
    }

    /// <summary>Uses the bridge of this computer (its address and key), then asks it for its modules.</summary>
    public async Task<PageModelsDto> ConnectBridgeAsync(PageBridgeRequest request, Language language, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Key))
            throw new LocalizedException("Collez la clé que montre la fenêtre du pont.", "Paste the key the bridge's window shows.");
        _saved.BridgeUrl = BridgePageClient.Normalize(string.IsNullOrWhiteSpace(request.Url) ? BridgePageProtocol.DefaultUrl : request.Url);
        _saved.BridgeKey = request.Key.Trim();
        Save();
        await CheckBridgeAsync(cancellationToken);
        return Settings(language);
    }

    public PageModelsDto DisconnectBridge(Language language)
    {
        (_saved.BridgeUrl, _saved.BridgeKey, _bridge, _bridgeProblem) = (null, null, null, null);
        foreach (var role in ModelRoles.Chosen)
            if (_saved.Choices.GetValueOrDefault(role)?.StartsWith(BridgePrefix, StringComparison.Ordinal) == true)
                _saved.Choices[role] = null;
        Save();
        return Settings(language);
    }

    // ---- Tests ----

    /// <summary>Tests every model and asks the bridge for its modules (at start-up, and on demand).</summary>
    public async Task CheckAsync(CancellationToken cancellationToken = default) =>
        await Task.WhenAll([.. _saved.Models.Select(m => CheckAsync(m, cancellationToken)), CheckBridgeAsync(cancellationToken), Images.CheckAsync(cancellationToken)]);

    private async Task CheckAsync(Entry entry, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var models = await Provider(entry).ListModelsAsync(timeout.Token);
            _problems[entry.Id] = models.Count > 0 && !models.Contains(entry.Model, StringComparer.OrdinalIgnoreCase)
                ? new LocalizedText($"Le serveur ne propose pas « {entry.Model} ».", $"The server does not offer \"{entry.Model}\".")
                : null;
        }
        catch (Exception ex) when (ex is LlmException or HttpRequestException or OperationCanceledException or JsonException or NotSupportedException)
        {
            var text = ex is LlmException model ? model.Text : LocalizedText.Invariant(ex.Message);
            _problems[entry.Id] = LocalizedText.Create(l => $"{text[l]} {Hint(entry.Preset)[l]}".Trim());
        }
    }

    /// <summary>
    /// The models a server offers (its <c>/models</c>), asked when the LLM page picks a type or an address, before anything is
    /// saved; a failure is not an error: the page lets the player type the model's id, and says what the server lacks.
    /// </summary>
    public async Task<PageModelScanDto> ScanAsync(PageModelScanRequest request, Language language, CancellationToken cancellationToken = default)
    {
        var preset = Presets.FirstOrDefault(p => p.Id == request.Preset);
        var url = (string.IsNullOrWhiteSpace(request.BaseUrl) ? preset?.BaseUrl : request.BaseUrl)?.Trim().TrimEnd('/');
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return new([], new LocalizedText("Adresse du serveur invalide (http:// ou https://).", "Invalid server address (http:// or https://).")[language]);
        var key = string.IsNullOrWhiteSpace(request.ApiKey)
            ? _saved.Models.FirstOrDefault(m => m.Id == request.Id)?.ApiKey
            : request.ApiKey.Trim();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var models = await Provider(new Entry { BaseUrl = url, ApiKey = key }).ListModelsAsync(timeout.Token);
            return new([.. models.Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase)],
                models.Count == 0 ? new LocalizedText("Le serveur ne propose aucun modèle (chargé ou téléchargé).", "The server offers no model (loaded or downloaded).")[language] : null);
        }
        catch (Exception ex) when (ex is LlmException or HttpRequestException or OperationCanceledException or JsonException or NotSupportedException)
        {
            if (cancellationToken.IsCancellationRequested)
                throw;
            var text = ex is LlmException model ? model.Text : LocalizedText.Invariant(ex.Message);
            return new([], $"{text[language]} {Hint(request.Preset)[language]}".Trim());
        }
    }

    /// <summary>What a browser needs from a local server: to accept calls from other sites (CORS).</summary>
    public static LocalizedText Hint(string preset) => preset switch
    {
        "ollama" => new("Ollama doit accepter cette page : lancez-le avec la variable OLLAMA_ORIGINS=* (ou l’adresse de la page).",
            "Ollama must accept this page: start it with the variable OLLAMA_ORIGINS=* (or the page's address)."),
        "lmstudio" => new("Dans LM Studio (onglet Developer), démarrez le serveur et cochez « Enable CORS ».",
            "In LM Studio (Developer tab), start the server and tick \"Enable CORS\"."),
        "openrouter" or "openai" => new("Vérifiez la clé d’API et le nom du modèle.", "Check the API key and the model's name."),
        _ => new("Le serveur doit accepter les appels d’autres sites (CORS).", "The server must accept calls from other sites (CORS)."),
    };

    private async Task CheckBridgeAsync(CancellationToken cancellationToken)
    {
        if (Bridge() is not { } bridge)
            return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            _bridge = await bridge.InfoAsync(timeout.Token);
            _bridgeProblem = null;
        }
        catch (Exception ex) when (ex is LlmException or HttpRequestException or OperationCanceledException or JsonException or NotSupportedException)
        {
            _bridge = null;
            _bridgeProblem = ex is LlmException model ? model.Text : LocalizedText.Invariant(ex.Message);
        }
    }

    private BridgePageClient? Bridge() =>
        _saved.BridgeUrl is { } url && _saved.BridgeKey is { } key ? new BridgePageClient(_http, url, key) : null;

    // ---- The models of the games ----

    private OpenAiCompatibleProvider Provider(Entry entry) => new(_http, new LlmProviderOptions
    {
        BaseUrl = entry.BaseUrl,
        Model = entry.Model,
        ApiKey = entry.ApiKey,
        ContextTokens = entry.ContextTokens,
        AdultContent = entry.AdultContent,
    });

    /// <summary>The provider of an option, as chosen now (null: no model).</summary>
    private ILlmProvider Provider(string? id, ModelRole role)
    {
        if (id is null)
            return new NoModel(role);
        if (id.StartsWith(PagePrefix, StringComparison.Ordinal) && _saved.Models.FirstOrDefault(m => PagePrefix + m.Id == id) is { } entry)
            return Provider(entry);
        if (id.StartsWith(BridgePrefix, StringComparison.Ordinal) && Bridge() is { } bridge)
        {
            var module = id[BridgePrefix.Length..];
            var info = _bridge?.Modules.FirstOrDefault(m => m.Id == module);
            return bridge.Provider(module, info?.ContextTokens, info?.AdultContent == true);
        }
        return new NoModel(role);
    }

    /// <summary>The model a role uses now; null when no model is set up.</summary>
    public string? EffectiveModel(ModelRole role) => role.In(Effective(Options(Languages.Default).ToList()));

    /// <summary>One provider per role, resolved at each call: a model chosen in the LLM page is used by the next call.</summary>
    public ILlmProvider For(ModelRole role) => new RoleProvider(this, role);

    /// <summary>Each call waits while a picture holds the graphics card (<see cref="Gpu"/>).</summary>
    private sealed class RoleProvider(PageModels owner, ModelRole role) : ILlmProvider
    {
        private ILlmProvider Current => owner.Provider(owner.EffectiveModel(role), role);

        public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            using var lease = await owner.Gpu.ChatAsync(cancellationToken);
            return await Current.CompleteAsync(request, cancellationToken);
        }

        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using var lease = await owner.Gpu.ChatAsync(cancellationToken);
            await foreach (var chunk in Current.StreamAsync(request, cancellationToken).WithCancellation(cancellationToken))
                yield return chunk;
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Current.ListModelsAsync(cancellationToken);

        public Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default) => Current.ContextTokensAsync(cancellationToken);

        public bool AllowsAdultContent => owner.EffectiveModel(role) is not null && Current.AllowsAdultContent;
    }

    /// <summary>No model set up in the page: every call is refused, with what to do.</summary>
    private sealed class NoModel(ModelRole role) : ILlmProvider
    {
        private LlmException Refused() => role == ModelRole.Author
            ? new("Aucun modèle d’IA n’écrit le contenu : ajoutez-en un dans la page LLM, ou copiez la consigne dans un chatbot puis importez sa réponse.",
                "No AI model writes the content: add one on the LLM page, or copy the prompt into a chatbot, then import its answer.",
                failure: LlmFailure.NotFound)
            : new("Aucun modèle d’IA n’est branché : ajoutez-en un dans la page LLM (une clé OpenRouter, Ollama, LM Studio, ou Claude Code et Codex par le pont Soroto).",
                "No AI model is plugged in: add one on the LLM page (an OpenRouter key, Ollama, LM Studio, or Claude Code and Codex through the Soroto bridge).",
                failure: LlmFailure.NotFound);

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw Refused();

        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            throw Refused();
#pragma warning disable CS0162 // An iterator needs a yield.
            yield break;
#pragma warning restore CS0162
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }
}
