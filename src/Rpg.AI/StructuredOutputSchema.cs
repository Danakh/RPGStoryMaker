using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rpg.AI;

/// <summary>
/// A JSON schema as the strict structured outputs of hosted APIs accept it (Anthropic's <c>output_config.format</c>, Codex's
/// <c>--output-schema</c>): without the keywords they reject, every object closed.
/// </summary>
public static class StructuredOutputSchema
{
    /// <summary>Keywords the structured outputs reject (numbers, string and array constraints), removed from the schema.</summary>
    private static readonly HashSet<string> UnsupportedKeywords =
        ["minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf", "minLength", "maxLength", "pattern", "minItems", "maxItems", "uniqueItems", "default"];

    /// <summary>
    /// The schema as structured outputs accept it (<see cref="Sanitize"/>, every object closed with
    /// "additionalProperties": false), or null when it has a free-form object (e.g. a planned roll): the request is then
    /// sent without a schema, and the engine checks the answer as for any server.
    /// </summary>
    public static JsonObject? Constrainable(JsonElement schema)
    {
        var node = Sanitize(JsonNode.Parse(schema.GetRawText())!) as JsonObject;
        return node is not null && Close(node) ? node : null;
    }

    private static bool Close(JsonNode? node, bool fieldNames = false)
    {
        switch (node)
        {
            case JsonObject obj when fieldNames:
                return obj.All(p => Close(p.Value));
            case JsonObject obj:
                var types = obj["type"] switch
                {
                    JsonValue value => [value.GetValue<string>()],
                    JsonArray array => array.Select(t => t!.GetValue<string>()).ToList(),
                    _ => new List<string>(),
                };
                if (types.Contains("object"))
                {
                    if (obj["properties"] is not JsonObject)
                        return false;
                    obj["additionalProperties"] = false;
                }
                return obj.All(p => p.Key == "additionalProperties" || Close(p.Value, fieldNames: p.Key == "properties"));
            case JsonArray array:
                return array.All(item => Close(item));
            default:
                return true;
        }
    }

    /// <summary>The schema without the keywords structured outputs reject, at every level.</summary>
    /// <param name="fieldNames">The object is a "properties" map: its keys are field names, not keywords.</param>
    public static JsonNode Sanitize(JsonNode node, bool fieldNames = false)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(p => p.Key).ToList())
                {
                    if (!fieldNames && UnsupportedKeywords.Contains(key))
                        obj.Remove(key);
                    else if (obj[key] is { } child)
                        Sanitize(child, fieldNames: !fieldNames && key == "properties");
                }
                break;
            case JsonArray array:
                foreach (var item in array.OfType<JsonNode>())
                    Sanitize(item);
                break;
        }
        return node;
    }
}
