using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.SignalR.Client;
using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>
/// The account's models (<c>/api/models</c>): its bridge, the models offered, the choice per role. Loaded once signed in; kept up
/// to date live: the server sends "ModelsChanged" on the game hub when the bridge connects, disconnects or changes its modules.
/// The layout shows a banner while no model is available.
/// </summary>
public sealed class ModelsService(HttpClient http, NavigationManager navigation, ClientFeatures features) : IAsyncDisposable
{
    private HubConnection? _hub;

    /// <summary>Null until loaded (or when the server cannot be reached).</summary>
    public ModelsDto? Current { get; private set; }

    /// <summary>Known and nothing available: the banner shows.</summary>
    public bool Missing => Current is { Available: false };

    public event Action? Changed;

    /// <summary>Starts following the account's models (after signing in).</summary>
    public async Task StartAsync()
    {
        await RefreshAsync();
        if (_hub is not null)
            return;
        if (!features.LiveUpdates)
            return;
        _hub = new HubConnectionBuilder().WithUrl(navigation.ToAbsoluteUri("hubs/game")).WithAutomaticReconnect().Build();
        _hub.On("ModelsChanged", RefreshAsync);
        _hub.Reconnected += _ => RefreshAsync();
        try
        {
            await _hub.StartAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            // No live updates: the page still shows the state loaded above.
        }
    }

    /// <summary>Stops following (signed out).</summary>
    public async Task StopAsync()
    {
        Current = null;
        if (_hub is { } hub)
        {
            _hub = null;
            await hub.DisposeAsync();
        }
        Changed?.Invoke();
    }

    public async Task RefreshAsync()
    {
        try
        {
            using var response = await http.GetAsync("api/models");
            Current = response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<ModelsDto>() : null;
        }
        catch (HttpRequestException)
        {
            Current = null;
        }
        Changed?.Invoke();
    }

    /// <summary>Sets the model of a role (null: default); returns the error to show, or null.</summary>
    public async Task<string?> ChooseAsync(string role, string? module)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/models/choice", new ModelChoiceRequest(role, module));
            if (!response.IsSuccessStatusCode)
                return (await response.Content.ReadFromJsonAsync<ErrorResponse>())?.Error ?? $"HTTP {(int)response.StatusCode}";
            Current = await response.Content.ReadFromJsonAsync<ModelsDto>();
            Changed?.Invoke();
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            return ex.Message;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_hub is not null)
            await _hub.DisposeAsync();
    }
}
