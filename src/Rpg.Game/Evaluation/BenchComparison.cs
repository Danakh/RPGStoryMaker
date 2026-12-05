using System.Globalization;
using System.Text;
using Rpg.Localization;

namespace Rpg.Game.Evaluation;

/// <summary>
/// The comparison table of bench results: one line per model and prompt version (fingerprint), the engine's measures summed
/// or averaged over the cases, the judge's average per criterion; then one line per case.
/// </summary>
public static class BenchComparison
{
    public static string Markdown(IReadOnlyList<BenchResult> results, Language l)
    {
        var culture = l.Culture();
        string N(double value) => value.ToString("0.##", culture);
        string Score(IEnumerable<int?> scores)
        {
            var values = scores.OfType<int>().ToList();
            return values.Count == 0 ? "—" : N(values.Average());
        }
        var md = new StringBuilder();
        md.AppendLine(l.Pick("# Banc d'évaluation du MJ", "# GM evaluation bench")).AppendLine();
        if (results.Count == 0)
        {
            md.AppendLine(l.Pick("Aucun résultat.", "No result."));
            return md.ToString();
        }
        var criteria = JudgeRubric.Criteria;
        md.AppendLine(l.Pick("## Par modèle et version du prompt", "## By model and prompt version")).AppendLine();
        md.AppendLine("| " + l.Pick("Modèle", "Model") + " | " + l.Pick("Empreinte", "Fingerprint") + " | " + l.Pick("Cas", "Cases")
            + " | " + l.Pick("Rejets / 10 entrées", "Rejections / 10 inputs") + " | " + l.Pick("Filets", "Nets") + " | " + l.Pick("Replis", "Fallbacks")
            + " | " + l.Pick("Actions refusées", "Refused actions") + " | " + l.Pick("Scènes", "Scenes") + " | " + l.Pick("Récompenses perdues", "Rewards lost")
            + " | " + l.Pick("Échecs du modèle", "Model failures") + " | " + l.Pick("Médiane (s)", "Median (s)") + " | " + l.Pick("Juge", "Judge")
            + string.Concat(criteria.Select(c => $" | {c.Name[l]}")) + " |");
        md.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|" + string.Concat(criteria.Select(_ => "---:|")));
        foreach (var group in results.GroupBy(r => (r.Model, r.Fingerprint)).OrderBy(g => g.Key.Model, StringComparer.Ordinal).ThenBy(g => g.Key.Fingerprint, StringComparer.Ordinal))
        {
            var runs = group.ToList();
            var m = runs.Select(r => r.Metrics).ToList();
            int inputs = m.Sum(x => x.Inputs);
            int rejected = m.Sum(x => x.RejectedAnswers);
            var judged = runs.Where(r => r.Verdict is not null).ToList();
            md.AppendLine($"| {Cell(group.Key.Model)} | `{group.Key.Fingerprint}` | {runs.Count} | {N(inputs == 0 ? 0 : rejected * 10.0 / inputs)} | {m.Sum(x => x.Nets.Values.Sum())} | {m.Sum(x => x.Fallbacks)} | "
                + $"{m.Sum(x => x.RefusedActions)} | {m.Sum(x => x.ScenesReached)} | {m.Sum(x => x.RewardsForgone)} | {m.Sum(x => x.FailedCalls)} | {N(Median(m.Select(x => x.MedianSeconds)))} | "
                + $"{(judged.Count == 0 ? "—" : N(judged.Average(r => r.Verdict!.Average)))}"
                + string.Concat(criteria.Select(c => $" | {Score(judged.Select(r => r.Verdict!.ScoreOf(c.Id)))}")) + " |");
        }
        md.AppendLine();

        md.AppendLine(l.Pick("## Par cas", "## By case")).AppendLine();
        md.AppendLine("| " + l.Pick("Cas", "Case") + " | " + l.Pick("Modèle", "Model") + " | " + l.Pick("Empreinte", "Fingerprint") + " | " + l.Pick("Arrêt", "Stop")
            + " | " + l.Pick("Entrées", "Inputs") + " | " + l.Pick("Rejets", "Rejections") + " | " + l.Pick("Filets (détail)", "Nets (detail)")
            + " | " + l.Pick("Refusées", "Refused") + " | " + l.Pick("Scènes", "Scenes") + " | " + l.Pick("Récompenses perdues", "Rewards lost")
            + " | " + l.Pick("Mort", "Died") + " | " + l.Pick("Juge", "Judge") + " | " + l.Pick("Date", "Date") + " |");
        md.AppendLine("|---|---|---|---|---:|---:|---|---:|---:|---:|---|---:|---|");
        foreach (var r in results.OrderBy(r => r.Case, StringComparer.Ordinal).ThenBy(r => r.Model, StringComparer.Ordinal).ThenBy(r => r.Date))
        {
            var m = r.Metrics;
            // Prompts shortened to fit the model's context, or cut by its server: shown with the nets (same column, rare).
            var nets = string.Join(", ", m.Nets.Where(n => n.Value > 0).Select(n => $"{n.Key} {n.Value}")
                .Concat(m.PromptsTrimmed > 0 ? [$"promptTrimmed {m.PromptsTrimmed}"] : [])
                .Concat(m.PromptsTruncated > 0 ? [$"promptTruncated {m.PromptsTruncated}"] : []));
            md.AppendLine($"| {r.Case} | {Cell(r.Model)} | `{r.Fingerprint}` | {m.Stop} | {m.Inputs} | {m.RejectedAnswers} | {(nets.Length == 0 ? "—" : nets)} | {m.RefusedActions} | "
                + $"{m.ScenesReached}{(m.GeneratedScenes > 0 ? l.Pick($" (+{m.GeneratedScenes} écrite{(m.GeneratedScenes > 1 ? "s" : "")}{(m.BackOnScript ? ", retour" : "")})", $" (+{m.GeneratedScenes} written{(m.BackOnScript ? ", back" : "")})") : "")} | {m.RewardsForgone} | {(m.Died ? l.Pick("oui", "yes") : l.Pick("non", "no"))} | "
                + $"{(r.Verdict is { } v ? N(v.Average) : r.JudgeError is not null ? "!" : "—")} | {r.Date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} |");
        }
        md.AppendLine();

        var verdicts = results.Where(r => r.Verdict is not null).OrderBy(r => r.Case, StringComparer.Ordinal).ThenBy(r => r.Model, StringComparer.Ordinal).ToList();
        if (verdicts.Count > 0)
        {
            md.AppendLine(l.Pick("## Avis du juge", "## The judge's views")).AppendLine();
            foreach (var r in verdicts)
            {
                md.AppendLine($"### {r.Case} — {r.Model} (`{r.Fingerprint}`)").AppendLine();
                md.AppendLine(r.Verdict!.Summary).AppendLine();
                foreach (var score in r.Verdict.Scores)
                {
                    var name = criteria.FirstOrDefault(c => c.Id == score.Criterion)?.Name[l] ?? score.Criterion;
                    md.AppendLine($"- **{name}** {score.Score}/{JudgeRubric.MaxScore} — {Cell(score.Comment)}" + (score.Quote.Length > 0 ? $" « {Cell(score.Quote)} »" : ""));
                }
                md.AppendLine();
            }
        }
        return md.ToString();
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0)
            return 0;
        int middle = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    private static string Cell(string text) => text.Replace("\r", "").Replace("\n", " ").Replace("|", "\\|");
}
