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

    /// <summary>An id is a file name: no path, nothing the file system refuses.</summary>
    private static bool IsValidId(string id) =>
        id.Length > 0 && id != "." && id != ".." && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static void CheckId(string id)
    {
        if (!IsValidId(id))
            throw new ArgumentException($"Invalid document id: \"{id}\".", nameof(id));
    }
}
