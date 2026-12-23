using Rpg.Game.Storage;

namespace Rpg.Web.Demo;

/// <summary>
/// What the page keeps in the browser (IndexedDB: hundreds of megabytes): the visitor's documents, a store per rule system for
/// the saves and one for the portraits, and the page's models. All read once before the interface starts
/// (<see cref="LoadAsync"/>); then each change is copied record by record without waiting (<see cref="DocumentMirror"/>), the
/// stores in memory being the ones played. A refused storage only loses the copy, never the game being played.
/// </summary>
public sealed class BrowserStorage
{
    // "-4" keeps a record per document and per entry; "-3" (up to version 0.2) kept each store whole in one, taken over once.
    private const string Saves = "soroto-demo-4:", OlderSaves = "soroto-demo-3:";
    private const string Pictures = "soroto-images-2:", OlderPictures = "soroto-images-1:";

    /// <summary>The page's models (<see cref="Rpg.Hosting.PageModels"/>): API keys included, they never leave this browser.</summary>
    private const string ModelsKey = "soroto-models-1";

    private readonly BrowserRecords _records = new();
    private readonly Dictionary<string, MemoryDocumentStore> _stores = [];
    private string? _models;

    public string? Models() => _models;

    public void SaveModels(string json) => _ = _records.WriteAsync([new RecordChange(ModelsKey, json)]);

    /// <summary>Reads what is kept for the systems (before any request of the interface).</summary>
    public async Task LoadAsync(IEnumerable<string> systemIds)
    {
        _models = await _records.ReadAsync(ModelsKey, ModelsKey + "\0") is [var models] ? models.Value : null;
        foreach (var system in systemIds)
            foreach (var (prefix, older) in new[] { (Saves, OlderSaves), (Pictures, OlderPictures) })
                await DocumentMirror.OpenAsync(Store(prefix + system), _records, prefix + system, older + system);
    }

    public MemoryDocumentStore Open(string systemId) => Store(Saves + systemId);

    /// <summary>The portraits of a rule system.</summary>
    public MemoryDocumentStore OpenImages(string systemId) => Store(Pictures + systemId);

    private MemoryDocumentStore Store(string prefix) =>
        _stores.TryGetValue(prefix, out var store) ? store : _stores[prefix] = new MemoryDocumentStore("navigateur");
}
