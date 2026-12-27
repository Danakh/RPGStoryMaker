using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// What the player attempts in their message, sorted by kind (<see cref="GmIntent"/>) by the game master's model in a short call
/// of its own (option <see cref="GameEngineOptions.ReadIntents"/>), for the nets that look for what an answer forgot. Never asked
/// inside the GM's answer: with one more field there, Qwen4 35B A3B lost a third of a point at the bench (2026-12-27).
/// </summary>
internal sealed class IntentReader(GameEngine engine) : EnginePart(engine)
{
    /// <summary>The answer's schema; its name tells the call apart (reports, scripted game masters).</summary>
    public static LlmJsonSchema Schema { get; } = new("player_intents", JsonSerializer.SerializeToElement(new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["intents"] = new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject { ["text"] = GmSchema.String(), ["kind"] = GmSchema.Enum(GmIntent.Kinds.Select(k => k.Kind)) },
                    ["required"] = new JsonArray("text", "kind"),
                    ["additionalProperties"] = false,
                },
                ["minItems"] = 1,
                ["maxItems"] = 4,
            },
        },
        ["required"] = new JsonArray("intents"),
        ["additionalProperties"] = false,
    }));

    /// <summary>The instructions of the call: the kinds and what they mean.</summary>
    public static string Instructions(Language l) => l.Pick(
        "Tu lis le message d'un joueur de jeu de rôle solo. « intents » : une entrée par chose que tente son personnage maintenant, dans l'ordre, en quelques mots, avec son type. Le type dit ce que fait le personnage, pas les mots employés.",
        "You read the message of a player of a solo roleplaying game. \"intents\": one entry per thing their character attempts now, in order, in a few words, with its kind. The kind says what the character does, not the words used.")
        + "\n" + string.Join("\n", GmIntent.Kinds.Select(k => $"- {k.Kind}: {k.Meaning[l]}"));

    /// <summary>
    /// The kinds of what <paramref name="playerInput"/> attempts; null when they are not known (option off, a model that failed
    /// or answered something else): the nets then read the words. Never blocks the game.
    /// </summary>
    public async Task<IReadOnlyList<GmIntent>?> ReadAsync(string playerInput, CancellationToken cancellationToken)
    {
        if (!Options.ReadIntents)
            return null;
        try
        {
            return Parse((await Models.For(ModelRole.GameMaster).CompleteAsync(new LlmRequest([LlmMessage.System(Instructions(Language)), LlmMessage.User(playerInput)])
            {
                JsonSchema = Schema,
                Temperature = 0,
                MaxTokens = 220,
            }, cancellationToken)).Content);
        }
        catch (LlmException)
        {
            return null;
        }
    }

    /// <summary>The intents of an answer; null when it cannot be read, or holds an entry without a text or a known kind.</summary>
    public static IReadOnlyList<GmIntent>? Parse(string content)
    {
        int start = content.IndexOf('{'), end = content.LastIndexOf('}');
        if (start < 0 || end < start)
            return null;
        try
        {
            using var answer = JsonDocument.Parse(content[start..(end + 1)]);
            var intents = answer.RootElement.GetProperty("intents").EnumerateArray()
                .Select(i => new GmIntent(i.GetProperty("text").GetString()?.Trim() ?? "", i.GetProperty("kind").GetString() ?? "")).ToList();
            return intents.Count > 0 && intents.All(i => i.Text.Length > 0 && GmIntent.Kinds.Any(k => k.Kind == i.Kind)) ? intents : null;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }
}
