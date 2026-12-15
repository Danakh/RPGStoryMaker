using System.Net.Http.Json;
using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>An error returned by the API, with its message already in the interface language.</summary>
public sealed class ApiException(string message) : Exception(message);

/// <summary>JSON calls to the API; errors (<see cref="ErrorResponse"/> or network) become <see cref="ApiException"/>.</summary>
public sealed class ApiClient(HttpClient http, UiLanguage language)
{
    public Task<T> GetAsync<T>(string url) => SendAsync<T>(() => http.GetAsync(url));

    public Task<T> PostAsync<T>(string url, object? body = null) =>
        SendAsync<T>(() => body is null ? http.PostAsync(url, null) : http.PostAsJsonAsync(url, body));

    public async Task DeleteAsync(string url) => await SendAsync<object?>(() => http.DeleteAsync(url));

    public Task<T> DeleteAsync<T>(string url) => SendAsync<T>(() => http.DeleteAsync(url));

    /// <summary>A file of the API as text (an export), errors as for the JSON calls.</summary>
    public Task<string> GetTextAsync(string url) => SendAsync<string>(() => http.GetAsync(url), text: true);

    private async Task<T> SendAsync<T>(Func<Task<HttpResponseMessage>> send, bool text = false)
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
        catch (TaskCanceledException)
        {
            throw new ApiException(language.T("Le serveur n’a pas répondu à temps.", "The server did not answer in time."));
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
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
                throw new ApiException(error?.Error ?? language.T($"Erreur du serveur ({(int)response.StatusCode}).", $"Server error ({(int)response.StatusCode})."));
            }
            if (text)
                return (T)(object)await response.Content.ReadAsStringAsync();
            if (response.Content.Headers.ContentLength == 0 || typeof(T) == typeof(object))
                return default!;
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }
    }
}
