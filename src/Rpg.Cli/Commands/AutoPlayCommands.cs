using System.Globalization;
using System.Text;
using Rpg.Cli.Abstractions;
using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Cli.Commands;

/// <summary>
/// rpg play auto: games played without a human (<see cref="AutoPlayer"/>), one character or a batch, with a report per game
/// (Markdown + JSON in "&lt;saves&gt;/&lt;system&gt;/games/reports") and a summary table for a batch.
/// </summary>
internal static class AutoPlayCommands
{
    /// <summary>One game of a batch, for the summary table.</summary>
    private sealed record RunResult(string Character, string GameId, AutoPlayReport Report, string ReportPath);

    public static async Task<int> RunAsync(CliContext context, ICliModule module, IGameRules rules, GameRepository repository)
    {
        var (cli, l) = (context.Args, context.Language);
        if (cli.HasFlag("no-suggestions"))
            Console.Error.WriteLine(l.Pick(
                "Attention : sans propositions du MJ (--no-suggestions), le joueur automatique n'envoie que les « restes » et une entrée générique.",
                "Warning: without the GM's suggestions (--no-suggestions), the automatic player only sends what was left for later and a generic input."));
        var script = cli.Get("script") is { } path ? ScenarioScript.Load(path) : null;
        var reports = Path.Combine(context.SavesDirectory, "reports");
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            var positional = cli.Positional.ElementAtOrDefault(2);
            var resume = string.Equals(positional, "continue", StringComparison.OrdinalIgnoreCase)
                ? cli.Positional.ElementAtOrDefault(3) ?? throw new LocalizedException("Partie manquante : rpg play auto continue <partie>.", "Missing game: rpg play auto continue <game>.")
                : cli.Get("continue");
            if (resume is not null)
            {
                var result = await RunGameAsync(repository.Find(resume), rules, repository, reports, cli, l, script, cli.Get("report"), cancellation.Token);
                return ExitCode([result]);
            }

            var names = cli.Get("characters") is { } list
                ? list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                : [positional ?? throw new LocalizedException(
                    "Personnage manquant : rpg play auto <personnage> ou --characters A,B,C.", "Missing character: rpg play auto <character> or --characters A,B,C.")];
            bool batch = names.Length > 1;
            // The same seed for every character of a batch: their games differ only by the character.
            var seed = cli.GetULong("seed") ?? (ulong)Random.Shared.NextInt64();
            var library = new SettingLibrary(rules, context.Store);
            var results = new List<RunResult>();
            foreach (var name in names)
            {
                if (cancellation.IsCancellationRequested)
                    break;
                var character = module.LoadCharacter(context, name);
                var (setting, adventure) = library.Setup(cli.Get("world"), cli.Get("campaign"), cli.Get("adventure") ?? script?.Adventure);
                if (cli.Get("quest") is not null)
                    (setting, adventure) = QuestCommands.Fill(cli, rules, setting, [character, .. PlayCommands.Companions(context, module, cli, name).Select(c => c.Character)], seed);
                var title = !batch && cli.Get("title") is { } given ? given : l.Pick($"{character.Name} auto", $"{character.Name} auto");
                var session = GameSession.Create(repository.NewId(title), title, rules, character, l, seed, cli.Get("premise") ?? script?.Premise, adventure, setting,
                    PlayCommands.Companions(context, module, cli, name), PlayCommands.NewGameOptions(cli));
                // Saved before the first GM call: the automatic player starts from the save (and the world tools read it).
                repository.Save(session);
                var reportPath = batch ? cli.Get("report") is { } directory ? Path.Combine(directory, session.Id) : null : cli.Get("report");
                results.Add(await RunGameAsync(session, rules, repository, reports, cli, l, script, reportPath, cancellation.Token));
                // The model failed again and again (server down, usage limit): the next characters would fail the same way.
                if (results[^1].Report.Stop?.Reason is AutoPlayStopReason.ModelFailures)
                    break;
            }
            if (batch)
                PrintBatch(results, reports, cli, l);
            return ExitCode(results);
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
    }

    private static int ExitCode(IEnumerable<RunResult> results) =>
        results.Any(r => r.Report.Stop?.Reason is AutoPlayStopReason.Error) ? 1 : 0;

    /// <summary>"&lt;saves&gt;/&lt;system&gt;/reports/&lt;id&gt;" (without extension) unless a path is given.</summary>
    private static string ReportBase(string reports, string gameId, string? requested)
    {
        if (requested is null)
            return Path.Combine(reports, gameId);
        var extension = Path.GetExtension(requested);
        return extension is ".md" or ".json" ? requested[..^extension.Length] : requested;
    }

    private static async Task<RunResult> RunGameAsync(GameSession session, IGameRules rules, GameRepository repository, string reports, CliArgs cli, Language l,
        ScenarioScript? script, string? reportPath, CancellationToken cancellationToken)
    {
        var models = await PlayCommands.CreateModelsAsync(session, rules, cli, l, script);
        var engineOptions = PlayCommands.EngineOptions(cli, script, models.WorldTools, models.Kind);
        var basePath = ReportBase(reports, session.Id, reportPath);
        var report = AutoPlayReportWriter.Load(basePath) ?? new AutoPlayReport
        {
            GameId = session.Id,
            Title = session.Title,
            SystemId = session.SystemId,
            Language = session.Language,
            Seed = session.Seed,
            Character = rules.LoadCharacter(session.Character).Name,
            Setting = SettingLabel(session, l),
        };
        report.Model = models.Label;
        var recorder = new AutoPlayRecorder(report, engineOptions.MaxCorrections);
        var recorded = recorder.Record(new Rpg.AI.ModelSet(models.Provider, models.Summarizer, keyMoments: models.KeyMoments));
        var options = new AutoPlayerOptions
        {
            MaxInputs = cli.GetInt("max-inputs", new AutoPlayerOptions().MaxInputs),
            Quests = cli.GetInt("quests", new AutoPlayerOptions().Quests),
            MaxConsecutiveFailures = cli.GetInt("max-failures", new AutoPlayerOptions().MaxConsecutiveFailures),
            ForceProgressAfter = cli.GetInt("force-progress", new AutoPlayerOptions().ForceProgressAfter),
        };
        var player = new AutoPlayer(() =>
            {
                var engine = new GameEngine(repository.Find(session.Id), rules, recorded, engineOptions);
                // The game master without a model reads the engine it answers.
                if (models.Provider is Rpg.Game.GameMaster.WalkthroughGameMaster walkthrough)
                    walkthrough.Engine = engine;
                return engine;
            },
            repository.Save, new SuggestionPolicy(session.Seed, cli.HasFlag("vary")), recorder, options);
        player.StepPlayed = step => PrintStep(step, l);
        player.ReportChanged = () => AutoPlayReportWriter.Save(report, player.Engine?.Session, basePath);

        Console.WriteLine($"══ {session.Title} ══");
        Console.WriteLine(l.Pick(
            $"{report.Character} — partie « {session.Id} », graine {session.Seed}, modèle {models.Label}, {options.MaxInputs} entrées au plus",
            $"{report.Character} — game \"{session.Id}\", seed {session.Seed}, model {models.Label}, at most {options.MaxInputs} inputs"));
        Console.WriteLine(l.Pick($"Rapport : {basePath}.md (Ctrl+C pour arrêter)", $"Report: {basePath}.md (Ctrl+C to stop)"));
        Console.WriteLine();

        var stop = await player.RunAsync(cancellationToken);
        AutoPlayReportWriter.Save(report, player.Engine?.Session, basePath);
        var summary = report.Summary!;
        Console.WriteLine();
        Console.WriteLine(l.Pick("Arrêt : ", "Stopped: ") + AutoPlayReportWriter.StopName(stop.Reason, l) + (stop.Detail.Length > 0 ? $" — {stop.Detail}" : ""));
        Console.WriteLine(l.Pick(
            $"{summary.Inputs} entrées, {summary.Calls} appels (médiane {Seconds(summary.MedianSeconds, l)}), {summary.RejectedAnswers} réponses rejetées, {summary.ScenesReached} scènes, {summary.AdventuresCompleted} aventures terminées, {summary.Fights} combats.",
            $"{summary.Inputs} inputs, {summary.Calls} calls (median {Seconds(summary.MedianSeconds, l)}), {summary.RejectedAnswers} rejected answers, {summary.ScenesReached} scenes, {summary.AdventuresCompleted} adventures completed, {summary.Fights} fights."));
        Console.WriteLine(l.Pick($"Rapport : {basePath}.md — reprendre : rpg play auto continue {session.Id}", $"Report: {basePath}.md — resume: rpg play auto continue {session.Id}"));
        Console.WriteLine();
        return new RunResult(report.Character, session.Id, report, basePath + ".md");
    }

    private static string SettingLabel(GameSession session, Language l)
    {
        var parts = new List<string>();
        if (session.Setting?.Campaign is { } campaign)
            parts.Add(l.Pick("campagne ", "campaign ") + campaign.Id);
        else if (session.Setting?.World is { } world)
            parts.Add(l.Pick("monde ", "world ") + world.Id);
        if (session.Adventure is { } progress)
            parts.Add(l.Pick("aventure ", "adventure ") + progress.AdventureId);
        return parts.Count == 0 ? l.Pick("partie libre", "free play") : string.Join(", ", parts);
    }

    private static string Seconds(double value, Language l) => value.ToString("0.#", l.Culture()) + " s";

    private static void PrintStep(AutoPlayStep step, Language l)
    {
        if (step.Kind is "input" or "progress" && step.Input is { } input)
            Console.WriteLine($"> {input.Text}   [{input.Source}]");
        if (step.Error is { } error)
            Console.Error.WriteLine(l.Pick("Erreur du modèle : ", "Model error: ") + error[l] + l.Pick(" — tour rejoué depuis la sauvegarde.", " — turn replayed from the save."));
        if (step.Outcome is { } outcome)
            PlayCommands.Print(outcome, l);
    }

    /// <summary>One line per game of the batch, on the console and in "batch-&lt;date&gt;.md".</summary>
    private static void PrintBatch(IReadOnlyList<RunResult> results, string reports, CliArgs cli, Language l)
    {
        var culture = l.Culture();
        var md = new StringBuilder();
        md.AppendLine(l.Pick("# Parties automatiques", "# Automatic games")).AppendLine();
        md.AppendLine(l.Pick(
            "| Personnage | Partie | Arrêt | Entrées | Scènes | Aventures terminées | Combats | Niveaux | Rejets / 10 entrées | Médiane (s) | Prompt max | Rapport |",
            "| Character | Game | Stop | Inputs | Scenes | Adventures completed | Fights | Levels | Rejections / 10 inputs | Median (s) | Max prompt | Report |"));
        md.AppendLine("|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|");
        foreach (var result in results)
        {
            var s = AutoPlaySummary.Of(result.Report);
            var stop = result.Report.Stop is { } st ? AutoPlayReportWriter.StopName(st.Reason, l) : "—";
            md.AppendLine($"| {result.Character} | {result.GameId} | {stop} | {s.Inputs} | {s.ScenesReached} | {s.AdventuresCompleted} | {s.Fights} | {s.LevelUps} | " +
                $"{s.CorrectionsPer10Inputs.ToString("0.##", culture)} | {s.MedianSeconds.ToString("0.##", culture)} | {s.MaxPromptCharacters} | {Path.GetFileName(result.ReportPath)} |");
        }
        var directory = cli.Get("report") ?? reports;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"batch-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.md");
        File.WriteAllText(path, md.ToString());
        Console.WriteLine(md.ToString());
        Console.WriteLine(l.Pick($"Tableau : {path}", $"Table: {path}"));
    }
}
