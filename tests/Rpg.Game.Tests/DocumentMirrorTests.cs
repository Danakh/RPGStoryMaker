using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The copy of a store in memory, record by record: what the page keeps in the browser's storage.</summary>
public sealed class DocumentMirrorTests
{
    /// <summary>A storage that answers later, as IndexedDB does; it may refuse to write.</summary>
    private sealed class Records : IRecordStorage
    {
        public SortedDictionary<string, string> Content { get; } = new(StringComparer.Ordinal);
        public List<IReadOnlyList<RecordChange>> Writes { get; } = [];
        public bool Refuses { get; set; }

        public async Task<IReadOnlyList<KeyValuePair<string, string>>> ReadAsync(string from, string to)
        {
            await Task.Yield();
            return [.. Content.Where(r => Between(r.Key, from, to))];
        }

        public async Task<bool> WriteAsync(IReadOnlyList<RecordChange> changes)
        {
            await Task.Yield();
            if (Refuses)
                return false;
            Writes.Add(changes);
            foreach (var change in changes)
                if (change.Value is not null)
                    Content[change.Key] = change.Value;
                else
                    foreach (var key in Content.Keys.Where(k => Between(k, change.Key, change.To!)).ToList())
                        Content.Remove(key);
            return true;
        }

        private static bool Between(string key, string from, string to) =>
            string.CompareOrdinal(key, from) >= 0 && string.CompareOrdinal(key, to) < 0;
    }

    /// <summary>Runs a test on a single thread, as the page does: what follows an await waits until the code that is running gives way.</summary>
    private sealed class OneThread : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

        public override void Post(SendOrPostCallback callback, object? state) => _queue.Add((callback, state));

        public static void Run(Func<Task> test)
        {
            var (former, context) = (Current, new OneThread());
            SetSynchronizationContext(context);
            try
            {
                var running = test();
                while (!running.IsCompleted)
                {
                    Assert.True(context._queue.TryTake(out var next, TimeSpan.FromSeconds(30)));
                    next.Callback(next.State);
                }
                running.GetAwaiter().GetResult();
            }
            finally
            {
                SetSynchronizationContext(former);
            }
        }
    }

    private const string Prefix = "page:srd", Older = "older:srd";

    private readonly Records _records = new();
    private readonly MemoryDocumentStore _store = new();

    private Task<DocumentMirror> Open(MemoryDocumentStore store) => DocumentMirror.OpenAsync(store, _records, Prefix, Older);

    /// <summary>Everything a store holds, sorted.</summary>
    private static string Content(MemoryDocumentStore store) =>
        string.Join("\n", JsonNode.Parse(store.Export())!.AsArray().Select(d => d!.ToJsonString()).Order(StringComparer.Ordinal));

    /// <summary>What a page opened now would find.</summary>
    private async Task<string> Reopened()
    {
        var store = new MemoryDocumentStore();
        await (await Open(store)).WrittenAsync();
        return Content(store);
    }

    [Fact]
    public async Task TheCopy_FollowsTheStore()
    {
        var mirror = await Open(_store);
        _store.Write(Collections.Games, "a", "{\"x\":1}", "{\"title\":\"A\"}", 0, ["1", "2", "3"]);
        // Ids that begin alike are not mixed up.
        _store.Write(Collections.Games, "a-2", "{}", null, 0, ["autre"]);
        _store.Write(Collections.Games, "a.2", "{}", null, 0, ["encore"]);
        _store.Write(Collections.Characters, "a", "{\"name\":\"Élodie\"}");
        await mirror.WrittenAsync();
        Assert.Equal(Content(_store), await Reopened());

        _store.Write(Collections.Games, "a", "{\"x\":2}", "{\"title\":\"A\"}", 1, ["4"]);
        _store.Write(Collections.Characters, "a", "{}", "{}");
        _store.Delete(Collections.Games, "a.2");
        await mirror.WrittenAsync();
        Assert.Equal(Content(_store), await Reopened());

        _store.Delete(Collections.Games, "a");
        _store.Delete(Collections.Characters, "a");
        await mirror.WrittenAsync();
        Assert.Equal(Content(_store), await Reopened());
        Assert.Equal(2, _records.Content.Count);

        // Deleted then written again in one go: nothing of the first one is left.
        _store.Delete(Collections.Games, "a-2");
        _store.Write(Collections.Games, "a-2", "{}");
        await mirror.WrittenAsync();
        Assert.Equal(Content(_store), await Reopened());
        Assert.Single(_records.Content);
    }

    /// <summary>A turn writes the game's state, its new entries and the undo point, in one go; nothing of the rest of the game nor of the other games.</summary>
    [Fact]
    public void ATurn_WritesTheTurnOnly() => OneThread.Run(async () =>
    {
        var rules = new FakeRules();
        var games = new GameRepository(_store);
        var mirror = await Open(_store);
        foreach (var id in new[] { "other", "test" })
            games.Save(GameSession.Create(id, id, rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7));
        await mirror.WrittenAsync();

        for (int turn = 1; turn <= 3; turn++)
        {
            _records.Writes.Clear();
            var session = games.Find("test");
            int entries = _store.CountEntries(Collections.Games, "test");
            var before = games.Checkpoint(session);
            await new GameEngine(session, rules, new ScriptedProvider(["{\"narration\": \"Rien.\", \"actions\": []}"])).PlayAsync("J'attends.");
            games.Save(session, before);
            await mirror.WrittenAsync();

            var written = Assert.Single(_records.Writes).Where(c => c.Value is not null).Select(c => c.Key).ToList();
            Assert.Equal([$"{Prefix}:games:test:", .. Enumerable.Range(entries, _store.CountEntries(Collections.Games, "test") - entries).Select(i => $"{Prefix}:games:test:{i:D8}"),
                $"{Prefix}:{Collections.Undo}:{Assert.Single(_store.List(Collections.Undo), d => d.Id.StartsWith($"test.{turn:D6}.")).Id}:"], written);
        }
        Assert.Equal(Content(_store), await Reopened());
    });

    [Fact]
    public async Task ARefusedWrite_IsMadeWithTheNextOne()
    {
        var mirror = await Open(_store);
        _store.Write(Collections.Games, "a", "{}", null, 0, ["1", "2"]);
        await mirror.WrittenAsync();
        _records.Refuses = true;
        _store.Write(Collections.Games, "a", "{\"x\":1}", null, 1, ["3"]);
        await mirror.WrittenAsync();
        _store.Write(Collections.Games, "a", "{\"x\":2}", null, 2, ["4"]);
        _store.Write(Collections.Games, "b", "{}");
        await mirror.WrittenAsync();
        Assert.NotEqual(Content(_store), await Reopened());

        _records.Refuses = false;
        _store.Write(Collections.Characters, "c", "{}");
        await mirror.WrittenAsync();
        Assert.Equal(Content(_store), await Reopened());
    }

    /// <summary>The player is told once that their changes are not kept, and once that they are again; without waiting for another change if they ask.</summary>
    [Fact]
    public async Task ACopyThatIsLate_IsTold_AndCanBeAskedForAgain()
    {
        var mirror = await Open(_store);
        var told = new List<bool>();
        mirror.LateChanged += () => told.Add(mirror.Late);
        _store.Write(Collections.Games, "a", "{}");
        await mirror.WrittenAsync();
        Assert.False(mirror.Late);

        _records.Refuses = true;
        _store.Write(Collections.Games, "a", "{\"x\":1}");
        await mirror.WrittenAsync();
        _store.Write(Collections.Games, "a", "{\"x\":2}");
        await mirror.WrittenAsync();
        await mirror.RetryAsync();
        Assert.True(mirror.Late);
        Assert.Equal([true], told);

        _records.Refuses = false;
        await mirror.RetryAsync();
        Assert.False(mirror.Late);
        Assert.Equal([true, false], told);
        Assert.Equal(Content(_store), await Reopened());

        // Nothing left to write: nothing is written.
        _records.Writes.Clear();
        await mirror.RetryAsync();
        Assert.Empty(_records.Writes);
    }

    /// <summary>Earlier versions kept the whole store as one text: it is there until its documents are all written.</summary>
    [Fact]
    public async Task AnOlderCopy_IsTakenOver()
    {
        var older = new MemoryDocumentStore();
        older.Write(Collections.Games, "a", "{\"x\":1}", "{}", 0, ["1", "2"]);
        older.Write(Collections.Characters, "c", "{}");
        var export = older.Export();
        _records.Content[Older] = export;
        _records.Refuses = true;
        await (await Open(_store)).WrittenAsync();
        Assert.Equal(Content(older), Content(_store));
        Assert.Equal(export, Assert.Single(_records.Content).Value);

        _records.Refuses = false;
        Assert.Equal(Content(older), await Reopened());
        Assert.DoesNotContain(Older, _records.Content.Keys);
        Assert.Single(_records.Writes);
        Assert.Equal(Content(older), await Reopened());

        // An older version of the page opened since (one the browser had kept) began a copy of its own: the latest of each document is kept.
        var before = new MemoryDocumentStore();
        before.Import(export);
        before.Write(Collections.Games, "a", "{\"x\":2}", null, 1, ["3"]);
        before.Write(Collections.Games, "b", "{}");
        _records.Content[Older] = before.Export();
        var store = new MemoryDocumentStore();
        var mirror = await Open(store);
        await mirror.WrittenAsync();
        Assert.Equal(Content(before), Content(store));
        store.Write(Collections.Games, "a", "{\"x\":3}");
        await mirror.WrittenAsync();
        _records.Content[Older] = before.Export();
        Assert.Equal(Content(store), await Reopened());
    }

    [Fact]
    public async Task ADamagedRecord_IsSkipped()
    {
        var mirror = await Open(_store);
        _store.Write(Collections.Games, "a", "{}", null, 0, ["1"]);
        _store.Write(Collections.Games, "b", "{}", null, 0, ["2"]);
        await mirror.WrittenAsync();
        _records.Content[$"{Prefix}:games:a:"] = "{\"Json\":";
        _records.Content[Older] = "not json";

        var store = new MemoryDocumentStore();
        await Open(store);

        Assert.Equal("b", Assert.Single(store.List(Collections.Games)).Id);
        Assert.Equal(["2"], store.ReadEntries(Collections.Games, "b"));
    }
}
