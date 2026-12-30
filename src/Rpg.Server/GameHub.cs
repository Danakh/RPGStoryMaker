using Rpg.Hosting;
using Rpg.AI;
using Microsoft.AspNetCore.SignalR;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Localization;

namespace Rpg.Server;

/// <summary>
/// Plays game turns for the web client while streaming them: the caller receives "NarrationDelta" (text),
/// "NarrationDiscarded", "NarrationRetried" (the GM is asked again), "NarrationWithheld" (a roll is coming: no narration), "EncounterUpdated" (<see cref="EncounterUpdateDto"/>, before the GM narrates a fight's decisive moments or its end) and "Output" (<see cref="GameOutputDto"/>) messages during the turn, then the method's
/// result, the same <see cref="GameTurnResponse"/> as the REST endpoints. Errors become <see cref="HubException"/>s
/// with a message in the requested language.
/// </summary>
public sealed class GameHub(GameHostFactory hosts, PlayerConnections players, HubTurnLimiter limiter) : Hub
{
    public const string Path = "/hubs/game";

    /// <summary>The games of the connection's account (the hub requires one).</summary>
    private GameHost Host => hosts.For(Accounts.AccountIdOf(Context.User) ?? throw new HubException("Not signed in."));

    public override Task OnConnectedAsync()
    {
        players.Opened();
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        players.Closed();
        return base.OnDisconnectedAsync(exception);
    }

    public Task<GameTurnResponse> Start(string system, string id, string language) =>
        TurnAsync(language, (l, observer, ct) => Host.StartAsync(system, id, l, ct, observer));

    public Task<GameTurnResponse> Input(string system, string id, string text, string language) =>
        TurnAsync(language, (l, observer, ct) => Host.InputAsync(system, id, Checked(text, l), l, ct, observer));

    public Task<GameTurnResponse> Goal(string system, string id, string text, string language) =>
        TurnAsync(language, (l, observer, ct) => Host.GoalAsync(system, id, Checked(text, l), l, ct, observer));

    /// <summary>What the player typed, when it may be sent.</summary>
    private static string Checked(string text, Language l) =>
        string.IsNullOrWhiteSpace(text) ? throw new HubException(l.Pick("Texte vide.", "Empty text."))
        : text.Length > Security.MaxInputLength
            ? throw new HubException(l.Pick($"Texte trop long ({Security.MaxInputLength} caractères au plus).", $"Text too long ({Security.MaxInputLength} characters at most)."))
        : text;

    public Task<GameTurnResponse> Roll(string system, string id, string language) =>
        TurnAsync(language, (l, observer, ct) => Host.RollAsync(system, id, l, ct, observer));

    public Task<GameTurnResponse> Progress(string system, string id, string option, string language) =>
        TurnAsync(language, (l, observer, ct) => Host.ProgressAsync(system, id, option, l, ct, observer));

    public Task<GameTurnResponse> Travel(string system, string id, string journey, string language) =>
        TurnAsync(language, (l, observer, ct) => Host.TravelAsync(system, id, journey, l, ct, observer));

    private async Task<GameTurnResponse> TurnAsync(string languageCode, Func<Language, IGameObserver, CancellationToken, Task<GameTurnResponse>> turn)
    {
        var language = Parse(languageCode);
        // Same turn limit as the REST endpoints.
        if (!limiter.TryAcquire(Accounts.AccountIdOf(Context.User) ?? 0))
            throw new HubException(language.Pick("Trop de demandes en peu de temps : patientez un peu avant de réessayer.",
                "Too many requests in a short time: wait a little before trying again."));
        var events = new CallerEvents(Clients.Caller);
        try
        {
            // A closed tab cancels the model call: the save is left as it was.
            return await turn(language, new TurnEventsObserver(events, language), Context.ConnectionAborted);
        }
        catch (OperationCanceledException) when (Context.ConnectionAborted.IsCancellationRequested)
        {
            // Interrupted by the player (the play page closes its connection) or tab closed: nobody is there to read a result. Not
            // an exception: SignalR would log it as a server error, and a debugger stops the whole server on it, the page waiting.
            return null!;
        }
        catch (LlmException ex)
        {
            throw new HubException(LlmErrors.Explain(ex, viaBridge: true)[language]);
        }
        catch (LocalizedException ex)
        {
            throw new HubException(ex.Text[language]);
        }
        finally
        {
            await events.FlushAsync();
        }
    }

    private static Language Parse(string code) => Languages.TryParse(code, out var language) ? language : Languages.Default;

    /// <summary>Sends the turn's events to the caller, one after the other, in order.</summary>
    private sealed class CallerEvents(ISingleClientProxy caller) : IGameTurnEvents
    {
        private readonly Lock _lock = new();
        private Task _last = Task.CompletedTask;

        public void NarrationDelta(string text) => Send("NarrationDelta", text);

        public void NarrationDiscarded() => Send("NarrationDiscarded", null);

        public void NarrationRetried() => Send("NarrationRetried", null);

        public void NarrationWithheld() => Send("NarrationWithheld", null);

        public void EncounterUpdated(EncounterUpdateDto update) => Send("EncounterUpdated", update);

        public void Output(GameOutputDto output) => Send("Output", output);

        private void Send(string method, object? argument)
        {
            lock (_lock)
            {
                var previous = _last;
                _last = SendAfterAsync(previous, method, argument);
            }
        }

        private async Task SendAfterAsync(Task previous, string method, object? argument)
        {
            try
            {
                await previous;
            }
            catch (Exception)
            {
                // A lost message must not block the following ones; the final state fixes the display anyway.
            }
            await (argument is null ? caller.SendAsync(method) : caller.SendAsync(method, argument));
        }

        public async Task FlushAsync()
        {
            try
            {
                await _last;
            }
            catch (Exception)
            {
                // The connection is gone: nothing to flush.
            }
        }
    }
}
