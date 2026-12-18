using System.Text.Json;

namespace Rpg.AI.Configuration;

/// <summary>
/// The models Codex offers the signed-in player: Codex keeps the list it shows in its model picker in
/// <c>models_cache.json</c> of its folder (<c>CODEX_HOME</c>, else <c>~/.codex</c>). The plans change over time, so the list
/// is read there rather than written in Soroto. Empty when Codex is not installed or the file cannot be read.
/// </summary>
public static class CodexModels
{
    public static string CacheFile => Path.Combine(
        Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } home
            ? home
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"),
        "models_cache.json");

    /// <summary>The ids of the models shown in Codex's picker (<c>"visibility": "list"</c>), by Codex's priority.</summary>
    public static IReadOnlyList<string> Listed(string? cacheFile = null)
    {
        try
        {
            using var stream = File.OpenRead(cacheFile ?? CacheFile);
            using var document = JsonDocument.Parse(stream);
            if (!document.RootElement.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
                return [];
            return
            [
                .. models.EnumerateArray()
                    .Where(m => m.ValueKind == JsonValueKind.Object
                        && m.TryGetProperty("slug", out var slug) && slug.ValueKind == JsonValueKind.String
                        && (!m.TryGetProperty("visibility", out var visibility) || visibility.ValueKind != JsonValueKind.String || visibility.GetString() == "list"))
                    .OrderBy(m => m.TryGetProperty("priority", out var priority) && priority.TryGetInt32(out var p) ? p : int.MaxValue)
                    .Select(m => m.GetProperty("slug").GetString()!)
                    .Distinct(),
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }
}
