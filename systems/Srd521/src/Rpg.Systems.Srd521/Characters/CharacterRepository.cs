using System.Text.Json;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Stores characters, one JSON document per character, in the "characters" collection of a <see cref="IDocumentStore"/>.
/// Each game keeps its own copy of the character (see Rpg.Game), so playing never changes these documents.
/// </summary>
public sealed class CharacterRepository(IDocumentStore store)
{
    private static JsonSerializerOptions JsonOptions => CharacterSheetJson.Options;

    /// <summary>The store the characters are kept in.</summary>
    public IDocumentStore Store => store;

    /// <summary>Where the characters are kept, to tell the user.</summary>
    public string Location => store.Describe(Collections.Characters);

    public IReadOnlyList<CharacterSheet> List() => store.List(Collections.Characters)
        .Select(d => Load(d.Id))
        .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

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
        store.Write(Collections.Characters, sheet.Id, JsonSerializer.Serialize(sheet, JsonOptions));
    }

    /// <summary>Deletes a character of the player; pregenerated characters cannot be deleted.</summary>
    public void Delete(CharacterSheet sheet)
    {
        if (Pregenerated.IsPregenerated(sheet.Id))
            throw Pregenerated.ReadOnly(sheet);
        store.Delete(Collections.Characters, sheet.Id);
    }

    /// <summary>Slug of the name, suffixed if already taken.</summary>
    public string NewId(string name)
    {
        var slug = RulesText.Normalize(name);
        if (slug.Length == 0 || Pregenerated.IsPregenerated(slug))
            slug = "personnage";
        var id = slug;
        for (int i = 2; store.Exists(Collections.Characters, id); i++)
            id = $"{slug}-{i}";
        return id;
    }

    private CharacterSheet Load(string id) =>
        JsonSerializer.Deserialize<CharacterSheet>(store.Read(Collections.Characters, id) ?? "null", JsonOptions)
            ?? throw new InvalidDataException($"Empty character document: {id}.");
}
