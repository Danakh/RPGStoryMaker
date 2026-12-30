using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>
/// A game open in the interface: its state, what the player is typing, the turn being played. The play page's components show
/// it and act through it; one object per game (<see cref="OpenGames"/>), which outlives the page while a turn is being played.
/// </summary>
public sealed class OpenGame : IAsyncDisposable
{
    private readonly ApiClient _api;
    private readonly UiLanguage _language;
    private readonly RunningTurns _turns;
    private readonly GameTurnLine _line;

    /// <summary>The turn being played, cancelled to interrupt it; null: none.</summary>
    private CancellationTokenSource? _stop;

    /// <summary>The player interrupted the last turn: no roll follows by itself, even if that turn had just been saved.</summary>
    private bool _interrupted;

    internal OpenGame(string systemId, string id, ApiClient api, UiLanguage language, GameTurnClient client, RunningTurns turns)
    {
        (SystemId, Id, _api, _language, _turns) = (systemId, id, api, language, turns);
        Turn = new TurnProgress(ShowFight);
        _line = client.Open(systemId, id, Turn);
    }

    public string SystemId { get; }
    public string Id { get; }

    private string Url => $"api/systems/{SystemId}/games/{Id}";

    /// <summary>The game as last read; null until then. During a turn, as before it, but for the fight (<see cref="TurnProgress.FightResolved"/>).</summary>
    public GameStateDto? State { get; private set; }

    /// <summary>What went wrong with the player's last action.</summary>
    public string? Error { get; private set; }

    /// <summary>The game is being changed (a turn, an option…): nothing else can be asked meanwhile.</summary>
    public bool Busy { get; private set; }

    /// <summary>A turn is being played.</summary>
    public bool Playing => _stop is not null;

    /// <summary>The turn being played was asked to stop, and has not ended yet.</summary>
    public bool Interrupting => _stop is { IsCancellationRequested: true };

    /// <summary>What the turn being played has shown so far.</summary>
    public TurnProgress Turn { get; }

    /// <summary>The player's text being answered, until the turn's result has it.</summary>
    public string? PendingInput { get; private set; }

    /// <summary>The text in the player's input.</summary>
    public string Draft { get; set; } = "";

    /// <summary>The number of lines of the game's story: changes after each turn, and when one is undone.</summary>
    public int Revision => Lines(State);

    /// <summary>How many turns ended here, failed ones included.</summary>
    public int Played { get; private set; }

    /// <summary>How many turns were undone here.</summary>
    public int Undone { get; private set; }

    /// <summary>The page shows it (<see cref="OpenGames"/>).</summary>
    internal bool Shown { get; set; }

    /// <summary>The end of the turn being played; already there without one.</summary>
    internal Task Ended { get; private set; } = Task.CompletedTask;

    /// <summary>Something else to show than the turn's progress, which has its own <see cref="TurnProgress.Changed"/>.</summary>
    public event Action? Changed;

    /// <summary>An option of the game (a solo play tool) is on.</summary>
    public bool IsOn(string option) => State?.Options?.Any(o => o.Id == option && o.Enabled) == true;

    private static int Lines(GameStateDto? state) => state is null ? 0 : state.EarlierOutputs + state.History.Count;

    /// <summary>Reads the game when it opens; a new one is started, and rolls left waiting are made if the player wants them automatic.</summary>
    public async Task LoadAsync()
    {
        _ = _line.ConnectAsync();
        await ReadAsync();
        if (Shown && State is { IsStarted: false })
            await StartAsync();
        else if (RollsByItself)
            await RollAsync();
    }

    /// <summary>Reads the game again: in another language, or after a change made elsewhere on the page. Not during a turn, whose result comes.</summary>
    public Task ReloadAsync() => Busy || State is null ? Task.CompletedTask : ReadAsync();

    private async Task ReadAsync()
    {
        try
        {
            State = await _api.GetAsync<GameStateDto>(Url);
        }
        catch (ApiException ex)
        {
            Error = ex.Message;
        }
        Changed?.Invoke();
    }

    public Task StartAsync() => PlayAsync(GameTurnKind.Start);

    public Task RollAsync() => PlayAsync(GameTurnKind.Roll);

    /// <summary>The engine moves a stalled scene on (a planned fight, an exit, the conclusion), as the player asked.</summary>
    public Task ProgressAsync(string option) => PlayAsync(GameTurnKind.Progress, option);

    /// <summary>Sets the character a goal of their own, or says what to change in the one shown; false: the turn failed, the text is still to be sent.</summary>
    public Task<bool> SetGoalAsync(string text) => PlayAsync(GameTurnKind.Goal, text.Trim());

    /// <summary>Sets out on a journey of the map; <paramref name="text"/> says it meanwhile, and stays in the input if the turn fails.</summary>
    public Task TravelAsync(string journey, string text) => PlayAsync(GameTurnKind.Travel, journey, typed: text);

    /// <summary>Sends the player's text (typed, or a suggested action); it comes back in the input when the turn fails.</summary>
    public async Task SendAsync(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || Busy)
            return;
        Draft = "";
        await PlayAsync(GameTurnKind.Input, text, typed: text);
    }

    /// <summary>A button of the encounter panel: its command is sent like a typed input.</summary>
    public Task CommandAsync(string command) => PlayAsync(GameTurnKind.Input, command);

    /// <summary>
    /// A button of the character sheet (equip, put away…): during a fight it is an encounter command (draw a weapon),
    /// otherwise a command on the character, without the GM.
    /// </summary>
    public Task SheetCommandAsync(string command) => State?.Encounter is not null
        ? CommandAsync(command)
        : TurnAsync(ct => _api.PostAsync<GameTurnResponse>($"{Url}/command", new PlayerInputRequest(command), ct));

    /// <summary>Has the GM tell its last narration again: the X card, or another telling (not streamed).</summary>
    public Task RewriteAsync(bool xCard) =>
        TurnAsync(ct => _api.PostAsync<GameTurnResponse>($"{Url}/rewrite", new RewriteRequest(xCard), ct));

    /// <summary>The next question of the character's pending choices (e.g. a new level) after <paramref name="answers"/>; null: it failed.</summary>
    public async Task<CreationStepDto?> NextChoiceAsync(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        CreationStepDto? step = null;
        await RequestAsync(async () => step = await _api.PostAsync<CreationStepDto>($"{Url}/choices", new CreationRequest(answers)));
        return step;
    }

    /// <summary>Makes the character's pending choices, without the GM; false: it failed.</summary>
    public Task<bool> MakeChoicesAsync(IReadOnlyList<IReadOnlyList<string>> answers) =>
        TurnAsync(ct => _api.PostAsync<GameTurnResponse>($"{Url}/choices/apply", new CreationRequest(answers), ct));

    /// <summary>Turns an option of the game on or off (no GM call).</summary>
    public Task SetOptionAsync((string Id, string Value, bool Attested) change) => RequestAsync(async () =>
        State = await _api.PostAsync<GameStateDto>($"{Url}/options", new GameOptionRequest(change.Id, change.Value == "on", change.Value, change.Attested)));

    public Task SetTacticsAsync((string Companion, string Tactics) change) => RequestAsync(async () =>
        State = await _api.PostAsync<GameStateDto>($"{Url}/companions/{change.Companion}/tactics", new CompanionTacticsRequest(change.Tactics)));

    /// <summary>Undoes the last turn; the text the player had typed for it comes back in the input.</summary>
    public Task UndoAsync() => RequestAsync(async () =>
    {
        var before = await _api.PostAsync<UndoResponse>($"{Url}/undo");
        State = before.State;
        Draft = before.Input ?? Draft;
        Undone++;
    });

    /// <summary>Stops the turn being played: the game stays as before it.</summary>
    public void Interrupt()
    {
        _interrupted = true;
        _stop?.Cancel();
    }

    /// <summary>A request that changes the game without a turn.</summary>
    private async Task RequestAsync(Func<Task> request)
    {
        if (Busy)
            return;
        (Busy, Error) = (true, null);
        Changed?.Invoke();
        try
        {
            await request();
        }
        catch (ApiException ex)
        {
            Error = ex.Message;
        }
        finally
        {
            Busy = false;
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Rolls wait and the player wants them made without a click (option auto-rolls). Not once the page is left: the game may be
    /// forgotten at the end of its turn (<see cref="OpenGames.LeaveAsync"/>); they are made when it opens again.
    /// </summary>
    private bool RollsByItself => Shown && IsOn("auto-rolls") && State is { IsOver: false, PendingRolls.Count: > 0 };

    /// <summary>Plays a turn, then the rolls it asks for when they are automatic: each a turn of its own, saved and undone like the others. False: that turn failed, or was interrupted.</summary>
    private async Task<bool> PlayAsync(GameTurnKind kind, string? argument = null, string? typed = null)
    {
        bool done = await TurnAsync(ct => _line.PlayAsync(kind, argument, ct), typed), played = done;
        while (played && !_interrupted && RollsByItself)
            played = await TurnAsync(ct => _line.PlayAsync(GameTurnKind.Roll, null, ct));
        return done;
    }

    /// <summary>Plays a turn, known to <see cref="RunningTurns"/>; false: it failed, or was interrupted.</summary>
    /// <param name="typed">The player's text it answers: shown meanwhile, given back if the turn fails.</param>
    private async Task<bool> TurnAsync(Func<CancellationToken, Task<GameTurnResponse>> turn, string? typed = null)
    {
        if (Busy)
            return false;
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = new CancellationTokenSource();
        (_stop, Ended, Busy, Error, _interrupted) = (stop, ended.Task, true, null, false);
        // Encounter commands are not echoed: the encounter's lines describe what was done.
        PendingInput = State?.Encounter is null ? typed : null;
        Turn.Begin();
        Changed?.Invoke();
        try
        {
            await _turns.RunAsync(stop, ct => FollowAsync(turn, ct));
        }
        finally
        {
            Turn.End();
            (_stop, Busy, PendingInput) = (null, false, null);
            Played++;
            if (Error is not null && typed is not null && Draft.Length == 0)
                Draft = typed;
            Changed?.Invoke();
            ended.SetResult();
        }
        return Error is null;
    }

    private async Task FollowAsync(Func<CancellationToken, Task<GameTurnResponse>> turn, CancellationToken ct)
    {
        // A turn that fails leaves the save as it was: a fight shown during the turn did not happen.
        var before = State;
        try
        {
            State = (await turn(ct)).State;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            await ReadInterruptedAsync(before);
        }
        catch (ApiException ex)
        {
            (State, Error) = (before, ex.Message);
        }
        catch (Exception)
        {
            (State, Error) = (before, _language.T("Connexion au serveur perdue. Rechargez la page.", "Connection to the server lost. Reload the page."));
        }
    }

    /// <summary>
    /// After an interruption: the game as saved (asking for it waits for the end of the turn). The turn is cancelled, unless it
    /// had just been saved: it is then shown as played.
    /// </summary>
    private async Task ReadInterruptedAsync(GameStateDto? before)
    {
        try
        {
            State = await _api.GetAsync<GameStateDto>(Url);
            if (Lines(State) == Lines(before))
                Error = _language.T("MJ interrompu : le tour est annulé, la partie est comme avant.", "GM interrupted: the turn is cancelled, the game is as before it.");
        }
        catch (ApiException ex)
        {
            (State, Error) = (before, ex.Message);
        }
    }

    private void ShowFight(EncounterUpdateDto update)
    {
        if (State is null)
            return;
        State = State with { Encounter = update.Encounter, Sheet = update.Sheet };
        Changed?.Invoke();
    }

    public ValueTask DisposeAsync() => _line.DisposeAsync();
}

/// <summary>
/// The games open in the interface. A turn being played goes on when the player leaves the play page, and keeps its connection
/// until its end (the server would cancel it otherwise): coming back meanwhile finds the same <see cref="OpenGame"/>, the
/// narration being written included.
/// </summary>
public sealed class OpenGames(ApiClient api, UiLanguage language, GameTurnClient client, RunningTurns turns)
{
    private readonly List<OpenGame> _games = [];

    /// <summary>The game for the page about to show it: to load (<see cref="OpenGame.State"/> null), or left during the turn it is still playing.</summary>
    public OpenGame Open(string systemId, string id)
    {
        var game = _games.Find(g => g.SystemId == systemId && g.Id == id);
        if (game is null)
            _games.Add(game = new OpenGame(systemId, id, api, language, client, turns));
        game.Shown = true;
        return game;
    }

    /// <summary>The page no longer shows the game: it is forgotten, once the turn being played has ended, unless the player came back meanwhile.</summary>
    public async Task LeaveAsync(OpenGame game)
    {
        game.Shown = false;
        await game.Ended;
        if (!game.Shown && _games.Remove(game))
            await game.DisposeAsync();
    }
}
