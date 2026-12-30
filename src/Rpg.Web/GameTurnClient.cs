using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Web;

/// <summary>
/// How the interface plays the turns of a game: by the engine in the page when the host offers it (<see cref="IGameTurns"/>),
/// through the game hub, both sending the turn's events as they come, else through the REST API (its result only).
/// </summary>
/// <param name="hub">The game hub's address; null: the host has none.</param>
/// <param name="connection">More settings for the hub's connection (tests).</param>
public sealed class GameTurnClient(ApiClient api, UiLanguage language, Uri? hub = null, IGameTurns? inPage = null, Action<HttpConnectionOptions>? connection = null)
{
    /// <summary>The turns of one game, whose events go to <paramref name="events"/>. It has its own connection to the hub: a connection plays one turn at a time.</summary>
    public GameTurnLine Open(string systemId, string gameId, IGameTurnEvents events) =>
        new(systemId, gameId, events, api, language, inPage, hub is null || inPage is not null ? null : Connection(hub, events));

    private HubConnection Connection(Uri address, IGameTurnEvents events)
    {
        var built = new HubConnectionBuilder().WithUrl(address, options => connection?.Invoke(options)).WithAutomaticReconnect().Build();
        built.On<string>(nameof(IGameTurnEvents.NarrationDelta), events.NarrationDelta);
        built.On(nameof(IGameTurnEvents.NarrationDiscarded), events.NarrationDiscarded);
        built.On(nameof(IGameTurnEvents.NarrationWithheld), events.NarrationWithheld);
        built.On(nameof(IGameTurnEvents.NarrationRetried), events.NarrationRetried);
        built.On<EncounterUpdateDto>(nameof(IGameTurnEvents.EncounterUpdated), events.EncounterUpdated);
        built.On<GameOutputDto>(nameof(IGameTurnEvents.Output), events.Output);
        return built;
    }
}

/// <summary>The turns of one game (<see cref="GameTurnClient.Open"/>).</summary>
public sealed class GameTurnLine(string systemId, string gameId, IGameTurnEvents events, ApiClient api, UiLanguage language, IGameTurns? inPage, HubConnection? hub)
    : IAsyncDisposable
{
    private Task<bool>? _connecting;

    /// <summary>
    /// Opens the connection to the hub, unless it is open: when the game opens, then before each turn, for one that was closed (a
    /// turn interrupted, the server away for a while). False: no streaming, the turn goes through the REST API.
    /// </summary>
    public Task<bool> ConnectAsync()
    {
        if (hub is null || hub.State == HubConnectionState.Connected)
            return Task.FromResult(hub is not null);
        return _connecting is { IsCompleted: false } connecting ? connecting : _connecting = ConnectAsync(hub);
    }

    private static async Task<bool> ConnectAsync(HubConnection hub)
    {
        try
        {
            // It may still be closing, or waiting to try again by itself.
            await hub.StopAsync();
            await hub.StartAsync();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Plays a turn. What goes wrong is an <see cref="ApiException"/>, whatever the way taken; the player's interruption an <see cref="OperationCanceledException"/>.</summary>
    /// <param name="argument">The input's text, the progress option, the journey, the goal; null for the other turns.</param>
    public async Task<GameTurnResponse> PlayAsync(GameTurnKind kind, string? argument, CancellationToken ct)
    {
        try
        {
            if (inPage is not null)
                return await inPage.PlayAsync(kind, systemId, gameId, argument, language.Current, events, ct);
            if (await ConnectAsync())
                return await ThroughHubAsync(hub!, kind, argument, ct);
        }
        catch (LocalizedException ex)
        {
            // From the engine in the page: the same message the API would give.
            throw new ApiException(ex.Text[language.Current]);
        }
        catch (HubException ex)
        {
            // The server's message comes after "HubException: ".
            const string Mark = "HubException: ";
            int index = ex.Message.IndexOf(Mark, StringComparison.Ordinal);
            throw new ApiException(index < 0 ? ex.Message : ex.Message[(index + Mark.Length)..]);
        }
        object? body = kind switch
        {
            GameTurnKind.Input or GameTurnKind.Goal => new PlayerInputRequest(argument ?? ""),
            GameTurnKind.Progress => new ProgressRequest(argument ?? ""),
            GameTurnKind.Travel => new TravelRequest(argument ?? ""),
            _ => null,
        };
        return await api.PostAsync<GameTurnResponse>($"api/systems/{systemId}/games/{gameId}/{kind.ToString().ToLowerInvariant()}", body, ct);
    }

    /// <summary>A turn through the hub, which has no method to stop one: the server stops a turn when its connection closes, so interrupting it closes the connection.</summary>
    private async Task<GameTurnResponse> ThroughHubAsync(HubConnection open, GameTurnKind kind, string? argument, CancellationToken ct)
    {
        object[] arguments = argument is null ? [systemId, gameId, language.Current.Code()] : [systemId, gameId, argument, language.Current.Code()];
        using var stop = ct.Register(() => _ = open.StopAsync(CancellationToken.None));
        try
        {
            var played = await open.InvokeCoreAsync<GameTurnResponse?>(kind.ToString(), arguments, CancellationToken.None);
            // The server gives no result for a turn it stopped.
            return played ?? throw new OperationCanceledException(ct);
        }
        catch (Exception ex) when (ct.IsCancellationRequested)
        {
            throw new OperationCanceledException(ex.Message, ex, ct);
        }
    }

    public ValueTask DisposeAsync() => hub?.DisposeAsync() ?? ValueTask.CompletedTask;
}
