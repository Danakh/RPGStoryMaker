namespace Rpg.Game.Storage;

/// <summary>
/// Documents as JSON files: "&lt;directory&gt;/&lt;collection&gt;/&lt;id&gt;.json". The directory is the saves directory
/// of one rule system (and, on the server, of one account).
/// </summary>
public sealed class FileDocumentStore(string directory) : IDocumentStore
{
    private const string Extension = ".json";

    public string Directory { get; } = directory;

    public IReadOnlyList<DocumentInfo> List(string collection)
    {
        var folder = Describe(collection);
        if (!System.IO.Directory.Exists(folder))
            return [];
        return System.IO.Directory.EnumerateFiles(folder, "*" + Extension)
            .Select(path => new DocumentInfo(Path.GetFileNameWithoutExtension(path), File.GetLastWriteTimeUtc(path)))
            .OrderBy(d => d.Id, StringComparer.Ordinal)
            .ToList();
    }

    public bool Exists(string collection, string id) => IsValidId(id) && File.Exists(PathOf(collection, id));

    public string? Read(string collection, string id) => Exists(collection, id) ? File.ReadAllText(PathOf(collection, id)) : null;

    public void Write(string collection, string id, string json)
    {
        CheckId(id);
        System.IO.Directory.CreateDirectory(Describe(collection));
        // Write then rename, so that a crash never leaves a truncated document.
        var path = PathOf(collection, id);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, path, overwrite: true);
    }

    public void Delete(string collection, string id)
    {
        CheckId(id);
        File.Delete(PathOf(collection, id));
    }

    public string Describe(string collection) => Path.Combine(Directory, collection);

    private string PathOf(string collection, string id) => Path.Combine(Directory, collection, id + Extension);

    /// <summary>
    /// Characters refused in an id on every platform, so that saves move between Windows and Linux: both path
    /// separators, control characters and what Windows refuses in a file name
    /// (<see cref="Path.GetInvalidFileNameChars"/> only lists '\0' and '/' on Linux).
    /// </summary>
    private static readonly System.Buffers.SearchValues<char> InvalidIdChars = System.Buffers.SearchValues.Create(
        [.. Enumerable.Range(0, 32).Select(c => (char)c), '/', '\\', '<', '>', ':', '"', '|', '?', '*']);

    /// <summary>An id is a file name: no path, nothing a file system refuses.</summary>
    internal static bool IsValidId(string id) =>
        id.Length > 0 && id != "." && id != ".." && id.AsSpan().IndexOfAny(InvalidIdChars) < 0;

    private static void CheckId(string id)
    {
        if (!IsValidId(id))
            throw new ArgumentException($"Invalid document id: \"{id}\".", nameof(id));
    }
}
