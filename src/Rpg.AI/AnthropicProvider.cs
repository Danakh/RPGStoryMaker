using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta;
using Anthropic.Models.Beta.Messages;

namespace Rpg.AI;

/// <summary>
/// The Anthropic Messages API through the official SDK (<c>Anthropic</c> package), with an API key
/// (<see cref="LlmProviderOptions.ApiKey"/>, else the <c>ANTHROPIC_API_KEY</c> environment variable).
/// System messages become the system prompt; when the request marks a stable prefix
/// (<see cref="LlmRequest.StableSystemPrefix"/>), that part is cached (prompt caching), the rest follows uncached.
/// A JSON schema becomes a structured output (<c>output_config.format</c>), without the constraints the API does not accept
/// (the engine validates the answer anyway). Thinking is left to the model (always on for the current models, counted in
/// <c>max_tokens</c>, hence the headroom); sampling parameters are not sent (refused by the current models). A refusal
/// is first re-served by the server's fallback model, else reported as an error.
/// </summary>
public sealed class AnthropicProvider : ILlmProvider
{
    public const string DefaultBaseUrl = "https://api.anthropic.com";
    public const string DefaultModel = "claude-opus-5-5";

    /// <summary>Output tokens always allowed on top of the request's: thinking is counted in <c>max_tokens</c>.</summary>
    public const int ThinkingHeadroom = 16_000;

    /// <summary>Keywords the structured outputs reject (numbers, string and array constraints), removed from the schema.</summary>
    private static readonly HashSet<string> UnsupportedKeywords =
        ["minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf", "minLength", "maxLength", "pattern", "minItems", "maxItems", "uniqueItems", "default"];

    private readonly AnthropicClient _client;
    private readonly LlmProviderOptions _options;

    /// <param name="httpClient">The HTTP client the SDK sends through (tests); its own by default.</param>
    public AnthropicProvider(LlmProviderOptions options, HttpClient? httpClient = null)
    {
        _options = options;
        var baseUrl = string.IsNullOrWhiteSpace(options.BaseUrl) ? DefaultBaseUrl : options.BaseUrl.TrimEnd('/');
        _client = (string.IsNullOrWhiteSpace(options.ApiKey), httpClient) switch
        {
            (true, null) => new AnthropicClient { BaseUrl = baseUrl, Timeout = options.Timeout },
            (true, { } http) => new AnthropicClient { BaseUrl = baseUrl, Timeout = options.Timeout, HttpClient = http },
            (false, null) => new AnthropicClient { BaseUrl = baseUrl, Timeout = options.Timeout, ApiKey = options.ApiKey },
            (false, { } http) => new AnthropicClient { BaseUrl = baseUrl, Timeout = options.Timeout, ApiKey = options.ApiKey, HttpClient = http },
        };
    }

    private string Model => string.IsNullOrWhiteSpace(_options.Model) ? DefaultModel : _options.Model.Trim();

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        BetaMessage message;
        try
        {
            message = await _client.Beta.Messages.Create(BuildParams(request), cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (Failure(ex) is { } failure)
        {
            throw failure;
        }
        if (message.StopReason == "refusal")
            throw new LlmException("Le modèle a refusé de répondre à cette demande.", "The model refused to answer this request.");
        var text = string.Concat(message.Content.Select(b => b.TryPickText(out var t) ? t!.Text : ""));
        var usage = message.Usage;
        return new LlmResponse(text, message.StopReason?.ToString(), new LlmUsage(
            (int)(usage.InputTokens + (usage.CacheCreationInputTokens ?? 0) + (usage.CacheReadInputTokens ?? 0)),
            (int)usage.OutputTokens));
    }

    public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var events = _client.Beta.Messages.CreateStreaming(BuildParams(request), cancellationToken: cancellationToken).GetAsyncEnumerator(cancellationToken);
        try
        {
            while (true)
            {
                BetaRawMessageStreamEvent current;
                try
                {
                    if (!await events.MoveNextAsync())
                        break;
                    current = events.Current;
                }
                catch (Exception ex) when (Failure(ex) is { } failure)
                {
                    throw failure;
                }
                if (current.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text))
                    yield return text.Text;
            }
        }
        finally
        {
            await events.DisposeAsync();
        }
    }

    /// <summary>The models the key may use (also the connectivity check).</summary>
    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var page = await _client.Models.List(cancellationToken: cancellationToken);
            return [.. page.Items.Select(m => m.ID)];
        }
        catch (Exception ex) when (Failure(ex) is { } failure)
        {
            throw failure;
        }
    }

    private MessageCreateParams BuildParams(LlmRequest request)
    {
        var system = string.Join("\n\n", request.Messages.Where(m => m.Role == LlmRole.System).Select(m => m.Content));
        var blocks = new List<BetaTextBlockParam>();
        if (request.StableSystemPrefix is { } stable && stable > 0 && stable < system.Length)
        {
            blocks.Add(new BetaTextBlockParam { Text = system[..stable], CacheControl = new BetaCacheControlEphemeral() });
            blocks.Add(new BetaTextBlockParam { Text = system[stable..] });
        }
        else if (system.Length > 0)
            blocks.Add(new BetaTextBlockParam { Text = system });

        // Consecutive messages of the same role are merged (the API alternates roles).
        var turns = new List<(bool Assistant, string Text)>();
        foreach (var message in request.Messages.Where(m => m.Role != LlmRole.System))
        {
            var assistant = message.Role == LlmRole.Assistant;
            if (turns.Count > 0 && turns[^1].Assistant == assistant)
                turns[^1] = (assistant, turns[^1].Text + "\n\n" + message.Content);
            else
                turns.Add((assistant, message.Content));
        }
        // The current models refuse a final assistant message (prefill), and the conversation starts with the user.
        if (turns.Count == 0 || turns[^1].Assistant)
            turns.Add((false, "Continue."));
        if (turns[0].Assistant)
            turns.Insert(0, (false, "…"));
        List<BetaMessageParam> messages = [.. turns.Select(t => t.Assistant
            ? (BetaMessageParam)new BetaAssistantMessageParam { Content = t.Text }
            : new BetaUserMessageParam { Content = t.Text })];

        var parameters = new MessageCreateParams
        {
            Model = Model,
            MaxTokens = (request.MaxTokens ?? 4096) + ThinkingHeadroom,
            System = blocks,
            Messages = messages,
            Betas = [AnthropicBeta.ServerSideFallback2026_07_01],
            Fallbacks = new BetaFallbacksParam(JsonSerializer.SerializeToElement("default")),
        };
        if (request.JsonSchema is { } schema && Constrainable(schema.Schema) is { } constrained)
            parameters = parameters with
            {
                OutputConfig = new BetaOutputConfig
                {
                    Format = new BetaJsonOutputFormat
                    {
                        Schema = constrained.ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value)),
                    },
                },
            };
        return parameters;
    }

    /// <summary>
    /// The schema as structured outputs accept it (<see cref="Sanitize"/>, every object closed with
    /// "additionalProperties": false), or null when it has a free-form object (e.g. a planned roll): the request is then
    /// sent without a schema, and the engine checks the answer as for any server.
    /// </summary>
    public static JsonObject? Constrainable(JsonElement schema)
    {
        var node = Sanitize(JsonNode.Parse(schema.GetRawText())!) as JsonObject;
        return node is not null && Close(node) ? node : null;
    }

    private static bool Close(JsonNode? node, bool fieldNames = false)
    {
        switch (node)
        {
            case JsonObject obj when fieldNames:
                return obj.All(p => Close(p.Value));
            case JsonObject obj:
                var types = obj["type"] switch
                {
                    JsonValue value => [value.GetValue<string>()],
                    JsonArray array => array.Select(t => t!.GetValue<string>()).ToList(),
                    _ => new List<string>(),
                };
                if (types.Contains("object"))
                {
                    if (obj["properties"] is not JsonObject)
                        return false;
                    obj["additionalProperties"] = false;
                }
                return obj.All(p => p.Key == "additionalProperties" || Close(p.Value, fieldNames: p.Key == "properties"));
            case JsonArray array:
                return array.All(item => Close(item));
            default:
                return true;
        }
    }

    /// <summary>The schema without the keywords structured outputs reject, at every level.</summary>
    /// <param name="fieldNames">The object is a "properties" map: its keys are field names, not keywords.</param>
    public static JsonNode Sanitize(JsonNode node, bool fieldNames = false)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (!fieldNames && UnsupportedKeywords.Contains(key))
                        obj.Remove(key);
                    else if (obj[key] is { } child)
                        Sanitize(child, fieldNames: !fieldNames && key == "properties");
                }
                break;
            case JsonArray array:
                foreach (var item in array.OfType<JsonNode>())
                    Sanitize(item);
                break;
        }
        return node;
    }

    /// <summary>The SDK's errors as <see cref="LlmException"/>s for the player; null for errors that are not the API's.</summary>
    private static LlmException? Failure(Exception ex) => ex switch
    {
        AnthropicUnauthorizedException => new LlmException("Clé API Anthropic refusée : vérifiez-la dans les réglages.", "Anthropic API key rejected: check it in the settings.", ex, LlmFailure.Unauthorized),
        AnthropicRateLimitException => new LlmException("Limite d'usage de l'API Anthropic atteinte : réessayez dans un moment.", "Anthropic API rate limit reached: try again in a moment.", ex, LlmFailure.RateLimited),
        AnthropicNotFoundException => new LlmException("Modèle inconnu pour l'API Anthropic : vérifiez son nom.", "Model unknown to the Anthropic API: check its name.", ex, LlmFailure.NotFound),
        Anthropic5xxException => new LlmException("L'API Anthropic est indisponible pour le moment.", "The Anthropic API is unavailable for now.", ex, LlmFailure.Unavailable),
        AnthropicApiException api => new LlmException($"L'API Anthropic a refusé la requête : {api.Message}", $"The Anthropic API rejected the request: {api.Message}", ex),
        AnthropicIOException => new LlmException("Impossible de joindre l'API Anthropic.", "Cannot reach the Anthropic API.", ex, LlmFailure.Unreachable),
        AnthropicException => new LlmException($"Erreur de l'API Anthropic : {ex.Message}", $"Anthropic API error: {ex.Message}", ex),
        _ => null,
    };
}
