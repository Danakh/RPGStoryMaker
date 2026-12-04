using Microsoft.JSInterop;
using Rpg.Game.Storage;

namespace Rpg.Web.Demo;

/// <summary>
/// The demo's documents kept in the browser (localStorage, one entry per rule system): read when the system is first used,
/// written again after each change. A full or refused storage only loses the copy, never the game being played.
/// </summary>
public sealed class BrowserStorage
{
    // "-2": since games keep their log as entries (an older copy is left unread).
    private const string Prefix = "soroto-demo-2:";
    private IJSInProcessRuntime? _js;

    /// <summary>Called once the page's JavaScript runtime exists (before any request of the interface).</summary>
    public void Attach(IJSInProcessRuntime js) => _js = js;

    public MemoryDocumentStore Open(string systemId)
    {
        var store = new MemoryDocumentStore("navigateur");
        var key = Prefix + systemId;
        try
        {
            store.Import(_js?.Invoke<string?>("localStorage.getItem", key));
        }
        catch (JSException)
        {
            // No storage (private browsing): the games last as long as the page.
        }
        store.Changed += () =>
        {
            try
            {
                _js?.InvokeVoid("localStorage.setItem", key, store.Export());
            }
            catch (JSException)
            {
                // Quota exceeded: the copy is lost, the game goes on.
            }
        };
        return store;
    }
}
