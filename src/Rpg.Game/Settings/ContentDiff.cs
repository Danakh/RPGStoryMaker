using System.Text.Json.Nodes;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>
/// What changed between two versions of a world, campaign or adventure (as JSON), for the player to check a revision
/// written by a chatbot before saving it: per list of entities with an id (places, NPCs, scenes…) the ids added,
/// changed and removed; per list of texts (facts) the count added and removed; the other fields changed.
/// </summary>
public static class ContentDiff
{
    private static readonly Dictionary<string, LocalizedText> Names = new(StringComparer.Ordinal)
    {
        ["locations"] = new("lieux", "places"),
        ["factions"] = new("factions", "factions"),
        ["npcs"] = new("PNJ", "NPCs"),
        ["events"] = new("événements", "events"),
        ["standings"] = new("notoriétés", "standings"),
        ["goals"] = new("buts", "goals"),
        ["facts"] = new("faits", "facts"),
        ["scenes"] = new("scènes", "scenes"),
        ["adventures"] = new("aventures", "adventures"),
    };

    public static IReadOnlyList<LocalizedText> Compare(JsonNode before, JsonNode after)
    {
        var lines = new List<LocalizedText>();
        var fields = new List<string>();
        var old = before.AsObject();
        var now = after.AsObject();
        foreach (var key in old.Select(p => p.Key).Union(now.Select(p => p.Key)))
        {
            var a = old[key];
            var b = now[key];
            if (JsonNode.DeepEquals(a, b))
                continue;
            var name = Names.TryGetValue(key, out var known) ? known : LocalizedText.Invariant(key);
            if (IsEntityList(a) || IsEntityList(b))
                lines.Add(Entities(name, a as JsonArray ?? [], b as JsonArray ?? []));
            else if (key != "adventures" && (a is JsonArray || b is JsonArray))
            {
                var oldItems = (a as JsonArray ?? []).Select(n => n?.ToJsonString()).ToList();
                var newItems = (b as JsonArray ?? []).Select(n => n?.ToJsonString()).ToList();
                var added = newItems.Count(n => !oldItems.Contains(n));
                var removed = oldItems.Count(n => !newItems.Contains(n));
                lines.Add(LocalizedText.Create(l => name[l] + l.Pick(" : ", ": ") + string.Join(", ", new[]
                {
                    added > 0 ? l.Pick($"{added} ajouté(s)", $"{added} added") : null,
                    removed > 0 ? l.Pick($"{removed} supprimé(s)", $"{removed} removed") : null,
                    added == 0 && removed == 0 ? l.Pick("ordre changé", "order changed") : null,
                }.OfType<string>())));
            }
            else
                fields.Add(key);
        }
        if (fields.Count > 0)
            lines.Insert(0, LocalizedText.Create(l => l.Pick("Champs modifiés : ", "Fields changed: ") + string.Join(", ", fields)));
        return lines;
    }

    private static bool IsEntityList(JsonNode? node) =>
        node is JsonArray { Count: > 0 } array && array.All(i => i is JsonObject o && o["id"] is JsonValue);

    private static LocalizedText Entities(LocalizedText name, JsonArray before, JsonArray after)
    {
        static Dictionary<string, JsonNode> ById(JsonArray items) =>
            items.OfType<JsonObject>().Where(o => o["id"] is JsonValue).GroupBy(o => o["id"]!.ToString()).ToDictionary(g => g.Key, g => (JsonNode)g.First());
        var old = ById(before);
        var now = ById(after);
        var added = now.Keys.Where(k => !old.ContainsKey(k)).ToList();
        var removed = old.Keys.Where(k => !now.ContainsKey(k)).ToList();
        var changed = now.Keys.Where(k => old.TryGetValue(k, out var o) && !JsonNode.DeepEquals(o, now[k])).ToList();
        return LocalizedText.Create(l => name[l] + l.Pick(" : ", ": ") + string.Join(l.Pick(" ; ", "; "), new[]
        {
            added.Count > 0 ? l.Pick($"{added.Count} ajouté(s) ({string.Join(", ", added)})", $"{added.Count} added ({string.Join(", ", added)})") : null,
            changed.Count > 0 ? l.Pick($"{changed.Count} modifié(s) ({string.Join(", ", changed)})", $"{changed.Count} changed ({string.Join(", ", changed)})") : null,
            removed.Count > 0 ? l.Pick($"⚠ {removed.Count} supprimé(s) ({string.Join(", ", removed)})", $"⚠ {removed.Count} removed ({string.Join(", ", removed)})") : null,
            added.Count + changed.Count + removed.Count == 0 ? l.Pick("ordre changé", "order changed") : null,
        }.OfType<string>()));
    }
}
