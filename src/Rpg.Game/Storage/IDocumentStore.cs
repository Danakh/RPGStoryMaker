namespace Rpg.Game.Storage;

/// <summary>
/// A stored document: its id in its collection, when it was last written (UTC) and its header (a small JSON summary written
/// with it, so that a list does not read every document; null when none was given).
/// </summary>
public sealed record DocumentInfo(string Id, DateTime Updated, string? Header = null);

/// <summary>
/// Where the JSON documents of one space are kept — a space being what one player owns for one rule system: games,
/// characters, worlds, campaigns, adventures, each in its collection (see <see cref="Collections"/>). A document may have
/// <b>entries</b> appended to it (a game's log): written a few at a time instead of rewriting the whole document. The
/// repositories (<see cref="GameRepository"/>, <see cref="Settings.SettingLibrary"/>, the rule systems' character stores) only
/// know this interface: a SQLite database (Rpg.Storage) for the CLI and the server, memory for the browser demo and tests.
/// </summary>
public interface IDocumentStore
{
    /// <summary>The documents of a collection, by id (ordinal order); empty when the collection does not exist.</summary>
    IReadOnlyList<DocumentInfo> List(string collection);

    /// <summary>False for an id no document can have (see <see cref="DocumentIds"/>).</summary>
    bool Exists(string collection, string id);

    /// <summary>The document's JSON; null when there is none.</summary>
    string? Read(string collection, string id);

    /// <summary>Creates or replaces a document and its header, all or nothing; its entries are kept.</summary>
    void Write(string collection, string id, string json, string? header = null);

    /// <summary>
    /// Creates or replaces a document and its header, keeps its first <paramref name="entriesKept"/> entries and appends
    /// <paramref name="appended"/> after them, all or nothing.
    /// </summary>
    void Write(string collection, string id, string json, string? header, int entriesKept, IReadOnlyList<string> appended);

    /// <summary>The document's entries, in the order they were appended; empty when there is none.</summary>
    IReadOnlyList<string> ReadEntries(string collection, string id);

    /// <summary>How many entries the document has.</summary>
    int CountEntries(string collection, string id);

    /// <summary>Deletes a document and its entries; nothing happens when there is none.</summary>
    void Delete(string collection, string id);

    /// <summary>Where a collection is kept, to tell the user (the name of a database and the space).</summary>
    string Describe(string collection);
}

/// <summary>
/// What an id may be: a name a file could have on every platform (no path, no control character, nothing Windows refuses), so
/// that a document can always be exported to a file of its own.
/// </summary>
public static class DocumentIds
{
    private static readonly System.Buffers.SearchValues<char> Invalid = System.Buffers.SearchValues.Create(
        [.. Enumerable.Range(0, 32).Select(c => (char)c), '/', '\\', '<', '>', ':', '"', '|', '?', '*']);

    public static bool IsValid(string id) =>
        id.Length > 0 && id != "." && id != ".." && id.AsSpan().IndexOfAny(Invalid) < 0;

    /// <exception cref="ArgumentException">The id is not valid.</exception>
    public static void Check(string id)
    {
        if (!IsValid(id))
            throw new ArgumentException($"Invalid document id: \"{id}\".", nameof(id));
    }

    /// <exception cref="ArgumentOutOfRangeException">Fewer than zero entries kept.</exception>
    public static void CheckKept(int entriesKept)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(entriesKept);
    }
}

/// <summary>Names of the collections the core uses; rule systems name their own.</summary>
public static class Collections
{
    public const string Games = "games";
    /// <summary>States of games before their last turns, to undo them (<see cref="GameRepository.Undo"/>).</summary>
    public const string Undo = "undo";
    public const string Points = "points";
    public const string Characters = "characters";
    /// <summary>The answers each character was created with, by its id, to go back on a choice (<see cref="SheetRepository{TSheet}.Answers"/>).</summary>
    public const string CharacterAnswers = "character-answers";
    public const string Worlds = "worlds";
    public const string Campaigns = "campaigns";
    public const string Adventures = "adventures";
    /// <summary>The campaigns being written step by step (<see cref="Settings.CampaignDrafts"/>).</summary>
    public const string Drafts = "drafts";
    /// <summary>The world chronicles: what each game left in its world, kept after the game is deleted (<see cref="Chronicle.ChronicleArchive"/>).</summary>
    public const string Chronicles = "chronicles";
    /// <summary>The practice fight in progress, one per space (<see cref="Practice.PracticeFight"/>).</summary>
    public const string Practice = "practice";
}
