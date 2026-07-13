using System.Text.Json.Serialization;

namespace StoryMaker.RawData;

public class WorldData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    // Background / lore of the world.
    public string Description { get; set; } = "";
}

public class CharacterData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Occupation { get; set; } = "";
    public string Motivations { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> Traits { get; set; } = new();
}

// A scene type as configured for one story (the player can customize the list).
public class SceneTypeData
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
}

public class TurnData
{
    public string CharacterName { get; set; } = "";
    public string Content { get; set; } = "";
    public bool IsNarration { get; set; }
}

public class SceneData
{
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Summary { get; set; }
    public List<TurnData> Turns { get; set; } = new();
    public bool IsEnded { get; set; }
}

public class ChapterData
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string? Summary { get; set; }
    public List<SceneData> Scenes { get; set; } = new();
    public bool IsEnded { get; set; }
}

public class StoryData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public WorldData World { get; set; } = new();
    public CharacterData Protagonist { get; set; } = new();
    public List<CharacterData> Companions { get; set; } = new();
    // Characters introduced during play (by the narrator or the player); story-local.
    public List<CharacterData> SecondaryCharacters { get; set; } = new();
    // Player-defined story directives that must strongly shape the story.
    public List<string> Traits { get; set; } = new();
    public List<SceneTypeData> SceneTypes { get; set; } = new();
    public List<ChapterData> Chapters { get; set; } = new();
    public bool ProtagonistControlledByHuman { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    [JsonIgnore] public ChapterData? CurrentChapter => Chapters.LastOrDefault();
    [JsonIgnore] public SceneData? CurrentScene => CurrentChapter?.Scenes.LastOrDefault();
}
