using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.AI;

/// <summary>Client for the OpenAI chat completions API, as implemented by most local and online LLM servers.</summary>
public sealed class OpenAiCompatibleProvider : ILlmProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly LlmProviderOptions _options;

    public bool AllowsAdultContent => _options.AdultContent;
    private readonly string _baseUrl;

    public OpenAiCompatibleProvider(HttpClient httpClient, LlmProviderOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.BaseUrl))
            throw new LlmException("L'URL du serveur LLM est obligatoire.", "The LLM server URL is required.");
        _http = httpClient;
        _options = options;
        _baseUrl = LlmPresets.PreferIpv4(options.BaseUrl).Trim().TrimEnd('/');
    }

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        using var httpRequest = BuildChatRequest(request, stream: false);
        using var response = await SendAsync(httpRequest, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ChatCompletionResponse>(JsonOptions, cancellationToken)
            ?? throw new LlmException("Réponse vide du serveur LLM.", "Empty response from the LLM server.");

        var choice = body.Choices?.FirstOrDefault()
            ?? throw new LlmException("La réponse du serveur LLM ne contient aucun choix.", "The LLM server response contains no choice.");
        var usage = body.Usage is { } u ? new LlmUsage(u.PromptTokens, u.CompletionTokens) : null;
        if (usage is not null)
            request.OnUsage?.Invoke(usage);
        return new LlmResponse(choice.Message?.Content ?? "", choice.FinishReason, usage);
    }

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var httpRequest = BuildChatRequest(request, stream: true).WithStreamedResponse();
        using var response = await SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));

        // Server-sent events: "data: {json}" lines, terminated by "data: [DONE]".
        while (await ReadLineAsync(reader, cancellationToken) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
                continue;
            var data = line["data:".Length..].Trim();
            if (data == "[DONE]")
                yield break;

            var chunk = JsonSerializer.Deserialize<ChatCompletionResponse>(data, JsonOptions);
            // Asked by "stream_options": the last chunk carries the usage (and no choice).
            if (chunk?.Usage is { } u)
                request.OnUsage?.Invoke(new LlmUsage(u.PromptTokens, u.CompletionTokens));
            var content = chunk?.Choices?.FirstOrDefault()?.Delta?.Content;
            if (!string.IsNullOrEmpty(content))
                yield return content;
        }
    }

    /// <summary>A line of the streamed answer; a connection cut by the server (its model unloaded, the server stopped) is a model failure.</summary>
    private async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        try
        {
            return await reader.ReadLineAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException && !cancellationToken.IsCancellationRequested)
        {
            throw new LlmException($"Le serveur LLM ({_baseUrl}) a coupé la réponse : {ex.Message}", $"The LLM server ({_baseUrl}) cut the answer: {ex.Message}",
                ex, LlmFailure.Unreachable);
        }
    }

    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/models");
        AddAuthorization(httpRequest);
        using var response = await SendAsync(httpRequest, HttpCompletionOption.ResponseContentRead, cancellationToken);
        var body = await response.Content.ReadFromJsonAsync<ModelListResponse>(JsonOptions, cancellationToken);
        return body?.Data?.Select(m => m.Id).ToList() ?? [];
    }

    /// <summary>
    /// The context set in the options, else the one LM Studio loaded the model with (its own API, <c>/api/v0/models</c>), found
    /// once; null for other servers (Ollama's OpenAI-compatible API does not say: its context is set by OLLAMA_CONTEXT_LENGTH).
    /// </summary>
    public async Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default)
    {
        if (_options.ContextTokens is { } set)
            return set;
        if (!Uri.TryCreate(_baseUrl, UriKind.Absolute, out var uri) || uri.Port != LlmPresets.LmStudioPort)
            return null;
        return _lmStudioContext ??= await LmStudioContextAsync(_http, _baseUrl, _options.Model, cancellationToken);
    }

    private int? _lmStudioContext;

    /// <summary>The context LM Studio loaded <paramref name="model"/> with; null when it does not answer or the model is not loaded.</summary>
    internal static async Task<int?> LmStudioContextAsync(HttpClient http, string baseUrl, string model, CancellationToken cancellationToken)
    {
        try
        {
            var models = await ServerTestModelProvider.ChatModelsAsync(http, baseUrl, cancellationToken);
            return models.FirstOrDefault(m => m.Loaded && string.Equals(m.Id, model.Trim(), StringComparison.OrdinalIgnoreCase))?.ContextTokens;
        }
        catch (LlmException)
        {
            return null;
        }
    }

    private HttpRequestMessage BuildChatRequest(LlmRequest request, bool stream)
    {
        if (string.IsNullOrWhiteSpace(_options.Model))
            throw new LlmException("Aucun modèle LLM n'est configuré.", "No LLM model is configured.");

        var payload = new ChatCompletionRequest(
            _options.Model,
            request.Messages.Select(m => new ChatMessageDto(m.Role.ToString().ToLowerInvariant(), m.Content)).ToList(),
            request.Temperature,
            request.MaxTokens,
            stream,
            stream ? new StreamOptionsDto(IncludeUsage: true) : null,
            request.JsonSchema is { } schema
                ? new ResponseFormatDto("json_schema", new JsonSchemaFormatDto(schema.Name, schema.Schema, Strict: true))
                : null);

        var httpRequest = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/chat/completions")
        {
            Content = JsonContent.Create(payload, options: JsonOptions),
        };
        AddAuthorization(httpRequest);
        return httpRequest;
    }

    private void AddAuthorization(HttpRequestMessage request)
    {
        if (!string.IsNullOrWhiteSpace(_options.ApiKey))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, HttpCompletionOption completion, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, completion, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new LlmException($"Impossible de joindre le serveur LLM ({_baseUrl}) : {ex.Message}", $"Cannot reach the LLM server ({_baseUrl}): {ex.Message}", ex, LlmFailure.Unreachable);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LlmException($"Le serveur LLM ({_baseUrl}) n'a pas répondu dans le délai imparti.", $"The LLM server ({_baseUrl}) did not answer in time.", ex, LlmFailure.Timeout);
        }

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync(cancellationToken);
            response.Dispose();
            throw new LlmException(
                $"Le serveur LLM a répondu {(int)response.StatusCode} {response.ReasonPhrase} : {Truncate(error, 500)}",
                $"The LLM server answered {(int)response.StatusCode} {response.ReasonPhrase}: {Truncate(error, 500)}",
                failure: (int)response.StatusCode switch
                {
                    401 or 403 => LlmFailure.Unauthorized,
                    404 => LlmFailure.NotFound,
                    429 => LlmFailure.RateLimited,
                    >= 500 => LlmFailure.Unavailable,
                    _ => LlmFailure.Other,
                });
        }

        return response;
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    private sealed record ChatCompletionRequest(
        string Model,
        IReadOnlyList<ChatMessageDto> Messages,
        double? Temperature,
        int? MaxTokens,
        bool Stream,
        StreamOptionsDto? StreamOptions,
        ResponseFormatDto? ResponseFormat);

    private sealed record StreamOptionsDto(bool IncludeUsage);

    private sealed record ChatMessageDto(string Role, string? Content);

    private sealed record ResponseFormatDto(string Type, JsonSchemaFormatDto? JsonSchema);

    private sealed record JsonSchemaFormatDto(string Name, JsonElement Schema, bool Strict);

    private sealed record ChatCompletionResponse(IReadOnlyList<ChoiceDto>? Choices, UsageDto? Usage);

    private sealed record ChoiceDto(ChatMessageDto? Message, ChatMessageDto? Delta, string? FinishReason);

    private sealed record UsageDto(int PromptTokens, int CompletionTokens);

    private sealed record ModelListResponse(IReadOnlyList<ModelDto>? Data);

    private sealed record ModelDto(string Id);
}
