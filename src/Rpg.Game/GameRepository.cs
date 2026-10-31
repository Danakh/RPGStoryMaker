using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>Stores games as JSON files (one per game) in "&lt;saves&gt;/&lt;system id&gt;/games". SQLite comes later.</summary>
public sealed class GameRepository(string systemSavesDirectory)
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string Directory { get; } = Path.Combine(systemSavesDirectory, "games");

    public IReadOnlyList<GameSession> List()
    {
        if (!System.IO.Directory.Exists(Directory))
            return [];
        return System.IO.Directory.EnumerateFiles(Directory, "*.json")
            .Select(Load)
            .OrderBy(g => g.Id, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Finds a game by id or title (case and accents ignored).</summary>
    public GameSession Find(string idOrTitle)
    {
        if (File.Exists(PathOf(idOrTitle)))
            return Load(PathOf(idOrTitle));
        var key = TextKeys.Normalize(idOrTitle);
        return List().FirstOrDefault(g => TextKeys.Normalize(g.Title) == key)
            ?? throw new LocalizedException(
                $"Partie introuvable : « {idOrTitle} ». Voir « rpg play list ».",
                $"Game not found: \"{idOrTitle}\". See \"rpg play list\".");
    }

    public void Save(GameSession session)
    {
        System.IO.Directory.CreateDirectory(Directory);
        // Write then rename, so that a crash never leaves a truncated save.
        var path = PathOf(session.Id);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, Serialize(session));
        File.Move(temporary, path, overwrite: true);
    }

    public void Delete(GameSession session) => File.Delete(PathOf(session.Id));

    /// <summary>Slug of the title, suffixed if already taken.</summary>
    public string NewId(string title)
    {
        var slug = TextKeys.Normalize(title);
        if (slug.Length == 0)
            slug = "partie";
        var id = slug;
        for (int i = 2; File.Exists(PathOf(id)); i++)
            id = $"{slug}-{i}";
        return id;
    }

    public static string Serialize(GameSession session) => JsonSerializer.Serialize(session, JsonOptions);

    public static GameSession Deserialize(string json) =>
        JsonSerializer.Deserialize<GameSession>(json, JsonOptions) ?? throw new InvalidDataException("Empty game file.");

    private string PathOf(string id) => Path.Combine(Directory, id + ".json");

    private static GameSession Load(string path) => Deserialize(File.ReadAllText(path));
}
