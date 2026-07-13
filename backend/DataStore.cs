using System.Text.Encodings.Web;
using System.Text.Json;
using StoryMaker.RawData;

// JSON file persistence: data/worlds.json, data/characters.json, data/stories/{id}.json.
public class DataStore
{
    private readonly string _root;
    private readonly string _storiesDir;
    private readonly object _lock = new();
    private readonly JsonSerializerOptions _json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    private readonly List<WorldData> _worlds;
    private readonly List<CharacterData> _characters;

    public DataStore(string rootDirectory)
    {
        _root = rootDirectory;
        _storiesDir = Path.Combine(_root, "stories");
        Directory.CreateDirectory(_storiesDir);
        _worlds = LoadFile<List<WorldData>>(WorldsFile) ?? new();
        _characters = LoadFile<List<CharacterData>>(CharactersFile) ?? new();
    }

    private string WorldsFile => Path.Combine(_root, "worlds.json");
    private string CharactersFile => Path.Combine(_root, "characters.json");
    private string StoryFile(string id) => Path.Combine(_storiesDir, id + ".json");

    // ── Worlds ────────────────────────────────────────────────────────────────

    public List<WorldData> GetWorlds() { lock (_lock) return _worlds.ToList(); }

    public WorldData SaveWorld(WorldData world)
    {
        lock (_lock)
        {
            var existing = _worlds.FindIndex(w => w.Id == world.Id);
            if (existing >= 0) _worlds[existing] = world;
            else _worlds.Add(world);
            WriteFile(WorldsFile, _worlds);
        }
        return world;
    }

    public bool DeleteWorld(string id)
    {
        lock (_lock)
        {
            int removed = _worlds.RemoveAll(w => w.Id == id);
            if (removed > 0) WriteFile(WorldsFile, _worlds);
            return removed > 0;
        }
    }

    // ── Characters ────────────────────────────────────────────────────────────

    public List<CharacterData> GetCharacters() { lock (_lock) return _characters.ToList(); }

    public CharacterData? GetCharacter(string id) { lock (_lock) return _characters.FirstOrDefault(c => c.Id == id); }
    public WorldData? GetWorld(string id) { lock (_lock) return _worlds.FirstOrDefault(w => w.Id == id); }

    public CharacterData SaveCharacter(CharacterData character)
    {
        lock (_lock)
        {
            var existing = _characters.FindIndex(c => c.Id == character.Id);
            if (existing >= 0) _characters[existing] = character;
            else _characters.Add(character);
            WriteFile(CharactersFile, _characters);
        }
        return character;
    }

    public bool DeleteCharacter(string id)
    {
        lock (_lock)
        {
            int removed = _characters.RemoveAll(c => c.Id == id);
            if (removed > 0) WriteFile(CharactersFile, _characters);
            return removed > 0;
        }
    }

    // ── Stories ───────────────────────────────────────────────────────────────

    public List<StoryData> GetStories()
    {
        lock (_lock)
        {
            return Directory.EnumerateFiles(_storiesDir, "*.json")
                .Select(f => LoadFile<StoryData>(f))
                .Where(s => s != null)
                .Select(s => s!)
                .OrderByDescending(s => s.UpdatedAt)
                .ToList();
        }
    }

    public StoryData? GetStory(string id)
    {
        lock (_lock) return File.Exists(StoryFile(id)) ? LoadFile<StoryData>(StoryFile(id)) : null;
    }

    public void SaveStory(StoryData story)
    {
        lock (_lock) WriteFile(StoryFile(story.Id), story);
    }

    public bool DeleteStory(string id)
    {
        lock (_lock)
        {
            if (!File.Exists(StoryFile(id))) return false;
            File.Delete(StoryFile(id));
            return true;
        }
    }

    // ── File helpers ──────────────────────────────────────────────────────────

    private T? LoadFile<T>(string path) where T : class
    {
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), _json); }
        catch { return null; }
    }

    private void WriteFile<T>(string path, T value) =>
        File.WriteAllText(path, JsonSerializer.Serialize(value, _json));
}
