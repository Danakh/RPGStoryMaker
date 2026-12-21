using Rpg.Web;

namespace Rpg.Server.Tests;

/// <summary>The turns the interface follows: the models do not change while the GM plays one, and interrupting waits for its real end.</summary>
public class RunningTurnsTests
{
    [Fact]
    public async Task Stopping_CancelsTheTurn_AndWaitsForItsEnd()
    {
        var turns = new RunningTurns();
        var cleaned = new TaskCompletionSource();
        using var stop = new CancellationTokenSource();
        var turn = turns.RunAsync(stop, async ct =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, ct);
            }
            catch (OperationCanceledException)
            {
                await cleaned.Task;
            }
        });
        Assert.True(turns.Active);
        Assert.False(turns.Stopping);

        var stopped = turns.StopAsync();
        Assert.True(turns.Stopping);
        Assert.False(stopped.IsCompleted);

        cleaned.SetResult();
        await stopped;
        await turn;
        Assert.False(turns.Active);
        Assert.False(turns.Stopping);
    }

    [Fact]
    public async Task AFailedTurn_IsNoLongerRunning()
    {
        var turns = new RunningTurns();
        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAsync<InvalidOperationException>(() => turns.RunAsync(stop, _ => throw new InvalidOperationException()));
        Assert.False(turns.Active);
        await turns.StopAsync();
    }
}
