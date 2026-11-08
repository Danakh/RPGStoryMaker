using System.Net;
using System.Net.Http.Json;
using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>
/// Administration settings (<c>/api/admin/settings</c>). The server only answers clients on its own machine: elsewhere the
/// routes do not exist, <see cref="Settings"/> stays null and nothing of the administration is shown — nor the model settings,
/// which are reserved to the server's machine too. Loaded once signed in (the routes require an account).
/// </summary>
public sealed class AdminService(HttpClient http)
{
    private Task? _loading;

    /// <summary>Null until loaded, and for remote clients.</summary>
    public AdminSettingsDto? Settings { get; private set; }

    public bool IsAvailable => Settings is not null;

    /// <summary>The answer came: <see cref="IsAvailable"/> is known.</summary>
    public bool IsLoaded { get; private set; }

    public bool ShowLlmTrace => Settings?.ShowLlmTrace == true;

    public event Action? Changed;

    /// <summary>Loads the settings once (every caller awaits the same request).</summary>
    public Task EnsureLoadedAsync() => _loading ??= LoadAsync();

    /// <summary>Forgets the settings (signed out): they are loaded again by the next <see cref="EnsureLoadedAsync"/>.</summary>
    public void Reset()
    {
        (_loading, Settings, IsLoaded) = (null, null, false);
        Changed?.Invoke();
    }

    private async Task LoadAsync()
    {
        try
        {
            using var response = await http.GetAsync("api/admin/settings");
            Settings = response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadFromJsonAsync<AdminSettingsDto>() : null;
        }
        catch (HttpRequestException)
        {
            Settings = null;
        }
        IsLoaded = true;
        Changed?.Invoke();
    }

    public async Task SaveAsync(AdminSettingsDto settings)
    {
        using var response = await http.PostAsJsonAsync("api/admin/settings", settings);
        response.EnsureSuccessStatusCode();
        Settings = await response.Content.ReadFromJsonAsync<AdminSettingsDto>();
        Changed?.Invoke();
    }
}
