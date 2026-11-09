using System.Text.Json;
using Rpg.Localization;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Stores characters as JSON files (one per character) in a saves directory.
/// Each game keeps its own copy of the character (see Rpg.Game), so playing never changes these files.
/// </summary>
public sealed class CharacterRepository(string directory)
{
    private static JsonSerializerOptions JsonOptions => CharacterSheetJson.Options;

    public string Directory { get; } = Path.Combine(directory, "characters");

    public IReadOnlyList<CharacterSheet> List()
    {
        if (!System.IO.Directory.Exists(Directory))
            return [];
        return System.IO.Directory.EnumerateFiles(Directory, "*.json")
            .Select(Load)
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>The player's characters (by name), then the <see cref="Pregenerated"/> ones.</summary>
    public IReadOnlyList<CharacterSheet> All() => [.. List(), .. Pregenerated.All];

    /// <summary>
    /// Finds a character by id or by name (case and accents ignored): the player's first, then a pregenerated one.
    /// </summary>
    public CharacterSheet Find(string idOrName)
    {
        var key = RulesText.Normalize(idOrName);
        bool Matches(CharacterSheet c) => c.Id == idOrName || RulesText.Normalize(c.Name) == key;
        return List().FirstOrDefault(Matches) ?? Pregenerated.All.FirstOrDefault(Matches)
            ?? throw new LocalizedException(
                $"Personnage introuvable : « {idOrName} ». Voir « rpg character list ».",
                $"Character not found: \"{idOrName}\". See \"rpg character list\".");
    }

    /// <summary>Saves a character of the player; pregenerated characters cannot be changed.</summary>
    public void Save(CharacterSheet sheet)
    {
        if (Pregenerated.IsPregenerated(sheet.Id))
            throw Pregenerated.ReadOnly(sheet);
        System.IO.Directory.CreateDirectory(Directory);
        File.WriteAllText(PathOf(sheet.Id), JsonSerializer.Serialize(sheet, JsonOptions));
    }

    /// <summary>Deletes a character of the player; pregenerated characters cannot be deleted.</summary>
    public void Delete(CharacterSheet sheet)
    {
        if (Pregenerated.IsPregenerated(sheet.Id))
            throw Pregenerated.ReadOnly(sheet);
        File.Delete(PathOf(sheet.Id));
    }

    /// <summary>Slug of the name, suffixed if already taken.</summary>
    public string NewId(string name)
    {
        var slug = RulesText.Normalize(name);
        if (slug.Length == 0 || Pregenerated.IsPregenerated(slug))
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
