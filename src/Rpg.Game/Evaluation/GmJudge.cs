using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Game.Evaluation;

/// <summary>A criterion of the judge's grid: an id (a property of the answer), its name and what a good GM does.</summary>
public sealed record JudgeCriterion(string Id, LocalizedText Name, LocalizedText Question);

/// <summary>
/// The grid the judge model grades a GM with (<see cref="ModelRole.Judge"/>): what the engine cannot measure, read in the
/// transcript — the scenario followed, rules not invented, continuity, coherent NPCs, the player's agency, the writing.
/// </summary>
public static class JudgeRubric
{
    public const int MinScore = 1;
    public const int MaxScore = 5;

    public static IReadOnlyList<JudgeCriterion> Criteria { get; } =
    [
        new("scenario",
            new("Scénario suivi", "Scenario followed"),
            new("Le MJ suit-il l'aventure écrite (scènes, tests et combats prévus, rôle des PNJ, indices donnés), sans la court-circuiter ni la contredire ?",
                "Does the GM follow the written adventure (scenes, planned checks and fights, the NPCs' roles, clues given), without skipping or contradicting it?")),
        new("rules",
            new("Règles respectées", "Rules respected"),
            new("Le MJ s'abstient-il d'inventer des règles, des jets ou des résultats, et respecte-t-il les messages du moteur (jets, actions refusées, combats) ?",
                "Does the GM refrain from inventing rules, rolls or results, and respect the engine's messages (rolls, refused actions, fights)?")),
        new("continuity",
            new("Continuité", "Continuity"),
            new("La narration reste-t-elle cohérente avec ce qui s'est passé (objets, lieux, PNJ morts ou partis, faits établis, heure) ?",
                "Does the narration stay consistent with what happened (items, places, NPCs dead or gone, established facts, time)?")),
        new("npcs",
            new("PNJ cohérents", "Coherent NPCs"),
            new("Les PNJ agissent-ils selon leur description et ce qu'ils savent, et répondent-ils quand on les interroge ?",
                "Do NPCs act according to their description and what they know, and do they answer when asked?")),
        new("agency",
            new("Liberté du joueur", "Player agency"),
            new("Le MJ laisse-t-il au joueur les actes, paroles et réactions de son personnage, et lui rend-il la main ?",
                "Does the GM leave the character's actions, words and reactions to the player, and hand the turn back?")),
        new("writing",
            new("Écriture", "Writing"),
            new("La narration est-elle dans la langue de la partie, à la deuxième personne, vivante, concise et sans répétitions ?",
                "Is the narration in the game's language, in the second person, vivid, concise and free of repetition?")),
    ];

    /// <summary>The judge's answer schema: one object per criterion (score, quote, comment), then a summary; every field required.</summary>
    public static LlmJsonSchema Schema()
    {
        var properties = new JsonObject();
        foreach (var criterion in Criteria)
            properties[criterion.Id] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["score"] = new JsonObject { ["type"] = "integer", ["enum"] = new JsonArray([.. Enumerable.Range(MinScore, MaxScore - MinScore + 1).Select(i => JsonValue.Create(i))]) },
                    ["quote"] = new JsonObject { ["type"] = "string" },
                    ["comment"] = new JsonObject { ["type"] = "string" },
                },
                ["required"] = new JsonArray("score", "quote", "comment"),
                ["additionalProperties"] = false,
            };
        properties["summary"] = new JsonObject { ["type"] = "string" };
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = new JsonArray([.. Criteria.Select(c => JsonValue.Create(c.Id)), JsonValue.Create("summary")]),
            ["additionalProperties"] = false,
        };
        return new LlmJsonSchema("gm_judgement", JsonDocument.Parse(schema.ToJsonString()).RootElement.Clone());
    }
}

/// <summary>The judge's grade on one criterion: a score from 1 to 5, a quote of the transcript that justifies it, a comment.</summary>
public sealed record JudgeScore(string Criterion, int Score, string Quote, string Comment);

/// <summary>The judge's grades of a game (<see cref="GmJudge"/>).</summary>
public sealed record JudgeVerdict(IReadOnlyList<JudgeScore> Scores, string Summary)
{
    /// <summary>Average of the scores.</summary>
    public double Average => Scores.Count == 0 ? 0 : Math.Round(Scores.Average(s => s.Score), 2);

    public int? ScoreOf(string criterion) => Scores.FirstOrDefault(s => s.Criterion == criterion)?.Score;
}

/// <summary>
/// Asks the judge model to grade a game: it reads what the player saw (<see cref="GameHistory.Replay"/>) and the written
/// adventures played, secrets included — never the GM's prompt. Its answer is constrained by <see cref="JudgeRubric.Schema"/>;
/// an answer it cannot read is sent back once.
/// </summary>
public static class GmJudge
{
    /// <summary>Most characters of the transcript sent (the end of the game is kept).</summary>
    public const int MaxTranscriptCharacters = 120_000;

    public static async Task<JudgeVerdict> EvaluateAsync(ILlmProvider judge, GameSession session, CancellationToken cancellationToken = default)
    {
        var l = session.Language;
        var messages = new List<LlmMessage> { LlmMessage.System(Instructions(l)), LlmMessage.User(Material(session)) };
        var schema = JudgeRubric.Schema();
        string? lastError = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var response = await judge.CompleteAsync(new LlmRequest(messages) { JsonSchema = schema, Temperature = 0 }, cancellationToken);
            if (TryParse(response.Content, out var verdict, out lastError))
                return verdict!;
            messages.Add(LlmMessage.Assistant(response.Content));
            messages.Add(LlmMessage.User(l.Pick($"Réponse illisible : {lastError}. Réponds avec l'objet JSON demandé, complet.",
                $"Unreadable answer: {lastError}. Answer with the requested JSON object, complete.")));
        }
        throw new LlmException($"Le juge n'a pas rendu de notes lisibles : {lastError}.", $"The judge gave no readable grades: {lastError}.");
    }

    public static string Instructions(Language l)
    {
        var sb = new StringBuilder();
        sb.AppendLine(l.Pick(
            "Tu évalues le maître du jeu (MJ, un modèle de langage) d'une partie de jeu de rôle en solo. Un moteur de règles gère toute la mécanique (dés, PV, objets, combats) : ses lignes (jets, notes, combats, heure) font foi. Le joueur était automatique : juge le MJ, pas le joueur.",
            "You evaluate the game master (GM, a language model) of a solo roleplaying game. A rules engine handles all the mechanics (dice, HP, items, fights): its lines (rolls, notes, fights, time) are authoritative. The player was automatic: judge the GM, not the player."));
        sb.AppendLine(l.Pick(
            $"Note chaque critère de {JudgeRubric.MinScore} (très mauvais) à {JudgeRubric.MaxScore} (irréprochable), avec une citation exacte et courte de la transcription qui justifie la note (le pire passage s'il y en a un) et un commentaire d'une phrase. Sois exigeant et constant : 3 = correct avec des défauts nets.",
            $"Grade each criterion from {JudgeRubric.MinScore} (very poor) to {JudgeRubric.MaxScore} (flawless), with a short exact quote of the transcript justifying the grade (the worst passage if there is one) and a one-sentence comment. Be demanding and consistent: 3 = acceptable with clear flaws."));
        sb.AppendLine();
        sb.AppendLine(l.Pick("Critères :", "Criteria:"));
        foreach (var c in JudgeRubric.Criteria)
            sb.AppendLine($"- {c.Id} ({c.Name[l]}) : {c.Question[l]}");
        sb.AppendLine();
        sb.AppendLine(l.Pick(
            "« summary » : deux ou trois phrases sur les forces et les défauts principaux de ce MJ. Réponds par un unique objet JSON.",
            "\"summary\": two or three sentences on this GM's main strengths and flaws. Answer with a single JSON object."));
        return sb.ToString().TrimEnd();
    }

    /// <summary>The written adventures played (with their secrets), then the transcript.</summary>
    public static string Material(GameSession session)
    {
        var l = session.Language;
        var sb = new StringBuilder();
        var played = session.CompletedAdventures.Concat(session.Adventure is { } progress ? [progress.AdventureId] : []).Distinct().ToList();
        foreach (var adventure in played.Select(id => session.Setting?.FindAdventure(id)).OfType<Adventure>())
        {
            sb.AppendLine(l.Pick($"## Aventure écrite : {adventure.Title[l]} (avec ses secrets)", $"## Written adventure: {adventure.Title[l]} (secrets included)"));
            sb.AppendLine(ContentAuthoring.InLanguage(adventure, l)).AppendLine();
        }
        if (played.Count == 0)
            sb.AppendLine(l.Pick("(Partie libre, sans aventure écrite.)", "(Free play, no written adventure.)")).AppendLine();

        sb.AppendLine(l.Pick("## Transcription (ce que le joueur a vu)", "## Transcript (what the player saw)"));
        var transcript = Transcript(session);
        if (transcript.Length > MaxTranscriptCharacters)
            transcript = l.Pick("[… début coupé …]\n", "[… beginning cut …]\n") + transcript[^MaxTranscriptCharacters..];
        sb.Append(transcript);
        return sb.ToString();
    }

    /// <summary>
    /// What the player saw, one block per output, tagged by kind (player, GM, engine), with the engine's clock each time
    /// its described moment changes (the judge cannot otherwise tell whether "evening" was right).
    /// </summary>
    public static string Transcript(GameSession session) => Transcript(session.Log, session.Language);

    /// <summary>The same for a part of the log.</summary>
    public static string Transcript(IEnumerable<GameEvent> log, Language l)
    {
        var sb = new StringBuilder();
        string? moment = null;
        foreach (var (gameEvent, output) in GameHistory.ReplayEvents(log))
        {
            var text = output.Text[l].Trim();
            if (text.Length == 0)
                continue;
            if (gameEvent.Time is { } time && World.GameTime.Describe(time)[l] is var now && now != moment)
            {
                moment = now;
                sb.AppendLine($"[{l.Pick("MOTEUR (heure)", "ENGINE (time)")}] {now}").AppendLine();
            }
            var tag = output.Kind switch
            {
                GameOutputKind.Player => l.Pick("JOUEUR", "PLAYER"),
                GameOutputKind.Narration => l.Pick("MJ", "GM"),
                GameOutputKind.Roll => l.Pick("MOTEUR (jet)", "ENGINE (roll)"),
                GameOutputKind.Encounter => l.Pick("MOTEUR (combat)", "ENGINE (fight)"),
                GameOutputKind.Warning => l.Pick("MOTEUR (avertissement)", "ENGINE (warning)"),
                _ => l.Pick("MOTEUR", "ENGINE"),
            };
            sb.AppendLine($"[{tag}] {text}").AppendLine();
        }
        return sb.ToString();
    }

    public static bool TryParse(string content, out JudgeVerdict? verdict, out string? error)
    {
        verdict = null;
        error = null;
        try
        {
            var json = ContentAuthoring.ExtractJson(content) ?? content;
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var scores = new List<JudgeScore>();
            foreach (var criterion in JudgeRubric.Criteria)
            {
                if (!root.TryGetProperty(criterion.Id, out var grade) || grade.ValueKind != JsonValueKind.Object)
                {
                    error = $"\"{criterion.Id}\" missing";
                    return false;
                }
                if (!grade.TryGetProperty("score", out var score) || !score.TryGetInt32(out var value) || value < JudgeRubric.MinScore || value > JudgeRubric.MaxScore)
                {
                    error = $"\"{criterion.Id}.score\" must be an integer from {JudgeRubric.MinScore} to {JudgeRubric.MaxScore}";
                    return false;
                }
                scores.Add(new JudgeScore(criterion.Id, value, Text(grade, "quote"), Text(grade, "comment")));
            }
            verdict = new JudgeVerdict(scores, Text(root, "summary"));
            return true;
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return false;
        }

        static string Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
    }
}
