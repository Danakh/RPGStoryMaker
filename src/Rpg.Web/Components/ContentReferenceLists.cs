using System.Text.Json.Nodes;
using Rpg.Contracts;

namespace Rpg.Web.Components;

/// <summary>
/// The lists the content editor offers for fields that name something by id (a place, an NPC, a scene, a world, a creature):
/// the content's own places, NPCs and scenes, read from the content being edited, then what the server gave
/// (<see cref="ContentReferencesDto"/>: worlds, the world's places and NPCs, the system's creatures). Rendered as
/// <c>&lt;datalist&gt;</c>s by the editor page: the field stays a free text, the list only suggests.
/// </summary>
public sealed class ContentReferenceLists
{
    /// <summary>Which list a field offers, by the field's name.</summary>
    private static readonly Dictionary<string, string> ListOfField = new()
    {
        ["parent"] = "places", ["to"] = "places", ["location"] = "places", ["place"] = "places", ["start"] = "places",
        ["npc"] = "npcs", ["creature"] = "creatures", ["scene"] = "scenes", ["world"] = "worlds",
    };

    public IReadOnlyDictionary<string, IReadOnlyList<ContentReferenceDto>> Lists { get; }

    private ContentReferenceLists(IReadOnlyDictionary<string, IReadOnlyList<ContentReferenceDto>> lists) => Lists = lists;

    /// <summary>The id of the datalist a field offers, or null when it names nothing or its list is empty.</summary>
    public string? ListFor(string? field) =>
        field is not null && ListOfField.TryGetValue(field, out var list) && Lists.TryGetValue(list, out var items) && items.Count > 0
            ? DataListId(list)
            : null;

    public static string DataListId(string list) => "content-ref-" + list;

    /// <param name="content">The content being edited.</param>
    /// <param name="server">What the server gave; null before it answered.</param>
    /// <param name="language">The content's language, for a name written in both.</param>
    public static ContentReferenceLists Of(JsonObject content, ContentReferencesDto? server, string language)
    {
        var own = (string key, string label) => Entries(content, key, label, language);
        return new ContentReferenceLists(new Dictionary<string, IReadOnlyList<ContentReferenceDto>>
        {
            ["places"] = Merge(own("locations", "name"), server?.Places),
            ["npcs"] = Merge(own("npcs", "name"), server?.Npcs),
            ["scenes"] = own("scenes", "title"),
            ["worlds"] = server?.Worlds ?? [],
            ["creatures"] = server?.Creatures ?? [],
        });
    }

    private static IReadOnlyList<ContentReferenceDto> Merge(IReadOnlyList<ContentReferenceDto> own, IReadOnlyList<ContentReferenceDto>? server) =>
        server is null ? own : [.. own, .. server.Where(s => own.All(o => o.Id != s.Id))];

    /// <summary>The objects of the content's list <paramref name="key"/> that have an id, labeled by <paramref name="label"/>.</summary>
    private static IReadOnlyList<ContentReferenceDto> Entries(JsonObject content, string key, string label, string language) =>
        content[key] is JsonArray items
            ? [.. items.OfType<JsonObject>()
                .Where(o => o["id"] is JsonValue id && id.ToString().Length > 0)
                .Select(o => new ContentReferenceDto(o["id"]!.ToString(), Text(o[label], language) ?? o["id"]!.ToString()))]
            : [];

    /// <summary>A plain text, or the language's part of a text written in both.</summary>
    private static string? Text(JsonNode? node, string language) => node switch
    {
        JsonValue value => value.ToString(),
        JsonObject both => (both[language] ?? both["en"] ?? both["fr"])?.ToString(),
        _ => null,
    };
}
