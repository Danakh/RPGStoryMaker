using Rpg.Game.Storage;
using Rpg.Web;

namespace Rpg.Web.Demo;

/// <summary>
/// What the page keeps in the browser (IndexedDB: hundreds of megabytes): the visitor's documents, a store per rule system for
/// the saves and one for the portraits, and the page's models. All read once before the interface starts
/// (<see cref="LoadAsync"/>); then each change is copied record by record without waiting (<see cref="DocumentMirror"/>), the
/// stores in memory being the ones played. A refused storage only loses the copy, never the game being played, and the player
/// is told (<see cref="IPageSaves"/>). The browser is asked to keep it all for good at the visitor's first change: what
/// Firefox then asks them makes sense to them.
/// </summary>
public sealed class BrowserStorage : IPageSaves
{
    // "-4" keeps a record per document and per entry; "-3" (up to version 0.2) kept each store whole in one, taken over once.
    private const string Saves = "soroto-demo-4:", OlderSaves = "soroto-demo-3:";
    private const string Pictures = "soroto-images-2:", OlderPictures = "soroto-images-1:";

    /// <summary>The page's models (<see cref="Rpg.Hosting.PageModels"/>): API keys included, they never leave this browser.</summary>
    private const string ModelsKey = "soroto-models-1";

    private readonly BrowserRecords _records = new();
    private readonly Dictionary<string, MemoryDocumentStore> _stores = [];
    private readonly List<DocumentMirror> _mirrors = [];
    private string? _models;
    /// <summary>The page's models the browser refused to write.</summary>
    private string? _modelsLate;
    private SavesTrouble _told;
    private bool _asked;

    public SavesTrouble Trouble => _records.Unreadable ? SavesTrouble.Unreadable
        : _modelsLate is not null || _mirrors.Any(m => m.Late) ? SavesTrouble.Refused : SavesTrouble.None;

    public bool? Kept { get; private set; }

    public event Action? Changed;

    public string? Models() => _models;

    public void SaveModels(string json) => _ = WriteModelsAsync(json);

    public async Task RetryAsync()
    {
        if (_modelsLate is { } models)
            await WriteModelsAsync(models);
        foreach (var mirror in _mirrors)
            await mirror.RetryAsync();
    }

    public async Task AskToKeepAsync()
    {
        _asked = true;
        Kept = await BrowserRecords.KeptAsync(ask: true);
        Changed?.Invoke();
    }

    private async Task WriteModelsAsync(string json)
    {
        _modelsLate = await _records.WriteAsync([new RecordChange(ModelsKey, json)]) ? null : json;
        Tell();
    }

    private void Tell()
    {
        if (Trouble == _told)
            return;
        _told = Trouble;
        BrowserRecords.HoldPage(_told == SavesTrouble.Refused);
        Changed?.Invoke();
    }

    /// <summary>The visitor's first change of the visit: there is something to keep.</summary>
    private void AskOnce(DocumentChange change)
    {
        if (_asked)
            return;
        _asked = true;
        if (Kept == false && !_records.Unreadable && BrowserRecords.TimeToAsk())
            _ = AskToKeepAsync();
    }

    /// <summary>Reads what is kept for the systems (before any request of the interface).</summary>
    public async Task LoadAsync(IEnumerable<string> systemIds)
    {
        _models = await _records.ReadAsync(ModelsKey, ModelsKey + "\0") is [var models] ? models.Value : null;
        foreach (var system in systemIds)
            foreach (var (prefix, older) in new[] { (Saves, OlderSaves), (Pictures, OlderPictures) })
            {
                var store = Store(prefix + system);
                var mirror = await DocumentMirror.OpenAsync(store, _records, prefix + system, older + system);
                mirror.LateChanged += Tell;
                store.Changed += AskOnce;
                _mirrors.Add(mirror);
            }
        Kept = await BrowserRecords.KeptAsync(ask: false);
        Tell();
    }

    public MemoryDocumentStore Open(string systemId) => Store(Saves + systemId);

    /// <summary>The portraits of a rule system.</summary>
    public MemoryDocumentStore OpenImages(string systemId) => Store(Pictures + systemId);

    private MemoryDocumentStore Store(string prefix) =>
        _stores.TryGetValue(prefix, out var store) ? store : _stores[prefix] = new MemoryDocumentStore("navigateur");
}
