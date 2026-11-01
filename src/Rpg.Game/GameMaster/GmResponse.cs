using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.Rules;

namespace Rpg.Game.GameMaster;

/// <summary>A parsed GM answer: narration for the player plus actions for the engine.</summary>
public sealed record GmResponse(string Narration, IReadOnlyList<GmAction> Actions)
{
    private static readonly JsonSerializerOptions WriteOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Normalized JSON document, as stored in the transcript and replayed to the model.</summary>
    public string ToJson()
    {
        var actions = new JsonArray(Actions.Select(a => JsonNode.Parse(a.Arguments.GetRawText())).ToArray());
        var root = new JsonObject { ["narration"] = Narration, ["actions"] = actions };
        return root.ToJsonString(WriteOptions);
    }

    /// <summary>
    /// Parses { "narration": "…", "actions": [ { "type": "…", … } ] }. Tolerates text or code fences around the object
    /// (models without structured output support often add them).
    /// </summary>
    public static bool TryParse(string content, out GmResponse response, out string error)
    {
        response = new GmResponse("", []);
        int start = content.IndexOf('{');
        int end = content.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            error = "no JSON object found";
            return false;
        }

        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(content[start..(end + 1)]);
            root = document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            error = $"invalid JSON: {ex.Message}";
            return false;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            error = "the answer must be a JSON object";
            return false;
        }
        if (!root.TryGetProperty("narration", out var narration) || narration.ValueKind != JsonValueKind.String)
        {
            error = "missing string property \"narration\"";
            return false;
        }

        var actions = new List<GmAction>();
        if (root.TryGetProperty("actions", out var array))
        {
            if (array.ValueKind != JsonValueKind.Array)
            {
                error = "\"actions\" must be an array";
                return false;
            }
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
                {
                    error = "every action must be an object with a string property \"type\"";
                    return false;
                }
                actions.Add(new GmAction(type.GetString()!, item));
            }
        }

        response = new GmResponse(narration.GetString()!.Trim(), actions);
        error = "";
        return true;
    }

    /// <summary>JSON schema of an answer with a narration only (the "actions" array must stay empty).</summary>
    public static LlmJsonSchema NarrationSchema { get; } = new("gm_narration", JsonSerializer.SerializeToElement(new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["narration"] = GmSchema.String(),
            ["actions"] = new JsonObject { ["type"] = "array", ["maxItems"] = 0 },
        },
        ["required"] = new JsonArray("narration", "actions"),
        ["additionalProperties"] = false,
    }));

    /// <summary>
    /// JSON schema of a GM answer for structured output: one object per action type (all parameters required,
    /// no extra properties), so that local servers can constrain generation with a grammar.
    /// </summary>
    public static LlmJsonSchema Schema(IEnumerable<GmActionDefinition> actions)
    {
        var variants = new JsonArray();
        foreach (var action in actions)
        {
            var properties = new JsonObject { ["type"] = GmSchema.Enum([action.Type]) };
            var required = new JsonArray("type");
            foreach (var parameter in action.Parameters)
            {
                properties[parameter.Name] = parameter.Schema.DeepClone();
                required.Add(parameter.Name);
            }
            variants.Add(new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = required,
                ["additionalProperties"] = false,
            });
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["narration"] = GmSchema.String(),
                ["actions"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["anyOf"] = variants } },
            },
            ["required"] = new JsonArray("narration", "actions"),
            ["additionalProperties"] = false,
        };
        return new LlmJsonSchema("gm_response", JsonSerializer.SerializeToElement(schema));
    }
}
