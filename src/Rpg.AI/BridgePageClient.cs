using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Rpg.Contracts;

namespace Rpg.AI;

/// <summary>
/// The Soroto bridge of the player's computer, called by Soroto in the browser over its local HTTP API
/// (<see cref="BridgePageProtocol"/>): the bridge runs the call with its own module (Claude Code, Codex, the Anthropic API…)
/// and sends the answer back. No streaming: the page gets the whole answer.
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

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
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

    /// <summary>One module of the bridge as a provider.</summary>
    public ILlmProvider Provider(string module, int? contextTokens = null) => new ModuleProvider(this, module, contextTokens);

    private sealed class ModuleProvider(BridgePageClient bridge, string module, int? contextTokens) : ILlmProvider
    {
        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            bridge.CompleteAsync(module, request, cancellationToken);

        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return (await bridge.CompleteAsync(module, request, cancellationToken)).Content;
        }

        public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default)
        {
            var info = await bridge.InfoAsync(cancellationToken);
            return [.. info.Modules.Where(m => m.Id == module).Select(m => m.Model)];
        }

        public Task<int?> ContextTokensAsync(CancellationToken cancellationToken = default) => Task.FromResult(contextTokens);
    }
}
