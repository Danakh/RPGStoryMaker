using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Rpg.Contracts;

namespace Rpg.AI;

/// <summary>
/// The Soroto bridge of the player's computer, called by Soroto in the browser over its local HTTP API
/// (<see cref="BridgePageProtocol"/>): the bridge runs the call with its own module (Claude Code, Codex, the Anthropic API…)
/// and sends the answer back, streamed (<see cref="BridgePageProtocol.Stream"/>) or whole.
/// </summary>
/// <param name="baseUrl">The bridge's address (<see cref="BridgePageProtocol.DefaultUrl"/>).</param>
/// <param name="key">The key the bridge's window shows.</param>
public sealed class BridgePageClient(HttpClient http, string baseUrl, string key)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string BaseUrl { get; } = Normalize(baseUrl);

    public static string Normalize(string url)
    {
        url = url.Trim().TrimEnd('/');
        return url.Length > 0 && !url.Contains("://", StringComparison.Ordinal) ? "http://" + url : url;
    }

    private HttpRequestMessage Request(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, BaseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        if (body is not null)
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        (await SendAsync(request, HttpCompletionOption.ResponseContentRead, notFoundIsNull: false, cancellationToken))!;

    /// <param name="notFoundIsNull">A 404 gives null instead of an error (a route older bridges do not have).</param>
    private async Task<HttpResponseMessage?> SendAsync(HttpRequestMessage request, HttpCompletionOption completion, bool notFoundIsNull,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, completion, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new LlmException(
                $"Le pont Soroto ne répond pas ({BaseUrl}) : lancez-le sur cet ordinateur et vérifiez son adresse. ({ex.Message})",
                $"The Soroto bridge does not answer ({BaseUrl}): start it on this computer and check its address. ({ex.Message})",
                ex, LlmFailure.Unreachable);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new LlmException($"Le pont Soroto ({BaseUrl}) n’a pas répondu à temps.", $"The Soroto bridge ({BaseUrl}) did not answer in time.",
                ex, LlmFailure.Timeout);
        }
        if (response.IsSuccessStatusCode)
            return response;
        var status = (int)response.StatusCode;
        response.Dispose();
        if (status == 404 && notFoundIsNull)
            return null;
        throw status is 401 or 403
            ? new LlmException("Le pont a refusé la clé : copiez celle que montre sa fenêtre.", "The bridge refused the key: copy the one its window shows.",
                failure: LlmFailure.Unauthorized)
            : new LlmException($"Le pont a répondu {status}.", $"The bridge answered {status}.", failure: LlmFailure.Other);
    }

    /// <summary>The bridge's machine and modules; also checks that it answers and accepts the key.</summary>
    public async Task<BridgePageInfoDto> InfoAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(Request(HttpMethod.Get, BridgePageProtocol.Modules), cancellationToken);
        return await response.Content.ReadFromJsonAsync<BridgePageInfoDto>(Json, cancellationToken)
            ?? throw new LlmException("Réponse vide du pont.", "Empty answer from the bridge.");
    }

    /// <summary>A model call run by one of the bridge's modules.</summary>
    public async Task<LlmResponse> CompleteAsync(string module, LlmRequest request, CancellationToken cancellationToken = default)
    {
        var call = new BridgeCallDto(Guid.NewGuid().ToString("N"), module, BridgeConversion.ToDto(request), Stream: false);
        using var response = await SendAsync(Request(HttpMethod.Post, BridgePageProtocol.Complete, call), cancellationToken);
        var result = await response.Content.ReadFromJsonAsync<BridgeResultDto>(Json, cancellationToken)
            ?? throw new LlmException("Réponse vide du pont.", "Empty answer from the bridge.");
        var answer = BridgeConversion.ToResponse(result);
        if (answer.Usage is { } usage)
            request.OnUsage?.Invoke(usage);
        return answer;
    }

    // Set once the bridge answered 404 to a streamed call: a bridge older than the route, called whole from then on.
    private bool _noStreaming;

    /// <summary>
    /// A model call streamed by the bridge (<see cref="BridgePageProtocol.Stream"/>): the text chunks as its module writes them.
    /// A bridge older than the route gets the call whole (<see cref="CompleteAsync"/>), its answer in one chunk.
    /// </summary>
    public async IAsyncEnumerable<string> StreamAsync(string module, LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        HttpResponseMessage? response = null;
        if (!_noStreaming)
        {
            var call = new BridgeCallDto(Guid.NewGuid().ToString("N"), module, BridgeConversion.ToDto(request), Stream: true);
            response = await SendAsync(Request(HttpMethod.Post, BridgePageProtocol.Stream, call).WithStreamedResponse(),
                HttpCompletionOption.ResponseHeadersRead, notFoundIsNull: true, cancellationToken);
            _noStreaming = response is null;
        }
        if (response is null)
        {
            yield return (await CompleteAsync(module, request, cancellationToken)).Content;
            yield break;
        }
        using (response)
        {
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
            while (await ReadLineAsync(reader, cancellationToken) is { } line)
            {
                if (line.Length == 0)
                    continue;
                var item = JsonSerializer.Deserialize<BridgePageStreamLineDto>(line, Json);
                if (item?.Result is { } result)
                {
                    var answer = BridgeConversion.ToResponse(result);
                    if (answer.Usage is { } usage)
                        request.OnUsage?.Invoke(usage);
                    yield break;
                }
                if (!string.IsNullOrEmpty(item?.Chunk))
                    yield return item.Chunk;
            }
        }
        throw new LlmException("Le pont s’est arrêté au milieu de la réponse.", "The bridge stopped in the middle of the answer.",
            failure: LlmFailure.Unreachable);
    }

    /// <summary>A line of the streamed answer; a connection cut by the bridge is a model failure.</summary>
    private async Task<string?> ReadLineAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        try
        {
            return await reader.ReadLineAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            throw new LlmException($"Le pont Soroto ({BaseUrl}) a coupé la réponse : {ex.Message}", $"The Soroto bridge ({BaseUrl}) cut the answer: {ex.Message}",
                ex, LlmFailure.Unreachable);
        }
    }

    /// <summary>One module of the bridge as a provider.</summary>
    public ILlmProvider Provider(string module, int? contextTokens = null, bool adultContent = false) => new ModuleProvider(this, module, contextTokens, adultContent);

    private sealed class ModuleProvider(BridgePageClient bridge, string module, int? contextTokens, bool adultContent) : ILlmProvider
    {
        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            bridge.CompleteAsync(module, request, cancellationToken);

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            bridge.StreamAsync(module, request, cancellationToken);

        public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        {
            var info = await bridge.InfoAsync(cancellationToken);
            return [.. info.Modules.Where(m => m.Id == module).Select(m => m.Model)];
        }

        public Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default) => Task.FromResult(contextTokens);

        public bool AllowsAdultContent => adultContent;
    }
}
