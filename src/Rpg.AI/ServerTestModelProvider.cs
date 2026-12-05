using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.AI;

/// <summary>
/// "Server Test Model": the model currently loaded in LM Studio on the machine running the game
/// (<see cref="LlmProviderKind.ServerTestModel"/>). The loaded model is looked up on every call through LM Studio's REST API
/// (<c>/api/v0/models</c>, entries in the "loaded" state), so loading another model in LM Studio is picked up at once;
/// the chat itself goes through the OpenAI-compatible API (<see cref="OpenAiCompatibleProvider"/>).
/// A model set in the options is used when it is among the loaded ones, else the first loaded model.
/// </summary>
public sealed class ServerTestModelProvider(HttpClient httpClient, LlmProviderOptions options) : ILlmProvider
{
    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
        await (await ChatProviderAsync(cancellationToken)).CompleteAsync(request, cancellationToken);

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var provider = await ChatProviderAsync(cancellationToken);
        await foreach (var chunk in provider.StreamAsync(request, cancellationToken))
            yield return chunk;
    }

    /// <summary>The loaded models; fails when none is loaded.</summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        var loaded = await LoadedModelsAsync(httpClient, options.BaseUrl, cancellationToken);
        return loaded.Count > 0 ? loaded : throw NoModelLoaded();
    }

    /// <summary>The context LM Studio loaded the model with (the one chosen, else the first loaded).</summary>
    public async Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default)
    {
        if (options.ContextTokens is { } set)
            return set;
        var loaded = (await ChatModelsAsync(httpClient, options.BaseUrl, cancellationToken)).Where(m => m.Loaded).ToList();
        return (loaded.FirstOrDefault(m => string.Equals(m.Id, options.Model.Trim(), StringComparison.OrdinalIgnoreCase)) ?? loaded.FirstOrDefault())?.ContextTokens;
    }

    private async Task<ILlmProvider> ChatProviderAsync(CancellationToken cancellationToken)
    {
        var loaded = await ListModelsAsync(cancellationToken);
        var model = loaded.FirstOrDefault(m => string.Equals(m, options.Model.Trim(), StringComparison.OrdinalIgnoreCase)) ?? loaded[0];
        return new OpenAiCompatibleProvider(httpClient, options with { Kind = LlmProviderKind.OpenAiCompatible, Model = model });
    }

    private static LlmException NoModelLoaded() => new(
        "Aucun modèle n'est chargé dans LM Studio sur la machine du serveur.",
        "No model is loaded in LM Studio on the server's machine.", failure: LlmFailure.NotFound);

    /// <summary>
    /// Chat models loaded in the LM Studio server at <paramref name="baseUrl"/> (its OpenAI-compatible URL, ".../v1").
    /// Errors (server down, not LM Studio) surface as <see cref="LlmException"/>s.
    /// </summary>
    public static async Task<IReadOnlyList<string>> LoadedModelsAsync(HttpClient httpClient, string baseUrl, CancellationToken cancellationToken = default) =>
        [.. (await ChatModelsAsync(httpClient, baseUrl, cancellationToken)).Where(m => m.Loaded).Select(m => m.Id)];

    /// <summary>
    /// Every chat model of the LM Studio server at <paramref name="baseUrl"/> (downloaded ones too), loaded ones first.
    /// Errors (server down, not LM Studio) surface as <see cref="LlmException"/>s.
    /// </summary>
    public static async Task<IReadOnlyList<LmStudioModel>> ChatModelsAsync(HttpClient httpClient, string baseUrl, CancellationToken cancellationToken = default)
    {
        var root = LlmPresets.PreferIpv4(baseUrl).Trim().TrimEnd('/');
        if (root.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            root = root[..^3];
        var url = $"{root}/api/v0/models";
        try
        {
            using var response = await httpClient.GetAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new LlmException(
                    $"Le serveur {root} ne répond pas comme LM Studio ({(int)response.StatusCode}).",
                    $"The server {root} does not answer like LM Studio ({(int)response.StatusCode}).",
                    failure: response.StatusCode == System.Net.HttpStatusCode.NotFound ? LlmFailure.NotFound : LlmFailure.Unavailable);
            var body = await response.Content.ReadFromJsonAsync<ModelList>(cancellationToken);
            return body?.Data?
                .Where(m => (m.Type is null or "llm" or "vlm") && !string.IsNullOrEmpty(m.Id))
                .Select(m => new LmStudioModel(m.Id!, m.State == "loaded", m.State == "loaded" ? m.LoadedContext : null))
                .OrderByDescending(m => m.Loaded)
                .ToList() ?? [];
        }
        catch (HttpRequestException ex)
        {
            throw new LlmException($"Impossible de joindre LM Studio ({root}) : {ex.Message}", $"Cannot reach LM Studio ({root}): {ex.Message}", ex, LlmFailure.Unreachable);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LlmException($"LM Studio ({root}) n'a pas répondu dans le délai imparti.", $"LM Studio ({root}) did not answer in time.", ex, LlmFailure.Timeout);
        }
        catch (System.Text.Json.JsonException ex)
        {
            throw new LlmException($"Le serveur {root} ne répond pas comme LM Studio.", $"The server {root} does not answer like LM Studio.", ex, LlmFailure.NotFound);
        }
    }

    private sealed record ModelList([property: JsonPropertyName("data")] IReadOnlyList<ModelEntry>? Data);

    private sealed record ModelEntry(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("type")] string? Type,
        [property: JsonPropertyName("state")] string? State,
        [property: JsonPropertyName("loaded_context_length")] int? LoadedContext = null);
}

/// <summary>A chat model known to LM Studio: its id, whether it is loaded in memory right now, and with which context (tokens).</summary>
public sealed record LmStudioModel(string Id, bool Loaded, int? ContextTokens = null);
