using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The judge's checks (option <see cref="GameOptions.JudgeChecks"/>): what the rules cannot check — does the narration keep the
/// oracle's answer, does it stay clear of the player's lines and keep the veils off screen — is read by the judge model
/// (<see cref="ModelRole.Judge"/>, the GM's model unless another is chosen), once per GM call, never as a word list.
/// </summary>
internal sealed class NarrationJudge(GameEngine engine) : EnginePart(engine)
{
    private static readonly LlmJsonSchema JudgeSchema = new("narration_check", JsonSerializer.SerializeToElement(new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["respected"] = new JsonObject { ["type"] = "boolean" },
            ["problem"] = new JsonObject { ["type"] = "string" },
        },
        ["required"] = new JsonArray("respected", "problem"),
        ["additionalProperties"] = false,
    }));

    /// <summary>What the narration of this turn must respect, in the game's language; empty when there is nothing to check.</summary>
    public IReadOnlyList<string> NarrationConstraints()
    {
        var constraints = new List<string>();
        // The oracle's answers of this turn: the events since the player's last input.
        int since = Session.Log.FindLastIndex(e => e is PlayerActed) + 1;
        foreach (var answered in Session.Log.Skip(since).OfType<OracleAnswered>())
            constraints.Add(Language.Pick("Réponse de l'oracle, à tenir : ", "The oracle's answer, to keep: ") + Oracle.Fact(Language, answered.Question, answered.Answer));
        var options = Session.Options;
        if (options.Lines.Length > 0)
            constraints.Add(Language.Pick($"Lignes (sujets qui ne doivent jamais apparaître, même évoqués) : {options.Lines}", $"Lines (subjects that must never appear, not even mentioned): {options.Lines}"));
        if (options.Veils.Length > 0)
            constraints.Add(Language.Pick($"Voiles (sujets seulement hors champ, sans détails) : {options.Veils}", $"Veils (subjects off screen only, without details): {options.Veils}"));
        foreach (var struck in Session.Story.XCards)
            constraints.Add(Language.Pick($"Sujet écarté par la carte X (ne revient jamais) : « {struck} »", $"Subject set aside by the X card (never comes back): \"{struck}\""));
        if (options.Adult)
            constraints.Add(SessionZero.AbsoluteProhibitions(Language));
        return constraints;
    }

    /// <summary>
    /// Has the judge model read the narration against <see cref="NarrationConstraints"/>: the problem to send back to the GM, or
    /// null (respected, nothing to check, or the judge failed — a check never blocks the game).
    /// </summary>
    public async Task<string?> JudgeNarrationAsync(string narration, CancellationToken cancellationToken)
    {
        var constraints = NarrationConstraints();
        if (constraints.Count == 0)
            return null;
        var messages = new List<LlmMessage>
        {
            LlmMessage.System(Language.Pick(
                "Tu relis la narration d'un meneur de jeu de jeu de rôle. Tu vérifies seulement les contraintes données, rien d'autre (ni le style, ni les règles). « respected » : vrai si la narration les respecte toutes ; sinon faux, et « problem » dit en une phrase ce qui ne va pas et comment le corriger.",
                "You reread a roleplaying game master's narration. You check only the given constraints, nothing else (neither style nor rules). \"respected\": true if the narration respects them all; otherwise false, and \"problem\" says in one sentence what is wrong and how to fix it.")),
            LlmMessage.User(Language.Pick("Contraintes :", "Constraints:") + "\n- " + string.Join("\n- ", constraints)
                + "\n\n" + Language.Pick("Narration :", "Narration:") + "\n" + narration),
        };
        try
        {
            var content = (await Models.For(ModelRole.Judge).CompleteAsync(new LlmRequest(messages)
            {
                JsonSchema = JudgeSchema,
                Temperature = 0,
                MaxTokens = 300,
            }, cancellationToken)).Content;
            int start = content.IndexOf('{'), end = content.LastIndexOf('}');
            using var verdict = JsonDocument.Parse(start >= 0 && end > start ? content[start..(end + 1)] : content);
            if (verdict.RootElement.GetProperty("respected").GetBoolean())
                return null;
            var problem = verdict.RootElement.TryGetProperty("problem", out var text) ? text.GetString() ?? "" : "";
            return Language.Pick("Le juge relève : ", "The judge finds: ") + (problem.Length > 0 ? problem : Language.Pick("une contrainte non respectée.", "a constraint not respected."))
                + " " + Language.Pick("Récris la narration en respectant : ", "Rewrite the narration respecting: ") + string.Join(" ; ", constraints);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or LlmException)
        {
            return null;
        }
    }
}
