using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Components.WebAssembly.Http;
using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>An error returned by the API, with its message already in the interface language.</summary>
public sealed class ApiException(string message) : Exception(message);

/// <summary>JSON calls to the API; errors (<see cref="ErrorResponse"/> or network) become <see cref="ApiException"/>.</summary>
public sealed class ApiClient(HttpClient http, UiLanguage language)
{
    public Task<T> GetAsync<T>(string url) => SendAsync<T>(() => http.GetAsync(url));

    /// <param name="cancellationToken">Cancelled by the player: an <see cref="OperationCanceledException"/>, not an error to show.</param>
    public Task<T> PostAsync<T>(string url, object? body = null, CancellationToken cancellationToken = default) =>
        SendAsync<T>(() => body is null ? http.PostAsync(url, null, cancellationToken) : http.PostAsJsonAsync(url, body, cancellationToken),
            cancellationToken: cancellationToken);

    public async Task DeleteAsync(string url) => await SendAsync<object?>(() => http.DeleteAsync(url));

    public Task<T> DeleteAsync<T>(string url) => SendAsync<T>(() => http.DeleteAsync(url));

    /// <summary>A file of the API as text (an export), errors as for the JSON calls.</summary>
    public Task<string> GetTextAsync(string url) => SendAsync<string>(() => http.GetAsync(url), text: true);

    /// <summary>
    /// A POST whose answer comes as lines of JSON while it is written (a story): each line as it arrives. Errors before the first
    /// line as for the JSON calls; cancelling stops the reading, and the server's work with it.
    /// </summary>
    public async IAsyncEnumerable<T> StreamLinesAsync<T>(string url, object body, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var response = await OpenStreamAsync(url, body, cancellationToken);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (line.Length > 0 && JsonSerializer.Deserialize<T>(line, Json) is { } item)
                yield return item;
        }
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private async Task<HttpResponseMessage> OpenStreamAsync(string url, object body, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        // In the browser, fetch hands the body over as it arrives instead of once complete.
        request.SetBrowserResponseStreamingEnabled(true);
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (HttpRequestException)
        {
            throw new ApiException(language.T("Serveur injoignable.", "Server unreachable."));
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ApiException(language.T("Le serveur n’a pas répondu à temps.", "The server did not answer in time."));
        }
        if (response.IsSuccessStatusCode)
            return response;
        using (response)
            throw new ApiException(await ErrorOf(response));
    }

    private async Task<string> ErrorOf(HttpResponseMessage response)
    {
        ErrorResponse? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
        }
        catch (Exception)
        {
            // Not a JSON error: fall back to the status code.
        }
        return error?.Error ?? language.T($"Erreur du serveur ({(int)response.StatusCode}).", $"Server error ({(int)response.StatusCode}).");
    }

    private async Task<T> SendAsync<T>(Func<Task<HttpResponseMessage>> send, bool text = false, CancellationToken cancellationToken = default)
    {
        HttpResponseMessage response;
        try
        {
            response = await send();
        }
        catch (HttpRequestException)
        {
            throw new ApiException(language.T("Serveur injoignable.", "Server unreachable."));
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ApiException(language.T("Le serveur n’a pas répondu à temps.", "The server did not answer in time."));
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new ApiException(await ErrorOf(response));
            if (text)
                return (T)(object)await response.Content.ReadAsStringAsync();
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent || response.Content.Headers.ContentLength == 0 || typeof(T) == typeof(object))
                return default!;
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }
    }
}
