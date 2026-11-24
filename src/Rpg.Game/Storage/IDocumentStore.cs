namespace Rpg.Game.Storage;

/// <summary>A stored document: its id in its collection and when it was last written (UTC).</summary>
public sealed record DocumentInfo(string Id, DateTime Updated);

/// <summary>
/// Where the JSON documents of one space are kept — a space being what one player owns for one rule system: games,
/// characters, worlds, campaigns, adventures, each in its collection (see <see cref="Collections"/>). The repositories
/// (<see cref="GameRepository"/>, <see cref="Settings.SettingLibrary"/>, the rule systems' character stores) only know
/// this interface: files today (<see cref="FileDocumentStore"/>), a database later.
/// </summary>
public interface IDocumentStore
{
    /// <summary>The documents of a collection, by id (ordinal order); empty when the collection does not exist.</summary>
    IReadOnlyList<DocumentInfo> List(string collection);

    /// <summary>False for an id no document can have (see <see cref="Write"/>).</summary>
    bool Exists(string collection, string id);

    /// <summary>The document's JSON; null when there is none.</summary>
    string? Read(string collection, string id);

    /// <summary>
    /// Creates or replaces a document, all or nothing (a crash never leaves a truncated document).
    /// An id is a name without path: letters, digits and punctuation a file name accepts.
    /// </summary>
    void Write(string collection, string id, string json);

    /// <summary>Deletes a document; nothing happens when there is none.</summary>
    void Delete(string collection, string id);

    /// <summary>Where a collection is kept, to tell the user (a folder path, the name of a database).</summary>
    string Describe(string collection);
}

/// <summary>Names of the collections the core uses; rule systems name their own.</summary>
public static class Collections
{
    public const string Games = "games";
    /// <summary>Saves of games before their last turns, to undo them (<see cref="GameRepository.Undo"/>).</summary>
    public const string Undo = "undo";
    public const string Characters = "characters";
    public const string Worlds = "worlds";
    public const string Campaigns = "campaigns";
    public const string Adventures = "adventures";
}
