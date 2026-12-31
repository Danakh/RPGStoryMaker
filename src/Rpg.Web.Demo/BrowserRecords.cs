using System.Runtime.InteropServices.JavaScript;
using Rpg.Game.Storage;

namespace Rpg.Web.Demo;

/// <summary>
/// The browser's IndexedDB as texts by key (<c>wwwroot/js/records.js</c>). The texts cross to the script as they are, without
/// the JSON of <c>IJSRuntime</c>: the state of a long game weighs a hundred kilobytes.
/// </summary>
internal sealed partial class BrowserRecords : IRecordStorage
{
    /// <summary>
    /// A read was refused: the page does not know what is kept. Nothing is written any more, a new game could take the place
    /// of one it does not see; the page is to be loaded again.
    /// </summary>
    public bool Unreadable { get; private set; }

    public async Task<IReadOnlyList<KeyValuePair<string, string>>> ReadAsync(string from, string to)
    {
        try
        {
            using var records = await Read(from, to);
            return [.. Keys(records).Zip(Values(records), KeyValuePair.Create)];
        }
        catch (JSException)
        {
            Unreadable = true;
            return [];
        }
    }

    public async Task<bool> WriteAsync(IReadOnlyList<RecordChange> changes)
    {
        if (Unreadable)
            return false;
        try
        {
            await Write([.. changes.Select(c => c.Key)], [.. changes.Select(c => c.Value)], [.. changes.Select(c => c.To)]);
            return true;
        }
        catch (JSException)
        {
            return false;
        }
    }

    /// <summary>Whether the browser promised to keep what the page stores (null: it cannot say), <paramref name="ask"/>ing it to first.</summary>
    public static async Task<bool?> KeptAsync(bool ask)
    {
        try
        {
            return await Kept(ask) switch { 1 => true, 0 => false, _ => null };
        }
        catch (JSException)
        {
            return null;
        }
    }

    /// <summary>Whether to ask the browser without being told to: once a week at most, some of them ask the player.</summary>
    [JSImport("globalThis.sorotoRecords.timeToAsk")]
    public static partial bool TimeToAsk();

    /// <summary>Has the browser warn the player who leaves the page.</summary>
    [JSImport("globalThis.sorotoRecords.holdPage")]
    public static partial void HoldPage(bool hold);

    [JSImport("globalThis.sorotoRecords.kept")]
    private static partial Task<int> Kept(bool ask);

    [JSImport("globalThis.sorotoRecords.read")]
    private static partial Task<JSObject> Read(string from, string to);

    [JSImport("globalThis.sorotoRecords.keys")]
    private static partial string[] Keys(JSObject records);

    [JSImport("globalThis.sorotoRecords.values")]
    private static partial string[] Values(JSObject records);

    [JSImport("globalThis.sorotoRecords.write")]
    private static partial Task Write(string[] keys, string?[] values, string?[] to);
}
