using StoryMaker.Games;

namespace StoryMaker.Players;

public class HumanPlayer : Player
{
    private TaskCompletionSource<string>? _pendingAction;

    public HumanPlayer(string name, string description, string @class)
    {
        Name = name;
        Description = description;
        Class = @class;
    }

    // Raised when the game loop needs this player's action.
    // The subscriber must call SubmitAction() to unblock the game loop.
    public event EventHandler<string>? ActionRequested;

    public override Task<string> RequestAction(string narration)
    {
        _pendingAction = new TaskCompletionSource<string>();
        ActionRequested?.Invoke(this, narration);
        return _pendingAction.Task;
    }

    public void SubmitAction(string action)
    {
        _pendingAction?.TrySetResult(action);
    }
}
