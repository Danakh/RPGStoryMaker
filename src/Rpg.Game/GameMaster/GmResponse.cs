using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>A parsed GM answer: narration for the player plus actions for the engine.</summary>
/// <param name="Scene">During a written adventure: the scene the character is in at the end of the narration (title).</param>
/// <param name="Check">During a written adventure: the planned check the player attempts (its action), or the "none" label.</param>
/// <param name="Fight">During a written adventure: the planned fight that breaks out (its description), or the "none" label.</param>
/// <param name="Decisions">Values of the rule system's decision fields (<see cref="GmDecision"/>), by field name.</param>
/// <param name="Intents">What the player attempts in their last message, one short item each, in order (null when absent).</param>
/// <param name="Remaining">The intents this answer leaves for later (after a roll, a fight, a scene change…); null when absent.</param>
/// <param name="Suggestions">Short actions the player could take next, offered as shortcuts (null when absent).</param>
/// <param name="Roll">Whether the answer asks for dice or starts a fight (one of <see cref="RollChoices"/>), decided before the
/// narration so that the engine knows a roll is coming before the narration is generated (null when absent).</param>
/// <param name="Rewards">During a written adventure: the planned rewards of the scene the character earned in this answer (their
/// labels, see <see cref="Adventures.AdventureReward"/>); null when absent.</param>
/// <param name="Opening">The opening answer's fields (<see cref="OpeningConditions"/>: the moment the opening starts at…), by
/// field name; null when absent.</param>
public sealed record GmResponse(string Narration, IReadOnlyList<GmAction> Actions, string? Scene = null, string? Check = null, string? Fight = null,
    IReadOnlyDictionary<string, string>? Decisions = null, IReadOnlyList<string>? Intents = null, IReadOnlyList<string>? Remaining = null,
    IReadOnlyList<string>? Suggestions = null, string? Roll = null, IReadOnlyList<string>? Rewards = null,
    IReadOnlyDictionary<string, string>? Opening = null)
{
    /// <summary>The dice lines the model wrote into its narration, taken out of it (<see cref="DiceLines"/>); null when there were none.</summary>
    public string? DiceWritten { get; init; }

    /// <summary>
    /// The answer to a journey asked from the map (<see cref="GameEngine.TravelAsync"/>): one of <see cref="JourneyChoices"/>, null
    /// when absent. Read by the engine only: not kept in the transcript, whose next answers do not have this field.
    /// </summary>
    public string? Journey { get; init; }

    /// <summary>Values of the "journey" field: the character sets out, or something holds them back.</summary>
    public static IReadOnlyList<string> JourneyChoices(Language l) => [l.Pick("en route", "sets out"), l.Pick("retenu", "held back")];

    /// <summary>The answer says that something holds the character back from the journey asked.</summary>
    public bool HeldBack(Language l) => Journey is { } journey && World.WorldState.SameName(journey, JourneyChoices(l)[1]);

    /// <summary>
    /// Values of the "roll" field: none (the same label as a planned check's "none"), a dice roll, a fight. Generic on
    /// purpose: the engine only needs to know that dice will speak before the outcome.
    /// </summary>
    public static IReadOnlyList<string> RollChoices(Language l) =>
        [AdventureActions.NoCheck[l], l.Pick("jet de dés", "dice roll"), l.Pick("combat", "fight")];

    /// <summary>
    /// Whether a field placed before the narration (<c>check</c>, <c>fight</c>, <c>roll</c>) with this value announces dice
    /// or a fight: the narration of such an answer is dropped before the dice, so it is not streamed to the player.
    /// </summary>
    public static bool AnnouncesDice(string name, string value, Language l) =>
        name is "check" or "fight" or "roll" && value.Trim().Length > 0 && !World.WorldState.SameName(value, AdventureActions.NoCheck[l]);

    /// <summary>Properties of the answer handled by the engine itself: a system's decision field cannot use these names.</summary>
    public static IReadOnlySet<string> ReservedNames { get; } = new HashSet<string>(
        ["intents", "journey", "scene", "check", "fight", "roll", "narration", "actions", "rewards", "remaining", "suggestions", .. OpeningConditions.Fields],
        StringComparer.Ordinal);

    /// <summary>The value of the decision field <paramref name="name"/>, or null.</summary>
    public string? Decision(string name) => Decisions is not null && Decisions.TryGetValue(name, out var value) ? value : null;

    private static readonly JsonSerializerOptions WriteOptions = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Normalized JSON document, as stored in the transcript and replayed to the model.</summary>
    public string ToJson()
    {
        var actions = new JsonArray(Actions.Select(a => JsonNode.Parse(a.Arguments.GetRawText())).ToArray());
        var root = new JsonObject();
        if (Intents is not null)
            root["intents"] = new JsonArray(Intents.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());
        foreach (var (name, value) in Opening ?? new Dictionary<string, string>())
            root[name] = value;
        if (Scene is not null)
            root["scene"] = Scene;
        if (Check is not null)
            root["check"] = Check;
        if (Fight is not null)
            root["fight"] = Fight;
        if (Roll is not null)
            root["roll"] = Roll;
        root["narration"] = Narration;
        root["actions"] = actions;
        if (Rewards is not null)
            root["rewards"] = new JsonArray(Rewards.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());
        if (Remaining is not null)
            root["remaining"] = new JsonArray(Remaining.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());
        if (Suggestions is not null)
            root["suggestions"] = new JsonArray(Suggestions.Select(i => (JsonNode)JsonValue.Create(i)!).ToArray());
        foreach (var (name, value) in Decisions ?? new Dictionary<string, string>())
            root[name] = value;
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

        var scene = root.TryGetProperty("scene", out var sceneElement) && sceneElement.ValueKind == JsonValueKind.String
            ? sceneElement.GetString()
            : null;
        var check = root.TryGetProperty("check", out var checkElement) && checkElement.ValueKind == JsonValueKind.String
            ? checkElement.GetString()
            : null;
        var fight = root.TryGetProperty("fight", out var fightElement) && fightElement.ValueKind == JsonValueKind.String
            ? fightElement.GetString()
            : null;
        var roll = root.TryGetProperty("roll", out var rollElement) && rollElement.ValueKind == JsonValueKind.String
            ? rollElement.GetString()
            : null;
        // Any other string property: a decision field of the rule system.
        var decisions = root.EnumerateObject()
            .Where(p => !ReservedNames.Contains(p.Name) && p.Value.ValueKind == JsonValueKind.String)
            .ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.Ordinal);
        var opening = OpeningConditions.Fields
            .Where(name => root.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String)
            .ToDictionary(name => name, name => root.GetProperty(name).GetString()!, StringComparer.Ordinal);
        var text = narration.GetString()!.Trim();
        response = new GmResponse(text is ['{', .., '}'] ? text : Unescaped(text).Trim(), actions, scene, check, fight, decisions.Count > 0 ? decisions : null,
            Strings(root, "intents"), Strings(root, "remaining"), Strings(root, "suggestions"), roll, Strings(root, "rewards"),
            opening.Count > 0 ? opening : null)
        {
            Journey = root.TryGetProperty("journey", out var journey) && journey.ValueKind == JsonValueKind.String ? journey.GetString() : null,
        };
        // Some models (Claude Haiku, asked for a narration only) write a whole answer of the usual format as the narration:
        // that inner answer is the real one (its actions, if any, else the outer ones).
        // (Checked before reading back a narration escaped twice: the inner answer's own escapes are JSON.)
        if (response.Narration is ['{', .., '}'])
            response = TryParse(response.Narration, out var inner, out _)
                ? inner.Actions.Count > 0 || actions.Count == 0 ? inner : inner with { Actions = actions }
                : response with { Narration = Unescaped(response.Narration).Trim() };
        if (DiceLines.Strip(response.Narration) is (var told, { } dice))
            response = response with { Narration = told, DiceWritten = dice };
        error = "";
        return true;
    }

    /// <summary>
    /// A narration escaped twice: Claude Sonnet (bench of 2026-12-04) wrote <c>\"Evening,\" he calls…</c> and <c>\n\n</c> as text,
    /// shown as they are to the player. Prose never holds a backslash, so <c>\"</c>, <c>\n</c>, <c>\r</c>, <c>\t</c> and <c>\\</c> are read back.
    /// </summary>
    internal static string Unescaped(string narration)
    {
        if (!narration.Contains('\\'))
            return narration;
        var sb = new System.Text.StringBuilder(narration.Length);
        for (int i = 0; i < narration.Length; i++)
        {
            char c = narration[i];
            if (c == '\\' && i + 1 < narration.Length && narration[i + 1] is '"' or 'n' or 'r' or 't' or '\\')
            {
                i++;
                sb.Append(narration[i] switch { 'n' => '\n', 'r' => '\r', 't' => ' ', var other => other });
            }
            else
                sb.Append(c);
        }
        return sb.ToString().Replace("\r\n", "\n");
    }

    /// <summary>The non-blank strings of an array property (trimmed), or null when the property is missing or not an array.</summary>
    private static List<string>? Strings(JsonElement root, string name) =>
        root.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(e.GetString()))
                .Select(e => e.GetString()!.Trim())
                .ToList()
            : null;

    /// <summary>At most this many suggested actions per answer.</summary>
    public const int MaxSuggestions = 3;

    private static JsonObject StringArray(int maxItems) => new() { ["type"] = "array", ["items"] = GmSchema.String(), ["maxItems"] = maxItems };

    /// <summary>One strict object schema per action type (all parameters required, no extra properties).</summary>
    private static JsonArray Variants(IEnumerable<GmActionDefinition> actions)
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
        return variants;
    }

    /// <summary>JSON schema of an answer made of <paramref name="actions"/> only (and a narration, not shown): e.g. the rewards of a scene.</summary>
    public static LlmJsonSchema ActionsSchema(IEnumerable<GmActionDefinition> actions) => new("gm_actions", JsonSerializer.SerializeToElement(new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["narration"] = GmSchema.String(),
            ["actions"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["anyOf"] = Variants(actions) } },
        },
        ["required"] = new JsonArray("narration", "actions"),
        ["additionalProperties"] = false,
    }));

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

    /// <summary>JSON schema of an answer with suggestions only (<see cref="SuggestionsOf"/>).</summary>
    public static LlmJsonSchema SuggestionsSchema { get; } = new("gm_suggestions", JsonSerializer.SerializeToElement(new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject { ["suggestions"] = StringArray(MaxSuggestions) },
        ["required"] = new JsonArray("suggestions"),
        ["additionalProperties"] = false,
    }));

    /// <summary>The suggestions of an answer to <see cref="SuggestionsSchema"/>; empty when it cannot be read.</summary>
    public static IReadOnlyList<string> SuggestionsOf(string content)
    {
        int start = content.IndexOf('{'), end = content.LastIndexOf('}');
        if (start < 0 || end <= start)
            return [];
        try
        {
            using var document = JsonDocument.Parse(content[start..(end + 1)]);
            return Strings(document.RootElement, "suggestions") ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// JSON schema of a GM answer for structured output: one object per action type (all parameters required,
    /// no extra properties), so that local servers can constrain generation with a grammar.
    /// </summary>
    /// <param name="scenes">During a written adventure: the scenes the character may be in at the end of the answer
    /// (the current one and its exits), as a required "scene" property first.</param>
    /// <param name="checks">During a written adventure scene with planned checks: "none" then the actions of the checks,
    /// as a required "check" property before the narration (so that the model decides first, then stops before the outcome).</param>
    /// <param name="fights">During a written adventure scene with planned fights: "none" then their descriptions, as a required
    /// "fight" property before the narration.</param>
    /// <remarks>
    /// Always required: "intents" first (what the player attempts in their last message: listing it makes the model notice
    /// every part of a long sentence, e.g. a spell announced along with a move) and "remaining" after the actions (the intents
    /// left for later, shown to the player).
    /// </remarks>
    /// <param name="decisions">The rule system's decision fields, as required properties after the actions (the model sums up
    /// what it has just narrated; placed first, it copied the value of its previous answers).</param>
    /// <param name="suggestions">Require a "suggestions" property after "remaining": up to <see cref="MaxSuggestions"/> short
    /// actions the player could take next (costs tokens: optional).</param>
    /// <param name="rewards">During a written adventure scene with planned rewards still to give: their labels, as a required
    /// "rewards" array after the actions (the rewards earned in this answer; usually empty).</param>
    /// <param name="rolls">The values of a required "roll" property just before the narration (<see cref="RollChoices"/>):
    /// whether the answer asks for dice or starts a fight, decided before narrating.</param>
    /// <param name="opening">The opening answer's fields (<see cref="OpeningConditions"/>) and their values, as required properties
    /// right after "intents": the conditions the opening starts in, read from its text before narrating it.</param>
    /// <param name="journey">The values of a required "journey" property right after "intents" (<see cref="JourneyChoices"/>), when the
    /// player sets out from their map: whether the character leaves, decided before narrating.</param>
    public static LlmJsonSchema Schema(IEnumerable<GmActionDefinition> actions, IReadOnlyList<string>? scenes = null, IReadOnlyList<string>? checks = null,
        IReadOnlyList<string>? fights = null, IReadOnlyList<GmDecision>? decisions = null, bool suggestions = false, IReadOnlyList<string>? rolls = null,
        IReadOnlyList<string>? rewards = null, IReadOnlyDictionary<string, IReadOnlyList<string>>? opening = null,
        IReadOnlyList<string>? journey = null)
    {
        var variants = Variants(actions);

        // Decisions first (where the character is, which planned check or fight happens), then the narration:
        // a model that has written a narration staying in place no longer moves the character.
        var answerProperties = new JsonObject();
        var requiredProperties = new JsonArray();
        answerProperties["intents"] = StringArray(6);
        requiredProperties.Add("intents");
        foreach (var (name, values) in opening ?? new Dictionary<string, IReadOnlyList<string>>())
        {
            answerProperties[name] = GmSchema.Enum(values);
            requiredProperties.Add(name);
        }
        if (journey is { Count: > 0 })
        {
            answerProperties["journey"] = GmSchema.Enum(journey);
            requiredProperties.Add("journey");
        }
        if (scenes is { Count: > 0 })
        {
            answerProperties["scene"] = GmSchema.Enum(scenes);
            requiredProperties.Add("scene");
        }
        if (checks is { Count: > 0 })
        {
            answerProperties["check"] = GmSchema.Enum(checks);
            requiredProperties.Add("check");
        }
        if (fights is { Count: > 0 })
        {
            answerProperties["fight"] = GmSchema.Enum(fights);
            requiredProperties.Add("fight");
        }
        if (rolls is { Count: > 0 })
        {
            answerProperties["roll"] = GmSchema.Enum(rolls);
            requiredProperties.Add("roll");
        }
        answerProperties["narration"] = GmSchema.String();
        answerProperties["actions"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["anyOf"] = variants } };
        requiredProperties.Add("narration");
        requiredProperties.Add("actions");
        if (rewards is { Count: > 0 })
        {
            answerProperties["rewards"] = new JsonObject { ["type"] = "array", ["items"] = GmSchema.Enum(rewards), ["maxItems"] = rewards.Count };
            requiredProperties.Add("rewards");
        }
        answerProperties["remaining"] = StringArray(6);
        requiredProperties.Add("remaining");
        if (suggestions)
        {
            answerProperties["suggestions"] = StringArray(MaxSuggestions);
            requiredProperties.Add("suggestions");
        }
        foreach (var decision in decisions ?? [])
        {
            answerProperties[decision.Name] = GmSchema.Enum(decision.Choices.Select(c => c.Value));
            requiredProperties.Add(decision.Name);
        }
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = answerProperties,
            ["required"] = requiredProperties,
            ["additionalProperties"] = false,
        };
        return new LlmJsonSchema("gm_response", JsonSerializer.SerializeToElement(schema));
    }
}
