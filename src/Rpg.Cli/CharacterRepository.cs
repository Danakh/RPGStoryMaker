using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Localization;
using Rpg.Rules.Characters;
using Rpg.Rules.Text;

namespace Rpg.Cli;

/// <summary>
/// Stores characters as JSON files (one per character) in a saves directory.
/// Temporary: phase 2 moves persistence to SQLite in Rpg.Game.
/// </summary>
public sealed class CharacterRepository(string directory)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public string Directory { get; } = Path.Combine(directory, "characters");

    /// <summary>--saves option, else RPG_SAVES_DIR, else ./saves.</summary>
    public static CharacterRepository FromArgs(CliArgs cli) =>
        new(cli.Get("saves") ?? Environment.GetEnvironmentVariable("RPG_SAVES_DIR") ?? "saves");

    public IReadOnlyList<CharacterSheet> List()
    {
        if (!System.IO.Directory.Exists(Directory))
            return [];
        return System.IO.Directory.EnumerateFiles(Directory, "*.json")
            .Select(Load)
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Finds a character by id or by name (case and accents ignored).</summary>
    public CharacterSheet Find(string idOrName)
    {
        var key = RulesText.Normalize(idOrName);
        return List().FirstOrDefault(c => c.Id == idOrName || RulesText.Normalize(c.Name) == key)
            ?? throw new LocalizedException(
                $"Personnage introuvable : « {idOrName} ». Voir « rpg character list ».",
                $"Character not found: \"{idOrName}\". See \"rpg character list\".");
    }

    public void Save(CharacterSheet sheet)
    {
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(PathOf(sheet.Id), JsonSerializer.Serialize(sheet, JsonOptions));
    }

    public void Delete(CharacterSheet sheet) => File.Delete(PathOf(sheet.Id));

    /// <summary>Slug of the name, suffixed if already taken.</summary>
    public string NewId(string name)
    {
        var slug = RulesText.Normalize(name);
        if (slug.Length == 0)
            slug = "personnage";
        var id = slug;
        for (int i = 2; File.Exists(PathOf(id)); i++)
            id = $"{slug}-{i}";
        return id;
    }

    private string PathOf(string id) => Path.Combine(Directory, id + ".json");

    private static CharacterSheet Load(string path) =>
        JsonSerializer.Deserialize<CharacterSheet>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException($"Empty character file: {path}.");
}
