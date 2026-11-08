using System.Net;
using System.Net.Http.Json;
using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>
/// The browser's session (<c>/api/auth/*</c>). The server keeps it in an HttpOnly cookie the client never sees: this service
/// only knows whether it is signed in. The layout sends signed-out visitors to the sign-in page, except on public pages.
/// </summary>
public sealed class SessionService(HttpClient http, UiLanguage language)
{
    private Task? _loading;

    /// <summary>Pages open without an account (base-relative paths, without query or fragment).</summary>
    public static bool IsPublicPage(string path) => path is "" or "about" or "login" or "invite";

    /// <summary>Null until loaded.</summary>
    public SessionDto? Current { get; private set; }

    public bool IsLoaded => Current is not null;

    public bool SignedIn => Current?.SignedIn == true;

    public event Action? Changed;

    /// <summary>Loads the session once (every caller awaits the same request).</summary>
    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    private async Task LoadAsync()
    {
        try
        {
            Set(await http.GetFromJsonAsync<SessionDto>("api/auth/session") ?? new SessionDto(false));
        }
        catch (HttpRequestException)
        {
            Set(new SessionDto(false));
        }
    }

    /// <summary>Signs in; returns the error to show, or null.</summary>
    public Task<string?> SignInAsync(string email, string password) =>
        SendAsync("api/auth/sign-in", new SignInRequest(email, password));

    /// <summary>Creates the account of an invitation and signs in; returns the error to show, or null.</summary>
    public Task<string?> AcceptInvitationAsync(string code, string password) =>
        SendAsync("api/auth/invitation/accept", new AcceptInvitationRequest(code, password));

    /// <summary>Returns the error to show, or null.</summary>
    public Task<string?> ChangePasswordAsync(string current, string next) =>
        SendAsync("api/auth/password", new ChangePasswordRequest(current, next));

    public async Task SignOutAsync()
    {
        try
        {
            using var _ = await http.PostAsync("api/auth/sign-out", null);
        }
        catch (HttpRequestException)
        {
            // Signed out locally anyway.
        }
        Set(new SessionDto(false));
    }

    /// <summary>The server answered 401: the session ended (password changed elsewhere, account disabled, cookie expired).</summary>
    public void Expired()
    {
        if (SignedIn)
            Set(new SessionDto(false));
    }

    private async Task<string?> SendAsync(string url, object body)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(url, body);
            if (response.IsSuccessStatusCode)
            {
                Set(await response.Content.ReadFromJsonAsync<SessionDto>() ?? new SessionDto(false));
                return null;
            }
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                Expired();
                return language.T("Session expirée : reconnectez-vous.", "Session expired: sign in again.");
            }
            var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
            return error?.Error ?? language.T($"Erreur du serveur ({(int)response.StatusCode}).", $"Server error ({(int)response.StatusCode}).");
        }
        catch (HttpRequestException)
        {
            return language.T("Serveur injoignable.", "Server unreachable.");
        }
    }

    private void Set(SessionDto session)
    {
        Current = session;
        Changed?.Invoke();
    }
}
