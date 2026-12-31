using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rpg.Game.Storage;

/// <summary>Texts kept by key in a storage that answers later (the browser's IndexedDB): where a <see cref="DocumentMirror"/> copies documents.</summary>
public interface IRecordStorage
{
    /// <summary>The records from the key <paramref name="from"/> to the key <paramref name="to"/> (left out), in the ordinal order of their keys; empty when the storage is refused.</summary>
    Task<IReadOnlyList<KeyValuePair<string, string>>> ReadAsync(string from, string to);

    /// <summary>Makes the changes in their order, all of them or none: false when the storage refused them.</summary>
    Task<bool> WriteAsync(IReadOnlyList<RecordChange> changes);
}

/// <summary>A change to a <see cref="IRecordStorage"/>: <paramref name="Value"/> put under <paramref name="Key"/>; null: the records from <paramref name="Key"/> to <paramref name="To"/> (left out) deleted.</summary>
public sealed record RecordChange(string Key, string? Value, string? To = null);

/// <summary>
/// Keeps a copy of a <see cref="MemoryDocumentStore"/> in a <see cref="IRecordStorage"/>: the store is filled from it once, then
/// every change is copied without waiting — the store in memory is the one used. A document is one record and each of its
/// entries another, so a turn of a game writes that turn only, whatever the game weighs and whatever else is kept. What changes
/// in one go (a game and its undo point) is written in one go. Refused changes are written with the next ones, or by
/// <see cref="RetryAsync"/>: the copy is <see cref="Late"/>, the game goes on.
/// </summary>
public sealed class DocumentMirror
{
    private static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly MemoryDocumentStore _store;
    private readonly IRecordStorage _records;
    private readonly string _prefix;
    private readonly Lock _gate = new();
    /// <summary>The documents to write, each with the first of its entries to write.</summary>
    private Dictionary<(string Collection, string Id), int> _changes = [];
    /// <summary>The key of an older copy, deleted by the write that replaces it.</summary>
    private string? _replaced;
    private Task? _writing;

    private DocumentMirror(MemoryDocumentStore store, IRecordStorage records, string prefix)
    {
        _store = store;
        _records = records;
        _prefix = prefix;
    }

    /// <summary>Fills <paramref name="store"/> with its copy, then keeps the copy up to date.</summary>
    /// <param name="prefix">Starts the keys of this store's records.</param>
    /// <param name="olderKey">Where earlier versions kept the whole store as one text (<see cref="MemoryDocumentStore.Export"/>):
    /// its documents are taken over, the text being deleted once they are all written.</param>
    public static async Task<DocumentMirror> OpenAsync(MemoryDocumentStore store, IRecordStorage records, string prefix, string? olderKey = null)
    {
        var mirror = new DocumentMirror(store, records, prefix);
        store.Restore(Documents(await records.ReadAsync($"{prefix}:", $"{prefix};"), prefix));
        store.Changed += mirror.Copy;
        if (olderKey is not null && await records.ReadAsync(olderKey, olderKey + "\0") is [var older])
            mirror.TakeOver(olderKey, older.Value);
        return mirror;
    }

    /// <summary>The storage refused the last write: what changed since is in memory only.</summary>
    public bool Late { get; private set; }

    /// <summary><see cref="Late"/> has another value.</summary>
    public event Action? LateChanged;

    /// <summary>Asks again for the changes refused; ends as <see cref="WrittenAsync"/>.</summary>
    public Task RetryAsync()
    {
        lock (_gate)
        {
            if (_changes.Count > 0 || _replaced is not null)
                _writing ??= WriteAsync();
            return _writing ?? Task.CompletedTask;
        }
    }

    /// <summary>Ends when the changes made so far are copied, or refused.</summary>
    public Task WrittenAsync()
    {
        lock (_gate)
            return _writing ?? Task.CompletedTask;
    }

    // A document's key ends with a colon, its entries' keys go on with their number. No id has a colon (DocumentIds), and
    // ';' comes right after ':': from a document's key to its end there is the document and its entries, nothing else.
    private string KeyOf(string collection, string id) => $"{_prefix}:{collection}:{id}:";

    private static string EntryKey(string document, int index) => document + index.ToString("D8", CultureInfo.InvariantCulture);

    private static string EndOf(string document) => document[..^1] + ";";

    private static IEnumerable<StoredDocument> Documents(IReadOnlyList<KeyValuePair<string, string>> records, string prefix)
    {
        StoredDocument? current = null;
        foreach (var (key, value) in records)
        {
            if (key[(prefix.Length + 1)..].Split(':') is not [var collection, var id, var entry])
                continue;
            if (entry.Length > 0)
            {
                if (current is not null && (current.Collection, current.Id) == (collection, id))
                    current.Entries!.Add(value);
                continue;
            }
            if (current is not null)
                yield return current;
            try
            {
                current = JsonSerializer.Deserialize<StoredDocument>(value, Json) is { } read ? read with { Collection = collection, Id = id, Entries = [] } : null;
            }
            catch (JsonException)
            {
                // Damaged: the others are read.
                current = null;
            }
        }
        if (current is not null)
            yield return current;
    }

    private void TakeOver(string olderKey, string export)
    {
        // Both are there when an older version of the page was opened since: the latest of each document is kept.
        List<StoredDocument> taken = [.. MemoryDocumentStore.Parse(export)
            .Where(d => _store.Find(d.Collection, d.Id) is not { } known || known.Updated < d.Updated)];
        _store.Restore(taken);
        lock (_gate)
        {
            _replaced = olderKey;
            foreach (var document in taken)
                _changes[(document.Collection, document.Id)] = 0;
            _writing ??= WriteAsync();
        }
    }

    private void Copy(DocumentChange change)
    {
        lock (_gate)
        {
            Keep((change.Collection, change.Id), change.FirstEntry);
            _writing ??= WriteAsync();
        }
    }

    private void Keep((string Collection, string Id) document, int firstEntry) =>
        _changes[document] = _changes.TryGetValue(document, out int known) ? Math.Min(known, firstEntry) : firstEntry;

    private async Task WriteAsync()
    {
        // What the same go still changes (the undo point of a turn just saved) is written with the first change.
        await Task.Yield();
        while (true)
        {
            Dictionary<(string Collection, string Id), int> changes;
            string? replaced;
            lock (_gate)
            {
                (changes, _changes, replaced) = (_changes, [], _replaced);
                if (changes.Count == 0 && replaced is null)
                {
                    _writing = null;
                    return;
                }
            }
            List<RecordChange> records = [.. changes.SelectMany(c => Records(c.Key.Collection, c.Key.Id, c.Value))];
            if (replaced is not null)
                records.Add(new RecordChange(replaced, null, replaced + "\0"));
            bool written = await _records.WriteAsync(records);
            bool told;
            lock (_gate)
            {
                told = Late == written;
                Late = !written;
                if (written)
                    _replaced = null;
                else
                {
                    foreach (var (document, firstEntry) in changes)
                        Keep(document, firstEntry);
                    _writing = null;
                }
            }
            if (told)
                LateChanged?.Invoke();
            if (!written)
                return;
        }
    }

    private IEnumerable<RecordChange> Records(string collection, string id, int firstEntry)
    {
        var key = KeyOf(collection, id);
        if (_store.Find(collection, id) is not { } document)
        {
            yield return new RecordChange(key, null, EndOf(key));
            yield break;
        }
        yield return new RecordChange(key, JsonSerializer.Serialize(document with { Entries = null }, Json));
        yield return new RecordChange(EntryKey(key, firstEntry), null, EndOf(key));
        for (int i = firstEntry; i < document.Entries!.Count; i++)
            yield return new RecordChange(EntryKey(key, i), document.Entries[i]);
    }
}
