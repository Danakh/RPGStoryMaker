using Microsoft.JSInterop;
using Rpg.Game.Storage;

namespace Rpg.Web.Demo;

/// <summary>
/// The demo's documents kept in the browser's IndexedDB (<c>wwwroot/js/storage.js</c>, one entry per rule system): read once
/// before the interface starts (<see cref="LoadAsync"/>), written again after each change without waiting (the store in memory
/// is the one played). IndexedDB holds hundreds of megabytes where localStorage held about 5; the copy an older demo left in
/// localStorage is moved over on the first load. A refused storage only loses the copy, never the game being played.
/// </summary>
public sealed class BrowserStorage
{
    // "-3": IndexedDB; "-2": the localStorage copy of the earlier demo (games keeping their log as entries).
    private const string Prefix = "soroto-demo-3:";
    private const string LegacyPrefix = "soroto-demo-2:";
    private readonly Dictionary<string, string?> _loaded = [];
    private IJSRuntime? _js;

    /// <summary>The page's models (<see cref="Rpg.Hosting.PageModels"/>), read before the interface starts: API keys included, they never leave this browser.</summary>
    private const string ModelsKey = "soroto-models-1";
    private string? _models;

    public string? Models() => _models;

    public void SaveModels(string json)
    {
        if (_js is null)
            return;
        _ = _js.InvokeAsync<bool>("sorotoDemoStore.save", ModelsKey, json).AsTask()
            .ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>Reads the saved documents of the systems (before any request of the interface).</summary>
    public async Task LoadAsync(IJSRuntime js, IEnumerable<string> systemIds)
    {
        _js = js;
        try
        {
            _models = await js.InvokeAsync<string?>("sorotoDemoStore.load", ModelsKey, ModelsKey);
        }
        catch (JSException)
        {
            _models = null;
        }
        foreach (var system in systemIds)
            try
            {
                _loaded[system] = await js.InvokeAsync<string?>("sorotoDemoStore.load", Prefix + system, LegacyPrefix + system);
            }
            catch (JSException)
            {
                _loaded[system] = null;
            }
    }

    public MemoryDocumentStore Open(string systemId)
    {
        var store = new MemoryDocumentStore("navigateur");
        try
        {
            store.Import(_loaded.GetValueOrDefault(systemId));
        }
        catch (System.Text.Json.JsonException)
        {
            // A damaged copy: the demo starts empty rather than not at all.
        }
        var key = Prefix + systemId;
        store.Changed += () =>
        {
            if (_js is null)
                return;
            // Not awaited: the copy leaves while the game goes on; a refusal is answered false by the script.
            _ = _js.InvokeAsync<bool>("sorotoDemoStore.save", key, store.Export()).AsTask()
                .ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        };
        return store;
    }
}
