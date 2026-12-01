using System.Text.Json;

namespace Rpg.Game.Storage;

/// <summary>
/// Documents in memory: the browser demo (copied to the browser's storage after each change through <see cref="Changed"/> and
/// <see cref="Export"/>), tests. Same ids as <see cref="FileDocumentStore"/>.
/// </summary>
public sealed class MemoryDocumentStore(string name = "memory") : IDocumentStore
{
    private readonly Dictionary<string, SortedDictionary<string, (string Json, DateTime Updated)>> _collections = [];
    private readonly Lock _gate = new();

    /// <summary>A document was written or deleted.</summary>
    public event Action? Changed;

    public IReadOnlyList<DocumentInfo> List(string collection)
    {
        lock (_gate)
            return _collections.TryGetValue(collection, out var documents)
                ? [.. documents.Select(d => new DocumentInfo(d.Key, d.Value.Updated))]
                : [];
    }

    public bool Exists(string collection, string id)
    {
        lock (_gate)
            return FileDocumentStore.IsValidId(id) && _collections.TryGetValue(collection, out var documents) && documents.ContainsKey(id);
    }

    public string? Read(string collection, string id)
    {
        lock (_gate)
            return FileDocumentStore.IsValidId(id) && _collections.TryGetValue(collection, out var documents) && documents.TryGetValue(id, out var document)
                ? document.Json
                : null;
    }

    public void Write(string collection, string id, string json)
    {
        CheckId(id);
        lock (_gate)
        {
            if (!_collections.TryGetValue(collection, out var documents))
                _collections[collection] = documents = new(StringComparer.Ordinal);
            documents[id] = (json, DateTime.UtcNow);
        }
        Changed?.Invoke();
    }

    public void Delete(string collection, string id)
    {
        CheckId(id);
        bool removed;
        lock (_gate)
            removed = _collections.TryGetValue(collection, out var documents) && documents.Remove(id);
        if (removed)
            Changed?.Invoke();
    }

    public string Describe(string collection) => $"{name}/{collection}";

    private static void CheckId(string id)
    {
        if (!FileDocumentStore.IsValidId(id))
            throw new ArgumentException($"Invalid document id: \"{id}\".", nameof(id));
    }

    private sealed record Saved(string Collection, string Id, string Json, DateTime Updated);

    /// <summary>Every document, as one JSON text (<see cref="Import"/> reads it back).</summary>
    public string Export()
    {
        lock (_gate)
            return JsonSerializer.Serialize(_collections.SelectMany(c => c.Value.Select(d => new Saved(c.Key, d.Key, d.Value.Json, d.Value.Updated))).ToList());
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
                if (!FileDocumentStore.IsValidId(document.Id))
                    continue;
                if (!_collections.TryGetValue(document.Collection, out var documents))
                    _collections[document.Collection] = documents = new(StringComparer.Ordinal);
                documents[document.Id] = (document.Json, document.Updated);
            }
        }
    }
}
