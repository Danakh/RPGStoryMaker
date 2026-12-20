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
    public const string DefaultBaseUrl = LlmPresets.AnthropicBaseUrl;
    public const string DefaultModel = "claude-opus-5-5";

    /// <summary>Output tokens always allowed on top of the request's: thinking is counted in <c>max_tokens</c>.</summary>
    public const int ThinkingHeadroom = 16_000;

    private readonly AnthropicClient _client;
    private readonly LlmProviderOptions _options;

    public bool AllowsAdultContent => _options.AdultContent;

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
        // A refusal is a normal answer (stop_reason "refusal"), never an error: its category names the policy area, and the
        // same request sent to the same model is declined again (server-side fallback found no other model, or there is none).
        if (message.StopReason == "refusal")
        {
            var category = message.StopDetails?.Category?.Raw() is { Length: > 0 } named ? $" ({named})" : "";
            throw new LlmException($"Le modèle a refusé de répondre à cette demande{category}.",
                $"The model declined to answer this request{category}.", failure: LlmFailure.Refused);
        }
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
        if (request.JsonSchema is { } schema && StructuredOutputSchema.Constrainable(schema.Schema) is { } constrained)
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
