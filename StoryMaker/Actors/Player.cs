using StoryMaker.Games;

namespace StoryMaker.Players;

public abstract class Player
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Class { get; set; } = "";

    public abstract Task<string> RequestAction(string narration);

    // Called at the start of each scene to rebuild context with the accumulated story so far.
    public virtual void ResetForScene(StoryContext context) { }
}
