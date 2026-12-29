using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rpg.AI;

/// <summary>A picture to draw.</summary>
/// <param name="Prompt">What to draw, in English (image models read English best).</param>
/// <param name="NegativePrompt">What to keep out, for the servers that take it; null: none.</param>
/// <param name="Seed">The same seed draws the same picture again; null: a new one each time.</param>
public sealed record ImageRequest(string Prompt, string? NegativePrompt = null, int Width = 512, int Height = 640, long? Seed = null);

/// <summary>A drawn picture: its bytes and their type ("image/png", "image/jpeg"…).</summary>
public sealed record GeneratedImage(byte[] Bytes, string MediaType)
{
    /// <summary>A picture embedded in an assembly (the portrait shipped with a ready-made character); null: no such resource.</summary>
    public static GeneratedImage? Embedded(System.Reflection.Assembly assembly, string resource, string mediaType = "image/jpeg")
    {
        using var stream = assembly.GetManifestResourceStream(resource);
        if (stream is null)
            return null;
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return new GeneratedImage(bytes.ToArray(), mediaType);
    }
}

/// <summary>
/// A model that draws pictures (not an <see cref="ILlmProvider"/>: no conversation). Errors surface as <see cref="LlmException"/>s,
/// like the chat models', so that the interfaces explain them the same way.
/// </summary>
public interface IImageProvider
{
    Task<GeneratedImage> GenerateAsync(ImageRequest request, CancellationToken cancellationToken = default);

    /// <summary>Several pictures, one after the other, each given as soon as it is drawn.</summary>
    async IAsyncEnumerable<GeneratedImage> GenerateAllAsync(IReadOnlyList<ImageRequest> requests, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var request in requests)
            yield return await GenerateAsync(request, cancellationToken);
    }

    /// <summary>The models the server offers (also the connectivity check); empty when it cannot say.</summary>
    Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default);

    /// <summary>The models the server offers with what is known of them, and the one it has loaded now (also the connectivity check).</summary>
    async Task<ImageServerInfo> DescribeAsync(CancellationToken cancellationToken = default) =>
        new([.. (await ListModelsAsync(cancellationToken)).Select(id => new ImageModelInfo(id, id))], null);
}

/// <summary>A model an image server can draw with: its id (what to ask for), a name, and the size and steps it draws best at.</summary>
public sealed record ImageModelInfo(string Id, string Name, string? Description = null, int? Width = null, int? Height = null, int? Steps = null, string? Link = null);

/// <summary>What an image server offers: its ready models, and the one loaded now (null: none, or it cannot say).</summary>
public sealed record ImageServerInfo(IReadOnlyList<ImageModelInfo> Models, string? Current);

/// <summary>The kinds of image server Soroto can call.</summary>
public enum ImageProviderKind
{
    /// <summary>The Stable Diffusion web UI API (<c>/sdapi/v1/txt2img</c>): AUTOMATIC1111, Forge, SD.Next, stable-diffusion.cpp's server.</summary>
    StableDiffusionWebUi,
    /// <summary>The OpenAI images API (<c>/v1/images/generations</c>): OpenAI, LocalAI, stable-diffusion.cpp's server…</summary>
    OpenAiImages,
    /// <summary>stable-diffusion.cpp's own API (<c>/sdcpp/v1</c>): its recipes are the models to choose from, each with its own settings.</summary>
    StableDiffusionCpp,
}

/// <summary>An image server offered in the interfaces: its default address, whether it needs a key, how large it draws by default.</summary>
/// <param name="Steps">Null: the model's own (stable-diffusion.cpp's recipes).</param>
public sealed record ImagePreset(string Id, string DisplayName, ImageProviderKind Kind, string BaseUrl, bool RequiresApiKey = false, int Width = 512, int Height = 640, int? Steps = 20);

public static class ImagePresets
{
    public static ImagePreset StableDiffusionWebUi { get; } = new("sd-webui", "Stable Diffusion web UI (AUTOMATIC1111, Forge, SD.Next)", ImageProviderKind.StableDiffusionWebUi, "http://127.0.0.1:7860");

    public static ImagePreset StableDiffusionCpp { get; } = new("sd-cpp", "stable-diffusion.cpp (sd-server)", ImageProviderKind.StableDiffusionCpp, "http://127.0.0.1:1235", Width: 768, Height: 960, Steps: null);

    public static ImagePreset OpenAiCompatible { get; } = new("openai-images", "OpenAI-compatible images API (LocalAI…)", ImageProviderKind.OpenAiImages, "http://127.0.0.1:8080/v1");

    public static ImagePreset OpenAi { get; } = new("openai", "OpenAI", ImageProviderKind.OpenAiImages, "https://api.openai.com/v1", RequiresApiKey: true, Width: 1024, Height: 1536);

    public static IReadOnlyList<ImagePreset> All { get; } = [StableDiffusionWebUi, StableDiffusionCpp, OpenAiCompatible, OpenAi];

    public static ImagePreset? Find(string? id) => All.FirstOrDefault(p => p.Id == id);
}

/// <summary>What an image server needs: address, model (empty: the server's own), key, number of steps (null: the server's or the model's own).</summary>
public sealed record ImageProviderOptions(ImageProviderKind Kind, string BaseUrl, string? Model = null, string? ApiKey = null, int? Steps = null);

public static class ImageProviders
{
    public static IImageProvider Create(ImageProviderOptions options, HttpClient http) => options.Kind switch
    {
        ImageProviderKind.OpenAiImages => new OpenAiImageProvider(http, options),
        ImageProviderKind.StableDiffusionCpp => new StableDiffusionCppProvider(http, options),
        _ => new StableDiffusionWebUiProvider(http, options),
    };

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    internal static async Task<HttpResponseMessage> SendAsync(HttpClient http, HttpRequestMessage request, string server, CancellationToken cancellationToken)
    {
        try
        {
            var response = await http.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
                return response;
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var status = (int)response.StatusCode;
            response.Dispose();
            var detail = Detail(body);
            throw response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new LlmException(
                    $"{server} refuse la clé d’API ({status}).", $"{server} refused the API key ({status}).", failure: LlmFailure.Unauthorized),
                HttpStatusCode.NotFound => new LlmException(
                    $"{server} ne connaît pas cette adresse ou ce modèle (404). {detail}".Trim(), $"{server} does not know this address or model (404). {detail}".Trim(), failure: LlmFailure.NotFound),
                HttpStatusCode.TooManyRequests => new LlmException(
                    $"{server} : limite d’usage atteinte (429).", $"{server}: usage limit reached (429).", failure: LlmFailure.RateLimited),
                _ => new LlmException($"{server} a refusé l’image ({status}). {detail}".Trim(), $"{server} refused the picture ({status}). {detail}".Trim()),
            };
        }
        catch (HttpRequestException ex)
        {
            throw new LlmException($"{server} ne répond pas à {request.RequestUri?.GetLeftPart(UriPartial.Authority)} : {ex.Message}",
                $"{server} does not answer at {request.RequestUri?.GetLeftPart(UriPartial.Authority)}: {ex.Message}", ex, LlmFailure.Unreachable);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LlmException($"{server} n’a pas répondu à temps.", $"{server} did not answer in time.", ex, LlmFailure.Timeout);
        }
    }

    /// <summary>The message of an error body (OpenAI's <c>error.message</c>, the web UI's <c>detail</c> / <c>error</c>), cut short.</summary>
    private static string Detail(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            string? text = root.ValueKind != JsonValueKind.Object ? null
                : root.TryGetProperty("error", out var error) ? error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var message) ? message.GetString() : error.ToString()
                : root.TryGetProperty("detail", out var detail) ? detail.ToString()
                : null;
            return Short(text ?? body);
        }
        catch (JsonException)
        {
            return Short(body);
        }
    }

    private static string Short(string text) => text.Length > 300 ? text[..300] + "…" : text.Trim();

    /// <summary>The type of an image from its first bytes (PNG, JPEG, WebP); PNG when unknown.</summary>
    public static string MediaType(ReadOnlySpan<byte> bytes) =>
        bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? "image/jpeg"
        : bytes.Length > 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes[8..12].SequenceEqual("WEBP"u8) ? "image/webp"
        : "image/png";

    /// <summary>The bytes are a picture of a kind Soroto keeps (PNG, JPEG, WebP).</summary>
    public static bool IsPicture(ReadOnlySpan<byte> bytes) => MediaType(bytes) != "image/png" || bytes.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G']);

    internal static GeneratedImage Decode(string? base64, string server)
    {
        if (string.IsNullOrEmpty(base64))
            throw new LlmException($"{server} n’a renvoyé aucune image.", $"{server} returned no picture.");
        // Some servers send a data URL.
        var comma = base64.StartsWith("data:", StringComparison.Ordinal) ? base64.IndexOf(',', StringComparison.Ordinal) : -1;
        try
        {
            var bytes = Convert.FromBase64String(comma >= 0 ? base64[(comma + 1)..] : base64);
            return new GeneratedImage(bytes, MediaType(bytes));
        }
        catch (FormatException ex)
        {
            throw new LlmException($"{server} a renvoyé une image illisible.", $"{server} returned an unreadable picture.", ex);
        }
    }

    internal static string Root(string baseUrl) => LlmPresets.PreferIpv4(baseUrl).Trim().TrimEnd('/');
}

/// <summary>
/// The Stable Diffusion web UI API: <c>POST /sdapi/v1/txt2img</c> (answer: base64 images), <c>GET /sdapi/v1/sd-models</c>.
/// AUTOMATIC1111 and Forge take <c>--api</c> (and <c>--cors-allow-origins</c> for the page); a model given is asked for through
/// <c>override_settings.sd_model_checkpoint</c>. The guidance scale and the sampler are the server's own: a distilled model
/// (Lightning, Turbo) needs a low CFG, set where the server starts (sd-server's <c>--cfg-scale</c>, the web UI's defaults).
/// </summary>
public sealed class StableDiffusionWebUiProvider(HttpClient http, ImageProviderOptions options) : IImageProvider
{
    private const string Server = "Stable Diffusion";

    private string Root
    {
        get
        {
            var root = ImageProviders.Root(options.BaseUrl);
            return root.EndsWith("/sdapi/v1", StringComparison.OrdinalIgnoreCase) ? root[..^"/sdapi/v1".Length] : root;
        }
    }

    public async Task<GeneratedImage> GenerateAsync(ImageRequest request, CancellationToken cancellationToken = default)
    {
        var body = new TextToImage(request.Prompt, request.NegativePrompt, request.Width, request.Height, options.Steps is { } steps ? Math.Clamp(steps, 1, 150) : null, request.Seed ?? -1,
            BatchSize: 1,
            OverrideSettings: string.IsNullOrWhiteSpace(options.Model) ? null : new Dictionary<string, string> { ["sd_model_checkpoint"] = options.Model.Trim() });
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{Root}/sdapi/v1/txt2img") { Content = JsonContent.Create(body, options: ImageProviders.Json) };
        Authorize(message);
        using var response = await ImageProviders.SendAsync(http, message, Server, cancellationToken);
        var answer = await response.Content.ReadFromJsonAsync<TextToImageAnswer>(ImageProviders.Json, cancellationToken);
        return ImageProviders.Decode(answer?.Images?.FirstOrDefault(), Server);
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, $"{Root}/sdapi/v1/sd-models");
        Authorize(message);
        using var response = await ImageProviders.SendAsync(http, message, Server, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            var models = JsonSerializer.Deserialize<List<WebUiModel>>(text, ImageProviders.Json) ?? [];
            return [.. models.Select(m => m.Title ?? m.ModelName).OfType<string>()];
        }
        catch (JsonException)
        {
            // A server that answers but does not list its models (stable-diffusion.cpp loads one at start).
            return [];
        }
    }

    private void Authorize(HttpRequestMessage message)
    {
        if (!string.IsNullOrWhiteSpace(options.ApiKey))
            message.Headers.Authorization = new("Bearer", options.ApiKey.Trim());
    }

    private sealed record TextToImage(
        string Prompt,
        [property: JsonPropertyName("negative_prompt")] string? NegativePrompt,
        int Width,
        int Height,
        int? Steps,
        long Seed,
        [property: JsonPropertyName("batch_size")] int BatchSize,
        [property: JsonPropertyName("override_settings")] Dictionary<string, string>? OverrideSettings);

    private sealed record TextToImageAnswer(List<string>? Images);

    private sealed record WebUiModel(string? Title, [property: JsonPropertyName("model_name")] string? ModelName);
}

/// <summary>
/// The OpenAI images API: <c>POST {base}/images/generations</c> (answer: <c>data[0].b64_json</c>, or a <c>url</c> fetched
/// then), <c>GET {base}/models</c>. The size is the closest the model takes for OpenAI's own models (GPT Image: 1024x1024,
/// 1024x1536, 1536x1024), the one asked for elsewhere.
/// </summary>
public sealed class OpenAiImageProvider(HttpClient http, ImageProviderOptions options) : IImageProvider
{
    private const string Server = "Images API";

    public async Task<GeneratedImage> GenerateAsync(ImageRequest request, CancellationToken cancellationToken = default)
    {
        var model = string.IsNullOrWhiteSpace(options.Model) ? null : options.Model.Trim();
        // GPT Image always answers in base64 and refuses response_format; the others answer a URL unless asked.
        var gptImage = model?.StartsWith("gpt-image", StringComparison.OrdinalIgnoreCase) == true;
        var body = new Generation(model, Prompt(request), 1, Size(request, gptImage), gptImage ? null : "b64_json");
        using var message = new HttpRequestMessage(HttpMethod.Post, $"{ImageProviders.Root(options.BaseUrl)}/images/generations")
        {
            Content = JsonContent.Create(body, options: ImageProviders.Json),
        };
        Authorize(message);
        using var response = await ImageProviders.SendAsync(http, message, Server, cancellationToken);
        var answer = await response.Content.ReadFromJsonAsync<GenerationAnswer>(ImageProviders.Json, cancellationToken);
        var first = answer?.Data?.FirstOrDefault();
        if (first?.B64Json is { Length: > 0 } data)
            return ImageProviders.Decode(data, Server);
        if (first?.Url is { Length: > 0 } url)
        {
            using var download = new HttpRequestMessage(HttpMethod.Get, url);
            using var image = await ImageProviders.SendAsync(http, download, Server, cancellationToken);
            var bytes = await image.Content.ReadAsByteArrayAsync(cancellationToken);
            return new GeneratedImage(bytes, image.Content.Headers.ContentType?.MediaType ?? ImageProviders.MediaType(bytes));
        }
        throw new LlmException($"{Server} n’a renvoyé aucune image.", $"{Server} returned no picture.");
    }

    /// <summary>The API takes no negative prompt: what to keep out goes at the end of the prompt.</summary>
    private static string Prompt(ImageRequest request) =>
        string.IsNullOrWhiteSpace(request.NegativePrompt) ? request.Prompt : $"{request.Prompt}. Avoid: {request.NegativePrompt}";

    private static string Size(ImageRequest request, bool gptImage) => !gptImage ? $"{request.Width}x{request.Height}"
        : request.Height > request.Width * 1.15 ? "1024x1536"
        : request.Width > request.Height * 1.15 ? "1536x1024"
        : "1024x1024";

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, $"{ImageProviders.Root(options.BaseUrl)}/models");
        Authorize(message);
        using var response = await ImageProviders.SendAsync(http, message, Server, cancellationToken);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            var list = JsonSerializer.Deserialize<ModelList>(text, ImageProviders.Json);
            return [.. (list?.Data ?? []).Select(m => m.Id).OfType<string>()];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private void Authorize(HttpRequestMessage message)
    {
        if (!string.IsNullOrWhiteSpace(options.ApiKey))
            message.Headers.Authorization = new("Bearer", options.ApiKey.Trim());
    }

    private sealed record Generation(string? Model, string Prompt, int N, string Size, [property: JsonPropertyName("response_format")] string? ResponseFormat);

    private sealed record GenerationAnswer(List<GenerationData>? Data);

    private sealed record GenerationData([property: JsonPropertyName("b64_json")] string? B64Json, string? Url);

    private sealed record ModelList(List<ModelId>? Data);

    private sealed record ModelId(string? Id);
}
