namespace Rpg.Web;

/// <summary>
/// The turns the GM is playing for this page, known to the whole interface: a turn goes on when the player leaves the play page
/// (<see cref="OpenGames"/>), and the models must not change under it (the Tools page asks to interrupt it first).
/// </summary>
public sealed class RunningTurns
{
    private sealed record RunningTurn(CancellationTokenSource Stop, Task Ended);

    private readonly List<RunningTurn> _turns = [];

    /// <summary>A turn is being played (or being interrupted: until it has really ended).</summary>
    public bool Active => _turns.Count > 0;

    /// <summary>Every running turn was asked to stop, and has not ended yet.</summary>
    public bool Stopping => Active && _turns.All(t => t.Stop.IsCancellationRequested);

    public event Action? Changed;

    /// <summary>Follows a turn until it ends; cancelling <paramref name="stop"/> interrupts it.</summary>
    public async Task RunAsync(CancellationTokenSource stop, Func<CancellationToken, Task> turn)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = new RunningTurn(stop, ended.Task);
        _turns.Add(running);
        Changed?.Invoke();
        try
        {
            await turn(stop.Token);
        }
        finally
        {
            _turns.Remove(running);
            ended.SetResult();
            Changed?.Invoke();
        }
    }

    /// <summary>Interrupts the running turns and waits for their end: the games stay as before them.</summary>
    public async Task StopAsync()
    {
        var turns = _turns.ToList();
        foreach (var turn in turns)
            turn.Stop.Cancel();
        Changed?.Invoke();
        await Task.WhenAll(turns.Select(t => t.Ended));
    }
}
