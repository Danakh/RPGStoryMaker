using System.Text.Json;
using Rpg.Localization;

namespace Rpg.Game.Storage;

/// <summary>
/// The player's characters of a rule system, one JSON document per sheet in <see cref="Collections.Characters"/>, followed by the
/// pregenerated ones, which are never written. Each game keeps its own copy, so playing never changes these documents.
/// </summary>
/// <typeparam name="TSheet">The system's character sheet.</typeparam>
public abstract class SheetRepository<TSheet>(IDocumentStore store, JsonSerializerOptions json) where TSheet : class
{
    protected abstract string IdOf(TSheet sheet);
    protected abstract string NameOf(TSheet sheet);

    /// <summary>The same sheet under this id and name.</summary>
    protected abstract TSheet WithIdentity(TSheet sheet, string id, string name);

    /// <summary>The characters shipped with the system.</summary>
    protected abstract IReadOnlyList<TSheet> Shipped { get; }

    /// <summary>The store the characters are kept in.</summary>
    public IDocumentStore Store => store;

    /// <summary>Where the characters are kept, to tell the user.</summary>
    public string Location => store.Describe(Collections.Characters);

    /// <summary>The player's characters, by name.</summary>
    public IReadOnlyList<TSheet> List() => store.List(Collections.Characters)
        .Select(d => Read(d.Id))
        .OrderBy(NameOf, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    /// <summary>The player's characters (by name), then the pregenerated ones.</summary>
    public IReadOnlyList<TSheet> All() => [.. List(), .. Shipped];

    /// <summary>A character by id or by name (case and accents ignored): the player's first, then a pregenerated one. An id wins over a name, which another character may have taken.</summary>
    public TSheet Find(string idOrName)
    {
        TSheet? In(IReadOnlyList<TSheet> sheets) =>
            sheets.FirstOrDefault(s => IdOf(s) == idOrName) ?? sheets.FirstOrDefault(s => TextKeys.Same(NameOf(s), idOrName));
        return In(List()) ?? In(Shipped)
            ?? throw new LocalizedException(
                $"Personnage introuvable : « {idOrName} ». Voir « rpg character list ».",
                $"Character not found: \"{idOrName}\". See \"rpg character list\".");
    }

    public bool IsPregenerated(string id) => Shipped.Any(s => IdOf(s) == id);

    /// <summary>Saves a character of the player; pregenerated characters cannot be changed.</summary>
    public void Save(TSheet sheet)
    {
        RefusePregenerated(sheet);
        store.Write(Collections.Characters, IdOf(sheet), JsonSerializer.Serialize(sheet, json));
    }

    /// <summary>Saves a new character under an id of its own, with the answers it was created with.</summary>
    public TSheet Create(TSheet sheet, IReadOnlyList<IReadOnlyList<string>> answers)
    {
        var created = WithIdentity(sheet, NewId(NameOf(sheet)), NameOf(sheet));
        SaveWithAnswers(created, answers);
        return created;
    }

    /// <summary>Puts a character created again in the place of the player's character <paramref name="id"/>, which keeps its id.</summary>
    public TSheet Replace(string id, TSheet sheet, IReadOnlyList<IReadOnlyList<string>> answers)
    {
        Own(id);
        var replaced = WithIdentity(sheet, id, NameOf(sheet));
        SaveWithAnswers(replaced, answers);
        return replaced;
    }

    /// <summary>The answers the player's character was created with (the first one is its name); null: not kept.</summary>
    public IReadOnlyList<IReadOnlyList<string>>? Answers(string id) =>
        store.Exists(Collections.Characters, id) && store.Read(Collections.CharacterAnswers, id) is { } saved
            ? JsonSerializer.Deserialize<List<List<string>>>(saved)
            : null;

    /// <summary>Gives a character of the player another name; it keeps its id.</summary>
    public void Rename(string id, string name)
    {
        Save(WithIdentity(Own(id), id, name));
        if (Answers(id) is { Count: > 0 } answers)
            WriteAnswers(id, [[name], .. answers.Skip(1)]);
    }

    /// <summary>Deletes the player's character of exactly this id.</summary>
    public void Delete(string id) => Delete(Own(id));

    private void SaveWithAnswers(TSheet sheet, IReadOnlyList<IReadOnlyList<string>> answers)
    {
        Save(sheet);
        WriteAnswers(IdOf(sheet), answers);
    }

    private void WriteAnswers(string id, IReadOnlyList<IReadOnlyList<string>> answers) =>
        store.Write(Collections.CharacterAnswers, id, JsonSerializer.Serialize(answers));

    /// <summary>The player's character of exactly this id.</summary>
    private TSheet Own(string id)
    {
        if (Shipped.FirstOrDefault(s => IdOf(s) == id) is { } shipped)
            RefusePregenerated(shipped);
        return store.Exists(Collections.Characters, id)
            ? Read(id)
            : throw new LocalizedException($"Personnage introuvable : « {id} ».", $"Character not found: \"{id}\".");
    }

    /// <summary>Deletes a character of the player; pregenerated characters cannot be deleted.</summary>
    public void Delete(TSheet sheet)
    {
        RefusePregenerated(sheet);
        store.Delete(Collections.Characters, IdOf(sheet));
        store.Delete(Collections.CharacterAnswers, IdOf(sheet));
    }

    /// <summary>Slug of the name (letters and digits of any alphabet), suffixed if already taken.</summary>
    public string NewId(string name)
    {
        var slug = TextKeys.Normalize(name) is { Length: > 0 } key ? key : "character";
        var id = slug;
        for (int i = 2; IsPregenerated(id) || store.Exists(Collections.Characters, id); i++)
            id = $"{slug}-{i}";
        return id;
    }

    private void RefusePregenerated(TSheet sheet)
    {
        if (IsPregenerated(IdOf(sheet)))
            throw new LocalizedException(
                $"{NameOf(sheet)} est un personnage prétiré : il ne se modifie ni ne se supprime (une partie en joue une copie).",
                $"{NameOf(sheet)} is a pregenerated character: it cannot be changed nor deleted (a game plays a copy).");
    }

    private TSheet Read(string id) =>
        JsonSerializer.Deserialize<TSheet>(store.Read(Collections.Characters, id) ?? "null", json)
            ?? throw new InvalidDataException($"Empty character document: {id}.");
}
