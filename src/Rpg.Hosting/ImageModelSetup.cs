using System.Text.Json;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>The image model as kept (the page's storage, local Soroto's <c>images.json</c>): the key in clear, its keeper protects it.</summary>
public sealed class ImageModelSettings
{
    public string Preset { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string? Model { get; set; }
    public string? ApiKey { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    /// <summary>Null: the model's own (stable-diffusion.cpp's recipes). Older copies kept 20, which is read as is.</summary>
    public int? Steps { get; set; }
    public string? Style { get; set; }
    public bool FreeGpu { get; set; } = true;
}

/// <summary>
/// The image model of a player (Soroto in the browser: <see cref="PageModels"/>; local Soroto): set, tested, described for the
/// LLM page, and offered to the game host as <see cref="IImageModels"/>. <paramref name="load"/>/<paramref name="save"/> keep the
/// settings where their owner keeps them; <paramref name="runtimes"/> are the local chat runtimes to unload while drawing
/// (LM Studio, Ollama), <paramref name="gpu"/> the gate the owner's chat calls take; <paramref name="prepare"/> runs before each
/// call to the image server (local Soroto starts it there).
/// </summary>
public sealed class ImageModelSetup(Func<ImageModelSettings?> load, Action<ImageModelSettings?> save, HttpClient http,
    Func<IReadOnlyList<LocalChatRuntime>> runtimes, GpuGate gpu,
    Func<ImageModelSettings, CancellationToken, Task>? prepare = null) : IImageModels
{
    private LocalizedText? _problem;
    private ImageServerInfo? _server;

    public bool IsSet => load() is not null;

    public ImageModelDto? View(Language language) => load() is { } settings
        ? new ImageModelDto(settings.Preset, settings.BaseUrl, settings.Model, !string.IsNullOrEmpty(settings.ApiKey), settings.Width, settings.Height,
            settings.Steps, settings.Style, settings.FreeGpu, _problem is null, _problem?[language], Options(_server, language), _server?.Current, ModelName(settings))
        : null;

    public ImageSetupDto Setup(Language language) => new(View(language), Recommended(language), StableDiffusionCppModels.Releases);

    private static IReadOnlyList<RecommendedImageModelDto> Recommended(Language language) => [.. StableDiffusionCppModels.All.Select(m =>
        new RecommendedImageModelDto(m.Id, m.Name, language.Pick(m.French, m.Description), m.License, m.Link, Math.Round(m.SizeGb, 1), m.Steps,
            [.. m.Files.Select(f => new ImageModelFileDto(f.Path, f.Url, f.SizeGb))], m.Recipe()))];

    /// <summary>A recommended model's description in the interface's language, else the server's own.</summary>
    private static string? Describe(ImageModelInfo model, Language language) =>
        StableDiffusionCppModels.All.FirstOrDefault(m => m.Id == model.Id) is { } known ? language.Pick(known.French, known.Description) : model.Description;

    /// <summary>The name of the model drawing: the one chosen (its name when the server described it), else the one loaded.</summary>
    private string? ModelName(ImageModelSettings settings)
    {
        var id = settings.Model ?? _server?.Current;
        return id is null ? null : _server?.Models.FirstOrDefault(m => m.Id == id)?.Name ?? id;
    }

    private static IReadOnlyList<ImageModelOptionDto> Options(ImageServerInfo? server, Language language) =>
        [.. (server?.Models ?? []).Select(m => new ImageModelOptionDto(m.Id, m.Name, Describe(m, language), m.Width, m.Height, m.Steps, m.Link))];

    /// <summary>Sets the image model, then tests it.</summary>
    public async Task<ImageSetupDto> SaveAsync(ImageModelRequest request, Language language, CancellationToken cancellationToken = default)
    {
        var preset = Preset(request.Preset);
        var url = Address(request.BaseUrl, preset);
        static int Size(int? value, int fallback) => value is { } v ? Math.Clamp(v / 64 * 64, 256, 2048) : fallback;
        var settings = load() ?? new ImageModelSettings();
        var key = request.ApiKey is null ? settings.ApiKey : string.IsNullOrWhiteSpace(request.ApiKey) ? null : request.ApiKey.Trim();
        if (preset.RequiresApiKey && key is null)
            throw new LocalizedException($"{preset.DisplayName} demande une clé d’API.", $"{preset.DisplayName} needs an API key.");
        if (request.Style?.Length > Rpg.Game.Images.Portraits.MaxTextLength)
            throw new LocalizedException("Style trop long.", "Style too long.");
        settings.Preset = preset.Id;
        settings.BaseUrl = url;
        settings.Model = string.IsNullOrWhiteSpace(request.Model) ? null : request.Model.Trim();
        settings.ApiKey = key;
        settings.Width = Size(request.Width, preset.Width);
        settings.Height = Size(request.Height, preset.Height);
        settings.Steps = request.Steps is { } steps ? Math.Clamp(steps, 1, 150) : null;
        settings.Style = string.IsNullOrWhiteSpace(request.Style) ? null : request.Style.Trim();
        settings.FreeGpu = request.FreeGpu;
        save(settings);
        await CheckAsync(cancellationToken);
        return Setup(language);
    }

    public ImageSetupDto Delete(Language language)
    {
        save(null);
        _problem = null;
        _server = null;
        return Setup(language);
    }

    /// <summary>Tests the image model: the server answers, and offers the model chosen.</summary>
    public async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        if (load() is not { } settings)
            return;
        try
        {
            _server = await DescribeAsync(Provider(settings), cancellationToken);
            _problem = settings.Model is { } model && _server.Models.Count > 0
                && !_server.Models.Any(m => m.Id.Contains(model, StringComparison.OrdinalIgnoreCase))
                ? new LocalizedText($"Le serveur d’images ne propose pas « {model} ».", $"The image server does not offer \"{model}\".")
                : null;
        }
        catch (Exception ex) when (Failed(ex))
        {
            _server = null;
            _problem = Problem(ex, settings.Preset);
        }
    }

    /// <summary>Asks a server for its models without saving anything (an empty key: the saved one).</summary>
    public async Task<ImageModelScanDto> ScanAsync(ImageModelScanRequest request, Language language, CancellationToken cancellationToken = default)
    {
        var preset = Preset(request.Preset);
        var key = string.IsNullOrWhiteSpace(request.ApiKey) ? load()?.ApiKey : request.ApiKey.Trim();
        try
        {
            var info = await DescribeAsync(Provider(new ImageModelSettings { Preset = preset.Id, BaseUrl = Address(request.BaseUrl, preset), ApiKey = key }), cancellationToken);
            return new ImageModelScanDto(Options(info, language), info.Current, null);
        }
        catch (Exception ex) when (Failed(ex))
        {
            return new ImageModelScanDto([], null, Problem(ex, preset.Id)[language]);
        }
    }

    private static async Task<ImageServerInfo> DescribeAsync(IImageProvider provider, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        return await provider.DescribeAsync(timeout.Token);
    }

    private static bool Failed(Exception ex) => ex is LlmException or HttpRequestException or OperationCanceledException or JsonException or NotSupportedException;

    private static LocalizedText Problem(Exception ex, string preset)
    {
        var text = ex switch
        {
            LlmException model => model.Text,
            OperationCanceledException => new LocalizedText("Le serveur d’images n’a pas répondu en 15 secondes (il dessine ou charge peut-être un modèle : réessayez).",
                "The image server did not answer within 15 seconds (it may be drawing or loading a model: try again)."),
            _ => LocalizedText.Invariant(ex.Message),
        };
        return LocalizedText.Create(l => $"{text[l]} {Hint(preset)[l]}".Trim());
    }

    private static ImagePreset Preset(string id) => ImagePresets.Find(id) ?? throw new LocalizedException(
        $"Type de modèle d’image inconnu : {id}.", $"Unknown image model type: {id}.");

    private static string Address(string? baseUrl, ImagePreset preset)
    {
        var url = (string.IsNullOrWhiteSpace(baseUrl) ? preset.BaseUrl : baseUrl).Trim().TrimEnd('/');
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? url
            : throw new LocalizedException("Adresse du serveur invalide (http:// ou https://).", "Invalid server address (http:// or https://).");
    }

    /// <summary>What a local image server needs: its API, and, called by a web page, calls from other sites (CORS).</summary>
    public static LocalizedText Hint(string preset) => preset switch
    {
        "sd-webui" => new("Lancez la web UI avec --api --cors-allow-origins=* (ou l’adresse de la page).",
            "Start the web UI with --api --cors-allow-origins=* (or the page's address)."),
        "sd-cpp" => new("Lancez sd-server avec --model-dir, un port libre (--listen-port 1235 : LM Studio prend 1234) et --cors-origins avec l’adresse de la page.",
            "Start sd-server with --model-dir, a free port (--listen-port 1235: LM Studio takes 1234) and --cors-origins with the page's address."),
        "openai" => new("Vérifiez la clé d’API et le nom du modèle (gpt-image-1…).", "Check the API key and the model's name (gpt-image-1…)."),
        _ => new("Le serveur doit accepter les appels d’autres sites (CORS).", "The server must accept calls from other sites (CORS)."),
    };

    private IImageProvider Provider(ImageModelSettings settings)
    {
        var preset = ImagePresets.Find(settings.Preset) ?? ImagePresets.StableDiffusionWebUi;
        var provider = ImageProviders.Create(new ImageProviderOptions(preset.Kind, settings.BaseUrl, settings.Model, settings.ApiKey, settings.Steps), http);
        return prepare is null ? provider : new PreparedProvider(provider, ct => prepare(settings, ct));
    }

    /// <summary>An image model whose server is made ready before each call.</summary>
    private sealed class PreparedProvider(IImageProvider inner, Func<CancellationToken, Task> prepare) : IImageProvider
    {
        public async Task<GeneratedImage> GenerateAsync(ImageRequest request, CancellationToken cancellationToken = default)
        {
            await prepare(cancellationToken);
            return await inner.GenerateAsync(request, cancellationToken);
        }

        public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        {
            await prepare(cancellationToken);
            return await inner.ListModelsAsync(cancellationToken);
        }

        public async Task<ImageServerInfo> DescribeAsync(CancellationToken cancellationToken = default)
        {
            await prepare(cancellationToken);
            return await inner.DescribeAsync(cancellationToken);
        }
    }

    /// <summary>
    /// The image model as set up now, sharing the graphics card with the local chat models when asked (unloaded while a picture is
    /// drawn, then loaded again).
    /// </summary>
    public ImageModelChoice? Current
    {
        get
        {
            if (load() is not { } settings)
                return null;
            var provider = Provider(settings);
            if (settings.FreeGpu)
                provider = new SharedGpuImageProvider(provider, gpu, runtimes(), http);
            return new ImageModelChoice(provider, settings.Style, settings.Width, settings.Height);
        }
    }
}
