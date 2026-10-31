using System.Text.Json;
using Rpg.AI;

namespace Rpg.Game;

/// <summary>
/// A scripted game, to play without a model (tests, demos, reproducible bug reports):
/// <code>
/// {
///   "premise": "…",                      // optional
///   "player": [ "I open the door", … ],  // player inputs, in order
///   "gm": [ { "narration": "…", "actions": [ … ] }, "summary text", … ]
/// }
/// </code>
/// "gm" lists every model answer in call order: GM answers (objects, or strings to test invalid output)
/// and scene/chapter summaries (strings). Rolls are confirmed automatically.
/// </summary>
public sealed record ScenarioScript(string? Premise, IReadOnlyList<string> Player, IReadOnlyList<string> Gm)
{
    public static ScenarioScript Parse(string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = document.RootElement;

        string? premise = root.TryGetProperty("premise", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
        var player = root.TryGetProperty("player", out var players)
            ? players.EnumerateArray().Select(e => e.GetString() ?? "").ToList()
            : [];
        var gm = root.TryGetProperty("gm", out var answers)
            ? answers.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText()).ToList()
            : [];
        return new ScenarioScript(premise, player, gm);
    }

    public static ScenarioScript Load(string path) => Parse(File.ReadAllText(path));

    public ScriptedProvider CreateProvider() => new(Gm);
}
