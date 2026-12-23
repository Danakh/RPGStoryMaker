using System.Text.Json;

namespace Rpg.Game.Storage;

/// <summary>What changed in a store: a document written or deleted, and its entries from <paramref name="FirstEntry"/> on.</summary>
public sealed record DocumentChange(string Collection, string Id, int FirstEntry);

/// <summary>A document as a whole, to be kept elsewhere.</summary>
internal sealed record StoredDocument(string Collection, string Id, string Json, DateTime Updated, string? Header = null, List<string>? Entries = null);

/// <summary>
/// Documents in memory: Soroto in the browser (copied to the browser's storage by a <see cref="DocumentMirror"/>, which follows
/// <see cref="Changed"/>), tests. Same ids as every store (<see cref="DocumentIds"/>).
/// </summary>
public sealed class MemoryDocumentStore(string name = "memory") : IDocumentStore
{
    private sealed class Document(string json, string? header)
    {
        public string Json { get; set; } = json;
        public string? Header { get; set; } = header;
        public DateTime Updated { get; set; } = DateTime.UtcNow;
        public List<string> Entries { get; } = [];
    }

    private readonly Dictionary<string, SortedDictionary<string, Document>> _collections = [];
    private readonly Lock _gate = new();

    /// <summary>A document was written or deleted.</summary>
    public event Action<DocumentChange>? Changed;

    public IReadOnlyList<DocumentInfo> List(string collection)
    {
        lock (_gate)
            return _collections.TryGetValue(collection, out var documents)
                ? [.. documents.Select(d => new DocumentInfo(d.Key, d.Value.Updated, d.Value.Header))]
                : [];
    }

    public bool Exists(string collection, string id)
    {
        lock (_gate)
            return Get(collection, id) is not null;
    }

    public string? Read(string collection, string id)
    {
        lock (_gate)
            return Get(collection, id)?.Json;
    }

    public void Write(string collection, string id, string json, string? header = null)
    {
        DocumentIds.Check(id);
        int entries;
        lock (_gate)
            entries = Put(collection, id, json, header).Entries.Count;
        Changed?.Invoke(new DocumentChange(collection, id, entries));
    }

    public void Write(string collection, string id, string json, string? header, int entriesKept, IReadOnlyList<string> appended)
    {
        DocumentIds.Check(id);
        DocumentIds.CheckKept(entriesKept);
        int kept;
        lock (_gate)
        {
            var document = Put(collection, id, json, header);
            kept = Math.Min(entriesKept, document.Entries.Count);
            document.Entries.RemoveRange(kept, document.Entries.Count - kept);
            document.Entries.AddRange(appended);
        }
        Changed?.Invoke(new DocumentChange(collection, id, kept));
    }

    public IReadOnlyList<string> ReadEntries(string collection, string id)
    {
        lock (_gate)
            return Get(collection, id) is { } document ? [.. document.Entries] : [];
    }

    public int CountEntries(string collection, string id)
    {
        lock (_gate)
            return Get(collection, id)?.Entries.Count ?? 0;
    }

    public void Delete(string collection, string id)
    {
        DocumentIds.Check(id);
        bool removed;
        lock (_gate)
            removed = _collections.TryGetValue(collection, out var documents) && documents.Remove(id);
        if (removed)
            Changed?.Invoke(new DocumentChange(collection, id, 0));
    }

    public string Describe(string collection) => $"{name}/{collection}";

    private Document? Get(string collection, string id) =>
        DocumentIds.IsValid(id) && _collections.TryGetValue(collection, out var documents) && documents.TryGetValue(id, out var document)
            ? document
            : null;

    private Document Put(string collection, string id, string json, string? header)
    {
        if (!_collections.TryGetValue(collection, out var documents))
            _collections[collection] = documents = new(StringComparer.Ordinal);
        if (documents.TryGetValue(id, out var document))
        {
            document.Json = json;
            document.Header = header;
            document.Updated = DateTime.UtcNow;
        }
        else
            documents[id] = document = new Document(json, header);
        return document;
    }

    private static StoredDocument Whole(string collection, string id, Document document) =>
        new(collection, id, document.Json, document.Updated, document.Header, [.. document.Entries]);

    /// <summary>A document as it is now, with its entries; null when there is none.</summary>
    internal StoredDocument? Find(string collection, string id)
    {
        lock (_gate)
            return Get(collection, id) is { } document ? Whole(collection, id, document) : null;
    }

    /// <summary>Every document, as one JSON text (<see cref="Import"/> reads it back).</summary>
    public string Export()
    {
        lock (_gate)
            return JsonSerializer.Serialize(_collections.SelectMany(c => c.Value.Select(d => Whole(c.Key, d.Key, d.Value))).ToList());
    }

    /// <summary>Replaces the documents by those of an <see cref="Export"/>; a damaged text leaves the store empty.</summary>
    public void Import(string? exported)
    {
        lock (_gate)
        {
            _collections.Clear();
            Restore(Parse(exported));
        }
    }

    /// <summary>The documents of an <see cref="Export"/>; none when the text is damaged.</summary>
    internal static IReadOnlyList<StoredDocument> Parse(string? exported)
    {
        try
        {
            return string.IsNullOrEmpty(exported) ? [] : JsonSerializer.Deserialize<List<StoredDocument>>(exported) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Puts documents kept elsewhere in the store as they were, in place of those with the same ids; <see cref="Changed"/> does not tell it.</summary>
    internal void Restore(IEnumerable<StoredDocument> documents)
    {
        lock (_gate)
            foreach (var document in documents.Where(d => DocumentIds.IsValid(d.Id)))
            {
                var stored = Put(document.Collection, document.Id, document.Json, document.Header);
                stored.Updated = document.Updated;
                stored.Entries.Clear();
                stored.Entries.AddRange(document.Entries ?? []);
            }
    }
}
