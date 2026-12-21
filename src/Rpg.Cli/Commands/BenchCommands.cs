using System.Globalization;
using System.Text;
using Rpg.AI;
using Rpg.Cli.Abstractions;
using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Game.Evaluation;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Cli.Commands;

/// <summary>
/// rpg bench list | run &lt;case|all&gt; | judge | compare: the GM evaluation bench (<see cref="BenchRunner"/>). Cases are read
/// from <c>systems/*/bench/*.json</c> of the repository, the English cases (or --cases &lt;folder|file&gt;: the French ones are in
/// <c>systems/Srd521/bench/fr</c>, played only when asked); results go to
/// "&lt;saves&gt;/&lt;system&gt;/bench/&lt;fingerprint&gt;/&lt;model&gt;/&lt;case&gt;.json" (or --out), with the game and its report beside.
/// </summary>
internal static class BenchCommands
{
    public static async Task<int> RunAsync(CliContext context, ICliModule module)
    {
        var (cli, l) = (context.Args, context.Language);
        var rules = module.GameRules ?? throw new LocalizedException(LocalizedText.Create(x => x.Pick(
            $"Le système {context.System.Name[x]} ne peut pas encore être joué.", $"The {context.System.Name[x]} system cannot be played yet.")));
        var output = cli.Get("out") ?? Path.Combine(CliOptions.SavesDirectory(cli), rules.SystemId, "bench");
        switch (cli.Positional.ElementAtOrDefault(1)?.ToLowerInvariant())
        {
            case "list":
                foreach (var (bench, path) in Cases(cli, rules.SystemId))
                    Console.WriteLine($"{bench.Id,-28} [{bench.LanguageCode}] {bench.Title} — {bench.Inputs.Count} {l.Pick("entrées", "inputs")} ({Path.GetFileName(path)})"
                        + (bench.Description.Length > 0 ? $"\n    {bench.Description}" : ""));
                return 0;
            case "run":
                return await RunCasesAsync(context, rules, output);
            case "judge":
                return await JudgeAsync(context, rules, output);
            case "compare":
            {
                var results = Results(output, cli.Get("fingerprint"), cli.Get("model"));
                var markdown = BenchComparison.Markdown(results, l);
                var path = cli.Get("report") ?? Path.Combine(output, $"compare-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.md");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                File.WriteAllText(path, markdown);
                Console.WriteLine(markdown);
                Console.WriteLine(l.Pick($"Tableau : {path}", $"Table: {path}"));
                return 0;
            }
            default:
                throw new LocalizedException("Sous-commande attendue : list, run, judge ou compare.", "Expected subcommand: list, run, judge or compare.");
        }
    }

    private static async Task<int> RunCasesAsync(CliContext context, IGameRules rules, string output)
    {
        var (cli, l) = (context.Args, context.Language);
        var target = cli.Positional.ElementAtOrDefault(2)
            ?? throw new LocalizedException("Cas manquant : rpg bench run <cas|all>.", "Missing case: rpg bench run <case|all>.");
        var all = Cases(cli, rules.SystemId);
        var cases = target.Equals("all", StringComparison.OrdinalIgnoreCase) ? all
            : [all.FirstOrDefault(c => c.Case.Id.Equals(target, StringComparison.OrdinalIgnoreCase)) is { Case: not null } found ? found
                : throw new LocalizedException($"Cas inconnu : « {target} » (rpg bench list).", $"Unknown case: \"{target}\" (rpg bench list).")];
        if (cases.Count == 0)
            throw new LocalizedException("Aucun cas de banc pour ce système.", "No bench case for this system.");

        // The models: the GM's (or a game master without a model), the summarizer's, the judge's.
        WalkthroughGameMaster? walkthrough = null;
        ILlmProvider gm;
        ILlmProvider? summarizer = null;
        LlmProviderKind? kind = null;
        string label;
        if (string.Equals(cli.Get("llm"), WalkthroughGameMaster.Name, StringComparison.OrdinalIgnoreCase))
        {
            gm = walkthrough = new WalkthroughGameMaster();
            label = WalkthroughGameMaster.Name;
        }
        else
        {
            var (provider, options) = await LlmCommands.CreateChatProviderAsync(cli);
            kind = options.Kind;
            gm = provider;
            summarizer = LlmCommands.CreateSummaryProvider(cli, options);
            label = $"{options.Model} @ {PresetName(cli)}" + (summarizer is null ? "" : $" + {cli.Get("summary-model")}");
        }
        var judge = await LlmCommands.CreateJudgeProviderAsync(cli);
        var judgeLabel = judge is { } j ? $"{j.Options.Model} @ {cli.Get("judge-preset") ?? PresetName(cli)}" : null;
        var models = new ModelSet(gm, summarizer, judge: judge?.Provider);

        var runner = new BenchRunner(rules, context.Store)
        {
            EngineCreated = engine =>
            {
                if (walkthrough is not null)
                    walkthrough.Engine = engine;
            },
            StepPlayed = step =>
            {
                if (step.Kind == "input" && step.Input is { } input)
                    Console.WriteLine($"> {input.Text}   [{input.Source}]");
                if (step.Error is { } error)
                    Console.Error.WriteLine(l.Pick("Erreur du modèle : ", "Model error: ") + error[l]);
            },
            EngineOptions = PlayCommands.EngineOptions(cli, null, [], kind),
        };
        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, e) =>
        {
            e.Cancel = true;
            cancellation.Cancel();
        };
        Console.CancelKeyPress += cancel;
        var results = new List<BenchResult>();
        try
        {
            foreach (var (bench, path) in cases)
            {
                if (cancellation.IsCancellationRequested)
                    break;
                Console.WriteLine($"══ {bench.Id} — {bench.Title} ({Path.GetFileName(path)}) ══");
                var run = await runner.RunAsync(bench, models, label, judge is not null, judgeLabel, cancellation.Token);
                var basePath = Path.Combine(output, run.Result.Fingerprint, Slug(label), bench.Id);
                Save(run, basePath);
                results.Add(run.Result);
                var m = run.Result.Metrics;
                Console.WriteLine(l.Pick(
                    $"→ {m.Inputs} entrées, {m.RejectedAnswers} réponses rejetées, {m.Nets.Values.Sum()} filets, {m.RefusedActions} actions refusées, {m.ScenesReached} scènes, {m.RewardsForgone} récompenses perdues, arrêt : {m.Stop}",
                    $"→ {m.Inputs} inputs, {m.RejectedAnswers} rejected answers, {m.Nets.Values.Sum()} nets, {m.RefusedActions} refused actions, {m.ScenesReached} scenes, {m.RewardsForgone} rewards lost, stop: {m.Stop}")
                    + (m.GeneratedScenes > 0 || bench.GenerateScenes ? l.Pick($", {m.GeneratedScenes} scène(s) écrite(s) hors du cadre, retour au scénario : {(m.BackOnScript ? "oui" : "non")}",
                        $", {m.GeneratedScenes} scene(s) written off the script, back on the script: {(m.BackOnScript ? "yes" : "no")}") : "")
                    + (run.Result.Verdict is { } v ? l.Pick($", juge {v.Average.ToString("0.##", l.Culture())}/5", $", judge {v.Average.ToString("0.##", l.Culture())}/5") : "")
                    + (run.Result.JudgeError is { } e ? l.Pick($" (juge : {e})", $" (judge: {e})") : ""));
                Console.WriteLine(l.Pick($"Résultat : {basePath}.json", $"Result: {basePath}.json"));
                Console.WriteLine();
            }
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }
        if (results.Count > 1)
            Console.WriteLine(BenchComparison.Markdown(results, l));
        Console.WriteLine(l.Pick($"Comparer : rpg bench compare (résultats dans {output})", $"Compare: rpg bench compare (results in {output})"));
        return 0;
    }

    /// <summary>rpg bench judge --judge-preset … [--fingerprint F] [--model M] [--all]: grades saved games again (by default those without grades).</summary>
    private static async Task<int> JudgeAsync(CliContext context, IGameRules rules, string output)
    {
        var (cli, l) = (context.Args, context.Language);
        var judge = await LlmCommands.CreateJudgeProviderAsync(cli)
            ?? throw new LocalizedException("Juge manquant : --judge-preset <id> et/ou --judge-model <id>.", "Missing judge: --judge-preset <id> and/or --judge-model <id>.");
        var judgeLabel = $"{judge.Options.Model} @ {cli.Get("judge-preset") ?? PresetName(cli)}";
        int graded = 0;
        foreach (var path in ResultFiles(output))
        {
            var result = BenchResult.FromJson(File.ReadAllText(path));
            if (Excluded(result, cli.Get("fingerprint"), cli.Get("model")) || (result.Verdict is not null && !cli.HasFlag("all")))
                continue;
            var gamePath = path[..^".json".Length] + ".game.json";
            if (!File.Exists(gamePath))
                continue;
            Console.WriteLine($"{result.Case} — {result.Model} (`{result.Fingerprint}`)");
            var session = GameRepository.Deserialize(File.ReadAllText(gamePath));
            BenchResult updated;
            try
            {
                var verdict = await GmJudge.EvaluateAsync(judge.Provider, session);
                updated = result with { Verdict = verdict, JudgeModel = judgeLabel, JudgeError = null };
                Console.WriteLine(l.Pick($"→ {verdict.Average.ToString("0.##", l.Culture())}/5", $"→ {verdict.Average.ToString("0.##", l.Culture())}/5"));
            }
            catch (LocalizedException ex)
            {
                updated = result with { JudgeModel = judgeLabel, JudgeError = ex.Text[l] };
                Console.Error.WriteLine("→ " + ex.Text[l]);
            }
            File.WriteAllText(path, updated.ToJson());
            graded++;
        }
        Console.WriteLine(l.Pick($"{graded} parties notées.", $"{graded} games graded."));
        _ = rules;
        return 0;
    }

    /// <summary>The result, the game (for a later judgement) and the automatic player's report (Markdown, JSON).</summary>
    private static void Save(BenchRun run, string basePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(basePath)!);
        File.WriteAllText(basePath + ".json", run.Result.ToJson());
        File.WriteAllText(basePath + ".game.json", GameRepository.Serialize(run.Session));
        AutoPlayReportWriter.Save(run.Report, run.Session, basePath + ".report");
    }

    private static IEnumerable<string> ResultFiles(string output) => Directory.Exists(output)
        ? Directory.EnumerateFiles(output, "*.json", SearchOption.AllDirectories)
            .Where(p => !p.EndsWith(".game.json", StringComparison.OrdinalIgnoreCase) && !p.EndsWith(".report.json", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
        : [];

    private static List<BenchResult> Results(string output, string? fingerprint, string? model) =>
        [.. ResultFiles(output).Select(p => BenchResult.FromJson(File.ReadAllText(p))).Where(r => !Excluded(r, fingerprint, model))];

    private static bool Excluded(BenchResult result, string? fingerprint, string? model) =>
        (fingerprint is not null && !result.Fingerprint.StartsWith(fingerprint, StringComparison.OrdinalIgnoreCase))
        || (model is not null && !result.Model.Contains(model, StringComparison.OrdinalIgnoreCase));

    /// <summary>The cases of the system: --cases (a file or a folder), else every "systems/*/bench/*.json" of the repository.</summary>
    private static List<(BenchCase Case, string Path)> Cases(CliArgs cli, string systemId)
    {
        IEnumerable<string> files;
        if (cli.Get("cases") is { } given)
            files = File.Exists(given) ? [given] : Directory.Exists(given) ? Directory.EnumerateFiles(given, "*.json")
                : throw new LocalizedException($"Introuvable : {given}", $"Not found: {given}");
        else
        {
            var root = RepositoryRoot() ?? throw new LocalizedException(
                "Dépôt introuvable (Rpg.slnx) : précisez --cases <dossier>.", "Repository not found (Rpg.slnx): use --cases <folder>.");
            var systems = Path.Combine(root, "systems");
            files = Directory.Exists(systems)
                ? Directory.EnumerateDirectories(systems).Select(d => Path.Combine(d, "bench")).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, "*.json"))
                : [];
        }
        return [.. files.Order(StringComparer.Ordinal).Select(f => (Case: BenchCase.Load(f), Path: f)).Where(c => c.Case.System == systemId)];
    }

    private static string? RepositoryRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "Rpg.slnx")))
                    return directory.FullName;
        return null;
    }

    private static string PresetName(CliArgs cli) => cli.Get("preset") ?? cli.Get("url") ?? LlmPresets.Ollama.Id;

    /// <summary>A folder name for a model label ("qwen3-14b @ lmstudio" → "qwen3-14b-lmstudio").</summary>
    private static string Slug(string label)
    {
        var sb = new StringBuilder();
        foreach (var c in label.ToLowerInvariant())
            sb.Append(char.IsLetterOrDigit(c) || c is '.' or '_' ? c : '-');
        var slug = string.Join('-', sb.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
        return slug.Length == 0 ? "model" : slug.Length > 60 ? slug[..60] : slug;
    }
}
