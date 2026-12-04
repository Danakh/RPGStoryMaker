using System.Text.Json;

namespace Rpg.Game.Storage;

/// <summary>
/// Documents in memory: the browser demo (copied to the browser's storage after each change through <see cref="Changed"/> and
/// <see cref="Export"/>), tests. Same ids as every store (<see cref="DocumentIds"/>).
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
    public event Action? Changed;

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
            return Find(collection, id) is not null;
    }

    public string? Read(string collection, string id)
    {
        lock (_gate)
            return Find(collection, id)?.Json;
    }

    public void Write(string collection, string id, string json, string? header = null)
    {
        DocumentIds.Check(id);
        lock (_gate)
            Put(collection, id, json, header);
        Changed?.Invoke();
    }

    public void Write(string collection, string id, string json, string? header, int entriesKept, IReadOnlyList<string> appended)
    {
        DocumentIds.Check(id);
        DocumentIds.CheckKept(entriesKept);
        lock (_gate)
        {
            var document = Put(collection, id, json, header);
            if (entriesKept < document.Entries.Count)
                document.Entries.RemoveRange(entriesKept, document.Entries.Count - entriesKept);
            document.Entries.AddRange(appended);
        }
        Changed?.Invoke();
    }

    public IReadOnlyList<string> ReadEntries(string collection, string id)
    {
        lock (_gate)
            return Find(collection, id) is { } document ? [.. document.Entries] : [];
    }

    public int CountEntries(string collection, string id)
    {
        lock (_gate)
            return Find(collection, id)?.Entries.Count ?? 0;
    }

    public void Delete(string collection, string id)
    {
        DocumentIds.Check(id);
        bool removed;
        lock (_gate)
            removed = _collections.TryGetValue(collection, out var documents) && documents.Remove(id);
        if (removed)
            Changed?.Invoke();
    }

    public string Describe(string collection) => $"{name}/{collection}";

    private Document? Find(string collection, string id) =>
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

    private sealed record Saved(string Collection, string Id, string Json, DateTime Updated, string? Header = null, List<string>? Entries = null);

    /// <summary>Every document, as one JSON text (<see cref="Import"/> reads it back).</summary>
    public string Export()
    {
        lock (_gate)
            return JsonSerializer.Serialize(_collections.SelectMany(c => c.Value.Select(d =>
                new Saved(c.Key, d.Key, d.Value.Json, d.Value.Updated, d.Value.Header, d.Value.Entries))).ToList());
    }

    /// <summary>Replaces the documents by those of an <see cref="Export"/>; a damaged text leaves the store empty.</summary>
    public void Import(string? exported)
    {
        List<Saved>? saved = null;
        try
        {
            saved = string.IsNullOrEmpty(exported) ? null : JsonSerializer.Deserialize<List<Saved>>(exported);
        }
        catch (JsonException)
        {
            // Damaged: start again.
        }
        lock (_gate)
        {
            _collections.Clear();
            foreach (var document in saved ?? [])
            {
                if (!DocumentIds.IsValid(document.Id))
                    continue;
                var stored = Put(document.Collection, document.Id, document.Json, document.Header);
                stored.Updated = document.Updated;
                stored.Entries.AddRange(document.Entries ?? []);
            }
        }
    }
}
