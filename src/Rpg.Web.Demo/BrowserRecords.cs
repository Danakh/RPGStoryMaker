using System.Runtime.InteropServices.JavaScript;
using Rpg.Game.Storage;

namespace Rpg.Web.Demo;

/// <summary>
/// The browser's IndexedDB as texts by key (<c>wwwroot/js/records.js</c>). The texts cross to the script as they are, without
/// the JSON of <c>IJSRuntime</c>: the state of a long game weighs a hundred kilobytes.
/// </summary>
internal sealed partial class BrowserRecords : IRecordStorage
{
    public async Task<IReadOnlyList<KeyValuePair<string, string>>> ReadAsync(string from, string to)
    {
        try
        {
            using var records = await Read(from, to);
            return [.. Keys(records).Zip(Values(records), KeyValuePair.Create)];
        }
        catch (JSException)
        {
            return [];
        }
    }

    public async Task<bool> WriteAsync(IReadOnlyList<RecordChange> changes)
    {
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

    [JSImport("globalThis.sorotoRecords.read")]
    private static partial Task<JSObject> Read(string from, string to);

    [JSImport("globalThis.sorotoRecords.keys")]
    private static partial string[] Keys(JSObject records);

    [JSImport("globalThis.sorotoRecords.values")]
    private static partial string[] Values(JSObject records);

    [JSImport("globalThis.sorotoRecords.write")]
    private static partial Task Write(string[] keys, string?[] values, string?[] to);
}
