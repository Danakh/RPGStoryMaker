namespace StoryMaker.Games;

public class Scene
{
    public SceneType Type { get; set; }
    public string Title { get; set; } = "";
    public List<SceneTurn> Turns { get; } = new();
    public string? Summary { get; private set; }
    public bool IsEnded { get; private set; }

    public void AddNarration(string content) =>
        Turns.Add(new SceneTurn { CharacterName = "Narrator", Content = content, IsNarration = true });

    public void AddPlayerAction(string playerName, string content) =>
        Turns.Add(new SceneTurn { CharacterName = playerName, Content = content });

    public void Close(string summary)
    {
        Summary = summary;
        IsEnded = true;
    }
}

public record SceneSuggestion(SceneType Type, string Title, string Description);
