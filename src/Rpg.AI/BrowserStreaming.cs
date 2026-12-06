namespace Rpg.AI;

/// <summary>
/// Streamed answers in a browser (Blazor WebAssembly, where <see cref="HttpClient"/> goes through fetch): the request asks fetch
/// to hand the body over as it arrives instead of once it is complete. This is what
/// <c>WebAssemblyHttpRequestMessageExtensions.SetBrowserResponseStreamingEnabled</c> sets, without depending on the WebAssembly
/// package; other platforms ignore the option (they always stream with <see cref="HttpCompletionOption.ResponseHeadersRead"/>).
/// </summary>
public static class BrowserStreaming
{
    private static readonly HttpRequestOptionsKey<bool> Key = new("WebAssemblyEnableStreamingResponse");

    public static HttpRequestMessage WithStreamedResponse(this HttpRequestMessage request)
    {
        request.Options.Set(Key, true);
        return request;
    }

    /// <summary>Whether the request asks for a streamed body in a browser.</summary>
    public static bool AsksStreamedResponse(this HttpRequestMessage request) => request.Options.TryGetValue(Key, out var on) && on;
}
