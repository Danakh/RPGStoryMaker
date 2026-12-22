using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rpg.AI;

/// <summary>A chat model a local runtime has on disk; <see cref="Loaded"/>: in memory now; <see cref="MaxContext"/>: the longest context it takes, when the runtime says.</summary>
public sealed record LocalRuntimeModel(string Id, bool Loaded, int? MaxContext = null);

/// <summary>A download in progress or done: bytes so far and in all (null while unknown); <see cref="Done"/> or <see cref="Error"/> at the end.</summary>
public sealed record LocalDownload(long? Downloaded, long? Total, bool Done, string? Error);

/// <summary>
/// LM Studio's REST API (v1, LM Studio 0.4 or later): the models on disk and loaded, downloading (catalog id or Hugging Face
/// link), loading with a context, unloading. Errors surface as <see cref="HttpRequestException"/>s or <see cref="LlmException"/>s.
/// </summary>
public static class LmStudioApi
{
    /// <summary>The root of the server (without "/v1") from its OpenAI-compatible URL.</summary>
    public static string Root(string baseUrl)
    {
        var root = LlmPresets.PreferIpv4(baseUrl).Trim().TrimEnd('/');
        return root.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? root[..^3] : root;
    }

    /// <summary>The chat models on disk (embeddings left out), each with whether an instance is loaded.</summary>
    public static async Task<IReadOnlyList<LocalRuntimeModel>> ModelsAsync(HttpClient http, string baseUrl, CancellationToken cancellationToken = default) =>
        [.. (await ListAsync(http, baseUrl, cancellationToken)).Select(m => new LocalRuntimeModel(m.Key!, m.LoadedInstances is { Count: > 0 }, m.MaxContextLength))];

    private static async Task<IReadOnlyList<ModelEntry>> ListAsync(HttpClient http, string baseUrl, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync($"{Root(baseUrl)}/api/v1/models", cancellationToken);
        await EnsureAsync(response, cancellationToken);
        var list = await response.Content.ReadFromJsonAsync<ModelList>(Json, cancellationToken);
        return [.. (list?.Models ?? []).Where(m => m.Type is "llm" or null && !string.IsNullOrEmpty(m.Key))];
    }

    /// <summary>Loads <paramref name="model"/> (with <paramref name="contextTokens"/> when given) after unloading every other chat model: one graphics card.</summary>
    public static async Task LoadAsync(HttpClient http, string baseUrl, string model, int? contextTokens, CancellationToken cancellationToken = default)
    {
        var models = await ListAsync(http, baseUrl, cancellationToken);
        if (models.Any(m => Same(m.Key, model) && m.LoadedInstances is { Count: > 0 }))
            return;
        foreach (var instance in models.Where(m => !Same(m.Key, model)).SelectMany(m => m.LoadedInstances ?? []))
        {
            using var unloaded = await http.PostAsJsonAsync($"{Root(baseUrl)}/api/v1/models/unload", new { instance_id = instance.Id }, cancellationToken);
            await EnsureAsync(unloaded, cancellationToken);
        }
        object body = contextTokens is { } context ? new { model, context_length = context } : new { model };
        using var response = await http.PostAsJsonAsync($"{Root(baseUrl)}/api/v1/models/load", body, cancellationToken);
        await EnsureAsync(response, cancellationToken);
    }

    /// <summary>The chat model instances loaded now, each with the context it was loaded with (null when LM Studio does not say).</summary>
    public static async Task<IReadOnlyList<LoadedInstance>> LoadedAsync(HttpClient http, string baseUrl, CancellationToken cancellationToken = default) =>
        [.. (await ListAsync(http, baseUrl, cancellationToken))
            .SelectMany(m => (m.LoadedInstances ?? []).Where(i => !string.IsNullOrEmpty(i.Id)).Select(i => new LoadedInstance(m.Key!, i.Id!, i.Config?.ContextLength)))];

    /// <summary>Unloads one instance (to free the graphics card).</summary>
    public static async Task UnloadAsync(HttpClient http, string baseUrl, string instanceId, CancellationToken cancellationToken = default)
    {
        using var unloaded = await http.PostAsJsonAsync($"{Root(baseUrl)}/api/v1/models/unload", new { instance_id = instanceId }, cancellationToken);
        await EnsureAsync(unloaded, cancellationToken);
    }

    /// <summary>Loads <paramref name="model"/> again, leaving the other models as they are (after <see cref="UnloadAsync"/>).</summary>
    public static async Task ReloadAsync(HttpClient http, string baseUrl, string model, int? contextTokens, CancellationToken cancellationToken = default)
    {
        object body = contextTokens is { } context ? new { model, context_length = context } : new { model };
        using var response = await http.PostAsJsonAsync($"{Root(baseUrl)}/api/v1/models/load", body, cancellationToken);
        await EnsureAsync(response, cancellationToken);
    }

    /// <summary>A loaded instance of a model.</summary>
    public sealed record LoadedInstance(string Model, string Id, int? ContextTokens);

    /// <summary>Starts downloading a model (catalog id, or Hugging Face link with its quantization): the job id, or null when it is already there.</summary>
    public static async Task<string?> DownloadAsync(HttpClient http, string baseUrl, string model, string? quantization, CancellationToken cancellationToken = default)
    {
        object body = quantization is { Length: > 0 } ? new { model, quantization } : new { model };
        using var response = await http.PostAsJsonAsync($"{Root(baseUrl)}/api/v1/models/download", body, cancellationToken);
        await EnsureAsync(response, cancellationToken);
        var job = await response.Content.ReadFromJsonAsync<DownloadJob>(Json, cancellationToken);
        return job?.Status == "already_downloaded" ? null : job?.JobId;
    }

    /// <summary>Where a download job stands.</summary>
    public static async Task<LocalDownload> DownloadStatusAsync(HttpClient http, string baseUrl, string jobId, CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync($"{Root(baseUrl)}/api/v1/models/download/status/{Uri.EscapeDataString(jobId)}", cancellationToken);
        await EnsureAsync(response, cancellationToken);
        var job = await response.Content.ReadFromJsonAsync<DownloadJob>(Json, cancellationToken);
        return job?.Status switch
        {
            "completed" or "already_downloaded" => new LocalDownload(job.TotalSizeBytes, job.TotalSizeBytes, true, null),
            "failed" => new LocalDownload(job.DownloadedBytes, job.TotalSizeBytes, true, "LM Studio: download failed"),
            _ => new LocalDownload(job?.DownloadedBytes, job?.TotalSizeBytes, false, null),
        };
    }

    /// <summary>The same model id (LM Studio's keys are compared without case).</summary>
    public static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static async Task EnsureAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        string? message = null;
        try
        {
            using var document = JsonDocument.Parse(body);
            var error = document.RootElement.GetProperty("error");
            message = error.ValueKind == JsonValueKind.String ? error.GetString() : error.GetProperty("message").GetString();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            // Not LM Studio's error shape: the status says enough.
        }
        throw new LlmException($"LM Studio a refusé la demande ({(int)response.StatusCode}) : {message ?? body}",
            $"LM Studio refused the request ({(int)response.StatusCode}): {message ?? body}",
            failure: response.StatusCode == System.Net.HttpStatusCode.NotFound ? LlmFailure.NotFound : LlmFailure.Other);
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record ModelList(List<ModelEntry>? Models);

    private sealed record ModelEntry(string? Type, string? Key, [property: JsonPropertyName("loaded_instances")] List<Instance>? LoadedInstances,
        [property: JsonPropertyName("max_context_length")] int? MaxContextLength = null);

    private sealed record Instance(string? Id, InstanceConfig? Config = null);

    private sealed record InstanceConfig([property: JsonPropertyName("context_length")] int? ContextLength);

    private sealed record DownloadJob(
        [property: JsonPropertyName("job_id")] string? JobId,
        string? Status,
        [property: JsonPropertyName("total_size_bytes")] long? TotalSizeBytes,
        [property: JsonPropertyName("downloaded_bytes")] long? DownloadedBytes);
}

/// <summary>
/// Ollama's own API: the models pulled and loaded, pulling one (with its progress), loading one. Ollama swaps models by itself
/// when another is asked for. Errors surface as <see cref="HttpRequestException"/>s or <see cref="LlmException"/>s.
/// </summary>
public static class OllamaApi
{
    /// <summary>The root of the server (without "/v1") from its OpenAI-compatible URL.</summary>
    public static string Root(string baseUrl) => LmStudioApi.Root(baseUrl);

    /// <summary>The models pulled, each with whether it is in memory.</summary>
    public static async Task<IReadOnlyList<LocalRuntimeModel>> ModelsAsync(HttpClient http, string baseUrl, CancellationToken cancellationToken = default)
    {
        var tags = await http.GetFromJsonAsync<TagList>($"{Root(baseUrl)}/api/tags", Json, cancellationToken);
        var running = await http.GetFromJsonAsync<TagList>($"{Root(baseUrl)}/api/ps", Json, cancellationToken);
        var loaded = (running?.Models ?? []).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. (tags?.Models ?? []).Where(m => !string.IsNullOrEmpty(m.Name)).Select(m => new LocalRuntimeModel(m.Name!, loaded.Contains(m.Name!)))];
    }

    /// <summary>The same model: Ollama adds ":latest" to a tag without one.</summary>
    public static bool Same(string? a, string? b) => string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);

    private static string? Full(string? tag) => tag is null ? null : tag.Contains(':') ? tag.Trim() : tag.Trim() + ":latest";

    /// <summary>Pulls <paramref name="tag"/>, telling <paramref name="progress"/> as it goes; returns at the end.</summary>
    public static async Task PullAsync(HttpClient http, string baseUrl, string tag, Action<LocalDownload> progress, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Root(baseUrl)}/api/pull") { Content = JsonContent.Create(new { model = tag, stream = true }) };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new LlmException($"Ollama a refusé le téléchargement ({(int)response.StatusCode}).", $"Ollama refused the download ({(int)response.StatusCode}).");
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length == 0)
                continue;
            var status = JsonSerializer.Deserialize<PullStatus>(line, Json);
            if (status?.Error is { } error)
                throw new LlmException($"Ollama : {error}", $"Ollama: {error}");
            if (status?.Total is > 0)
                progress(new LocalDownload(status.Completed, status.Total, false, null));
        }
    }

    /// <summary>Loads <paramref name="tag"/> in memory (a request without prompt), kept for half an hour.</summary>
    public static async Task LoadAsync(HttpClient http, string baseUrl, string tag, CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsJsonAsync($"{Root(baseUrl)}/api/generate", new { model = tag, keep_alive = "30m" }, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new LlmException($"Ollama n’a pas pu charger {tag} ({(int)response.StatusCode}).", $"Ollama could not load {tag} ({(int)response.StatusCode}).");
    }

    /// <summary>The models in memory now.</summary>
    public static async Task<IReadOnlyList<string>> RunningAsync(HttpClient http, string baseUrl, CancellationToken cancellationToken = default)
    {
        var running = await http.GetFromJsonAsync<TagList>($"{Root(baseUrl)}/api/ps", Json, cancellationToken);
        return [.. (running?.Models ?? []).Select(m => m.Name).OfType<string>()];
    }

    /// <summary>Takes <paramref name="tag"/> out of memory at once (keep_alive 0), to free the graphics card.</summary>
    public static async Task UnloadAsync(HttpClient http, string baseUrl, string tag, CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsJsonAsync($"{Root(baseUrl)}/api/generate", new { model = tag, keep_alive = 0 }, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new LlmException($"Ollama n’a pas pu décharger {tag} ({(int)response.StatusCode}).", $"Ollama could not unload {tag} ({(int)response.StatusCode}).");
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record TagList(List<Tag>? Models);

    private sealed record Tag(string? Name);

    private sealed record PullStatus(string? Status, long? Total, long? Completed, string? Error);
}
