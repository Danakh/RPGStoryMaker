using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.Game.AutoPlay;

/// <summary>Writes an <see cref="AutoPlayReport"/> as JSON (read back to resume a game) and as Markdown, in the game's language.</summary>
public static class AutoPlayReportWriter
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Json(AutoPlayReport report)
    {
        report.Summary = AutoPlaySummary.Of(report);
        return JsonSerializer.Serialize(report, JsonOptions);
    }

    public static AutoPlayReport ReadJson(string json) =>
        JsonSerializer.Deserialize<AutoPlayReport>(json, JsonOptions) ?? throw new InvalidDataException("Empty report file.");

    /// <summary>Loads the report written for a game at <paramref name="basePath"/> (".json"), or null when there is none.</summary>
    public static AutoPlayReport? Load(string basePath) =>
        File.Exists(basePath + ".json") ? ReadJson(File.ReadAllText(basePath + ".json")) : null;

    /// <summary>Writes "<paramref name="basePath"/>.json" and ".md" (each written then renamed: a crash never leaves half a file).</summary>
    /// <param name="session">The game, for its transcript; null leaves it out.</param>
    public static void Save(AutoPlayReport report, GameSession? session, string basePath)
    {
        if (Path.GetDirectoryName(Path.GetFullPath(basePath)) is { } directory)
            Directory.CreateDirectory(directory);
        report.Updated = DateTimeOffset.Now;
        Write(basePath + ".json", Json(report));
        Write(basePath + ".md", Markdown(report, session));

        static void Write(string path, string text)
        {
            File.WriteAllText(path + ".tmp", text);
            File.Move(path + ".tmp", path, overwrite: true);
        }
    }

    public static string Markdown(AutoPlayReport report, GameSession? session)
    {
        var l = report.Language;
        var summary = report.Summary = AutoPlaySummary.Of(report);
        var culture = l.Culture();
        string N(double value) => value.ToString("0.##", culture);
        var md = new StringBuilder();

        md.AppendLine(l.Pick($"# Partie automatique : {report.Title}", $"# Automatic game: {report.Title}")).AppendLine();
        md.AppendLine(l.Pick("| | |", "| | |")).AppendLine("|---|---|");
        Row(l.Pick("Partie", "Game"), $"`{report.GameId}` ({report.SystemId})");
        Row(l.Pick("Personnage", "Character"), report.Character);
        Row(l.Pick("Cadre", "Setting"), report.Setting);
        Row(l.Pick("Modèle", "Model"), report.Model);
        Row(l.Pick("Graine", "Seed"), report.Seed.ToString(CultureInfo.InvariantCulture));
        Row(l.Pick("Début / mise à jour", "Started / updated"), $"{report.Started:yyyy-MM-dd HH:mm} / {report.Updated:yyyy-MM-dd HH:mm}");
        Row(l.Pick("Exécutions", "Runs"), report.Runs.ToString(CultureInfo.InvariantCulture));
        md.AppendLine();

        md.AppendLine(l.Pick("## Arrêt", "## Stop")).AppendLine();
        if (report.Stop is { } stop)
        {
            md.AppendLine($"**{StopName(stop.Reason, l)}**" + (stop.Detail.Length > 0 ? $" — {stop.Detail}" : ""));
            md.AppendLine();
            md.AppendLine(l.Pick(
                $"Après l'entrée {stop.Input} ; aventure : {stop.Adventure ?? "—"} ; scène : {stop.Scene ?? "—"} ; lieu : {stop.Place ?? "—"}.",
                $"After input {stop.Input}; adventure: {stop.Adventure ?? "—"}; scene: {stop.Scene ?? "—"}; place: {stop.Place ?? "—"}."));
        }
        else
            md.AppendLine(l.Pick("En cours (ou interrompue sans rapport final).", "In progress (or interrupted without a final report)."));
        md.AppendLine();

        md.AppendLine(l.Pick("## Résumé", "## Summary")).AppendLine();
        md.AppendLine("| | |").AppendLine("|---|---|");
        Row(l.Pick("Entrées du joueur", "Player inputs"), $"{summary.Inputs} ({string.Join(", ", summary.InputSources.Select(s => $"{SourceName(s.Key, l)} {s.Value}"))})");
        Row(l.Pick("Jets confirmés / tours de combat auto / choix faits", "Rolls confirmed / automatic fight turns / choices made"),
            $"{summary.Rolls} / {summary.EncounterCommands} / {summary.ChoicesMade}");
        Row(l.Pick("Appels au modèle (échecs)", "Model calls (failed)"), $"{summary.Calls} ({summary.FailedCalls})");
        Row(l.Pick("Réponses rejetées / corrections / repli", "Rejected answers / corrections / fallbacks"), $"{summary.RejectedAnswers} / {summary.Corrections} / {summary.Fallbacks}");
        Row(l.Pick("Rejets pour 10 entrées", "Rejections per 10 inputs"), N(summary.CorrectionsPer10Inputs));
        Row(l.Pick("Latence médiane / max / totale", "Latency median / max / total"), $"{N(summary.MedianSeconds)} s / {N(summary.MaxSeconds)} s / {N(summary.TotalSeconds)} s");
        Row(l.Pick("Prompt le plus long", "Largest prompt"), l.Pick($"{summary.MaxPromptCharacters} caractères, {summary.MaxPromptMessages} messages",
            $"{summary.MaxPromptCharacters} characters, {summary.MaxPromptMessages} messages"));
        if (summary.PromptsTrimmed > 0 || summary.PromptsTruncated > 0)
            Row(l.Pick("Prompts raccourcis (sections) / coupés par le serveur", "Prompts shortened (sections) / cut by the server"),
                $"{summary.PromptsTrimmed} ({string.Join(", ", summary.TrimmedSections.Select(s => $"{s.Key} {s.Value}"))}) / {summary.PromptsTruncated}");
        Row(l.Pick("Actions refusées", "Refused actions"), summary.RefusedActions.ToString(CultureInfo.InvariantCulture));
        Row(l.Pick("Filets de continuité", "Continuity nets"), summary.Nets.Count == 0 ? "0" : string.Join(", ", summary.Nets.Select(n => $"{n.Key} {n.Value}")));
        Row(l.Pick("Scènes d'aventure atteintes", "Adventure scenes reached"), summary.ScenesReached.ToString(CultureInfo.InvariantCulture));
        if (summary.GeneratedScenes > 0)
            Row(l.Pick("Scènes écrites hors du cadre", "Scenes written off the script"), summary.GeneratedScenes.ToString(CultureInfo.InvariantCulture));
        Row(l.Pick("Aventures commencées / terminées", "Adventures started / completed"), $"{summary.AdventuresStarted} / {summary.AdventuresCompleted}");
        Row(l.Pick("Combats / niveaux gagnés / mort", "Fights / levels gained / death"),
            $"{summary.Fights} / {summary.LevelUps} / {(summary.Died ? l.Pick("oui", "yes") : l.Pick("non", "no"))}");
        if (summary.Companions > 0)
            Row(l.Pick("Compagnons / morts / actions hors combat", "Companions / dead / actions out of fights"),
                $"{summary.Companions} / {summary.CompanionsDead} / {summary.CompanionActions}");
        md.AppendLine();

        if (report.Party.Count > 0)
        {
            md.AppendLine(l.Pick("### Groupe", "### Party")).AppendLine();
            foreach (var member in report.Party)
                md.AppendLine($"- **{member.Name}**{(member.Companion ? l.Pick(" (compagnon)", " (companion)") : "")}{l.Pick(" : ", ": ")}{Cell(member.Summary)}");
            md.AppendLine();
        }

        md.AppendLine(l.Pick("### Appels par rôle", "### Calls by role")).AppendLine();
        md.AppendLine(l.Pick("| Rôle | Appels | Médiane (s) | Max (s) | Total (s) | Prompt max (car.) | Messages max | Rejetés | Échecs |",
            "| Role | Calls | Median (s) | Max (s) | Total (s) | Max prompt (chars) | Max messages | Rejected | Failed |"));
        md.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var role in summary.Roles)
            md.AppendLine($"| {role.Role} | {role.Calls} | {N(role.MedianSeconds)} | {N(role.MaxSeconds)} | {N(role.TotalSeconds)} | {role.MaxPromptCharacters} | {role.MaxPromptMessages} | {role.Rejected} | {role.Failed} |");
        md.AppendLine();

        md.AppendLine(l.Pick("## Déroulement", "## Timeline")).AppendLine();
        var eventsByInput = report.Events.ToLookup(e => e.Input);
        foreach (var e in eventsByInput[0])
            md.AppendLine($"- {EventLine(e, l)}");
        foreach (var input in report.Inputs)
        {
            md.AppendLine($"- **#{input.Index}** ({SourceName(input.Source, l)}) {Cell(input.Text)}");
            foreach (var e in eventsByInput[input.Index])
                md.AppendLine($"  - {EventLine(e, l)}");
        }
        md.AppendLine();

        var rejected = report.Calls.Where(c => c.Rejected || c.Failure is not null).ToList();
        md.AppendLine(l.Pick("## Réponses rejetées et échecs", "## Rejected answers and failures")).AppendLine();
        if (rejected.Count == 0)
            md.AppendLine(l.Pick("Aucun.", "None."));
        foreach (var call in rejected)
        {
            var what = call.Failure is { } failure
                ? l.Pick($"échec : {failure}", $"failed: {failure}")
                : (call.Fallback ? l.Pick("repli", "fallback") : l.Pick($"rejet (essai {call.Attempt})", $"rejected (attempt {call.Attempt})"))
                    + (call.Nets.Count > 0 ? $" [{string.Join(", ", call.Nets)}]" : "") + l.Pick(" : ", ": ") + string.Join(" / ", call.Errors);
            md.AppendLine($"- {l.Pick("appel", "call")} {call.Index}, {l.Pick("entrée", "input")} {call.Input}, {call.Role}{(call.Discarded ? l.Pick(" (tour rejoué)", " (turn replayed)") : "")} — {Cell(what)}");
        }
        md.AppendLine();

        md.AppendLine(l.Pick("## Appels au modèle", "## Model calls")).AppendLine();
        md.AppendLine(l.Pick("| # | Entrée | Rôle | Durée (s) | Prompt (car.) | Messages | Réponse (car.) | État |",
            "| # | Input | Role | Duration (s) | Prompt (chars) | Messages | Answer (chars) | Status |"));
        md.AppendLine("|---:|---:|---|---:|---:|---:|---:|---|");
        foreach (var call in report.Calls)
        {
            var status = new List<string>();
            if (call.Correction) status.Add(l.Pick("correction", "correction"));
            if (call.Rejected) status.Add(call.Fallback ? l.Pick("repli", "fallback") : l.Pick("rejetée", "rejected"));
            if (call.Failure is not null) status.Add(l.Pick("échec", "failed"));
            if (call.Discarded) status.Add(l.Pick("rejoué", "replayed"));
            md.AppendLine($"| {call.Index} | {call.Input} | {call.Role} | {N(call.Seconds)} | {call.PromptCharacters} | {call.Messages} | {call.ResponseCharacters} | {string.Join(", ", status)} |");
        }
        md.AppendLine();

        if (session is not null)
        {
            md.AppendLine(l.Pick("## Transcription", "## Transcript")).AppendLine();
            foreach (var output in GameHistory.Replay(session))
            {
                var text = output.Text[l].Trim();
                if (text.Length == 0)
                    continue;
                md.AppendLine(output.Kind switch
                {
                    GameOutputKind.Player => $"**> {text}**",
                    GameOutputKind.Narration => text,
                    GameOutputKind.Roll => $"> » {Indent(text)}",
                    GameOutputKind.Warning => $"> ! {Indent(text)}",
                    GameOutputKind.Encounter => $"> │ {Indent(text)}",
                    _ => $"> • {Indent(text)}",
                });
                md.AppendLine();
            }
        }
        return md.ToString();

        void Row(string label, string value) => md.AppendLine($"| {label} | {Cell(value)} |");
    }

    private static string Indent(string text) => text.Replace("\r", "").Replace("\n", "\n> ");

    private static string Cell(string text) => text.Replace("\r", "").Replace("\n", " ").Replace("|", "\\|");

    private static string EventLine(AutoPlayEvent e, Language l) => $"{EventName(e.Kind, l)}{l.Pick(" : ", ": ")}{Cell(e.Text)}";

    private static string EventName(string kind, Language l) => kind switch
    {
        AutoPlayEventKind.Scene => l.Pick("Scène", "Scene"),
        AutoPlayEventKind.StoryScene => l.Pick("Fin de scène", "Scene ended"),
        AutoPlayEventKind.Chapter => l.Pick("Fin de chapitre", "Chapter ended"),
        AutoPlayEventKind.Adventure => l.Pick("Aventure", "Adventure"),
        AutoPlayEventKind.AdventureCompleted => l.Pick("Aventure terminée", "Adventure completed"),
        AutoPlayEventKind.AdventureFailed => l.Pick("Aventure échouée", "Adventure failed"),
        AutoPlayEventKind.FightStarted => l.Pick("Début de combat", "Fight started"),
        AutoPlayEventKind.FightEnded => l.Pick("Fin du combat", "Fight over"),
        AutoPlayEventKind.Death => l.Pick("Mort", "Death"),
        AutoPlayEventKind.LevelUp => l.Pick("Niveau", "Level"),
        AutoPlayEventKind.Choices => l.Pick("Choix", "Choices"),
        AutoPlayEventKind.ChoicesFailed => l.Pick("Choix impossibles", "Choices failed"),
        AutoPlayEventKind.Action => l.Pick("Action", "Action"),
        AutoPlayEventKind.Roll => l.Pick("Jet", "Roll"),
        AutoPlayEventKind.Refused => l.Pick("Refusée", "Refused"),
        AutoPlayEventKind.Net => l.Pick("Filet", "Net"),
        AutoPlayEventKind.CompanionAction => l.Pick("Compagnon", "Companion"),
        AutoPlayEventKind.Party => l.Pick("Groupe", "Party"),
        AutoPlayEventKind.GeneratedScene => l.Pick("Scène écrite hors du cadre", "Scene written off the script"),
        AutoPlayEventKind.MapWritten => l.Pick("Terrain dessiné", "Battlefield drawn"),
        AutoPlayEventKind.QuestTailored => l.Pick("Quête sur mesure", "Tailored quest"),
        AutoPlayEventKind.QuestRewritten => l.Pick("Quête réécrite", "Quest rewritten"),
        AutoPlayEventKind.RepeatedReward => l.Pick("Récompense répétée", "Repeated reward"),
        AutoPlayEventKind.Found => l.Pick("Découverte", "Found"),
        AutoPlayEventKind.RewardsForgone => l.Pick("Récompenses perdues", "Rewards forgone"),
        AutoPlayEventKind.Condensed => l.Pick("Mémoire condensée", "Memory condensed"),
        AutoPlayEventKind.ModelFailure => l.Pick("Échec du modèle", "Model failure"),
        _ => kind,
    };

    public static string StopName(string reason, Language l) => reason switch
    {
        AutoPlayStopReason.Completed => l.Pick("Terminée", "Completed"),
        AutoPlayStopReason.Died => l.Pick("Personnage mort", "Character died"),
        AutoPlayStopReason.MaxInputs => l.Pick("Nombre maximal d'entrées atteint", "Maximum number of inputs reached"),
        AutoPlayStopReason.ModelFailures => l.Pick("Trop d'échecs du modèle", "Too many model failures"),
        AutoPlayStopReason.Stuck => l.Pick("Bloquée", "Stuck"),
        AutoPlayStopReason.NothingToSay => l.Pick("Plus rien à dire (toutes les entrées refusées par le modèle)",
            "Nothing left to say (every input declined by the model)"),
        AutoPlayStopReason.Cancelled => l.Pick("Interrompue", "Cancelled"),
        AutoPlayStopReason.Error => l.Pick("Erreur", "Error"),
        _ => reason,
    };

    private static string SourceName(string source, Language l) => source switch
    {
        AutoPlayInputSource.Remaining => l.Pick("reste", "remaining"),
        AutoPlayInputSource.Suggestion => l.Pick("proposition", "suggestion"),
        AutoPlayInputSource.Fallback => l.Pick("par défaut", "fallback"),
        AutoPlayInputSource.Exit => l.Pick("sortie", "exit"),
        AutoPlayInputSource.Companion => l.Pick("compagnon", "companion"),
        AutoPlayInputSource.Character => l.Pick("personnage", "character"),
        AutoPlayInputSource.Progress => l.Pick("progression forcée", "forced progress"),
        _ => source,
    };
}
