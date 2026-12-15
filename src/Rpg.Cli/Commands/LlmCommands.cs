using System.Diagnostics;
using Rpg.AI;
using Rpg.Cli.Abstractions;
using Rpg.Localization;

namespace Rpg.Cli.Commands;

public static class LlmCommands
{
    public static int ListPresets(Language language)
    {
        foreach (var preset in LlmPresets.All)
        {
            var location = preset.IsLocal ? language.Pick("local", "local") : language.Pick("en ligne", "online");
            var key = preset.RequiresApiKey ? language.Pick(", clé d’API requise", ", API key required") : "";
            Console.WriteLine($"{preset.Id,-12} {preset.DisplayName,-18} {preset.BaseUrl,-32} ({location}{key})");
        }
        return 0;
    }

    public static async Task<int> PingAsync(CliArgs cli, Language language)
    {
        var (provider, options) = CreateProvider(cli);
        Console.WriteLine(language.Pick($"Connexion à {options.BaseUrl}…", $"Connecting to {options.BaseUrl}…"));
        var models = await provider.ListModelsAsync();
        Console.WriteLine(models.Count == 0
            ? language.Pick("Connecté, mais aucun modèle n’est disponible.", "Connected, but no model is available.")
            : language.Pick($"Connecté. {models.Count} modèle(s) :", $"Connected. {models.Count} model(s):"));
        foreach (var model in models)
            Console.WriteLine($"  - {model}");
        return 0;
    }

    public static async Task<int> ChatAsync(CliArgs cli, Language language)
    {
        var message = cli.Positional.ElementAtOrDefault(2) ?? throw new LocalizedException("Message manquant.", "Missing message.");
        var (provider, options) = await CreateChatProviderAsync(cli);

        var messages = new List<LlmMessage>();
        if (cli.Get("system-prompt") is { } system)
            messages.Add(LlmMessage.System(system));
        messages.Add(LlmMessage.User(message));
        var request = new LlmRequest(messages);

        Console.WriteLine($"[{options.Model} @ {options.BaseUrl}]");
        var stopwatch = Stopwatch.StartNew();
        if (cli.HasFlag("stream"))
        {
            await foreach (var chunk in provider.StreamAsync(request))
                Console.Write(chunk);
            Console.WriteLine();
            Console.WriteLine($"[{stopwatch.Elapsed.TotalSeconds.ToString("F1", language.Culture())} s]");
        }
        else
        {
            var response = await provider.CompleteAsync(request);
            Console.WriteLine(response.Content);
            var usage = response.Usage is { } u
                ? language.Pick($", {u.PromptTokens} tokens en entrée / {u.CompletionTokens} en sortie", $", {u.PromptTokens} input / {u.CompletionTokens} output tokens")
                : "";
            Console.WriteLine($"[{stopwatch.Elapsed.TotalSeconds.ToString("F1", language.Culture())} s{usage}]");
        }
        return 0;
    }

    /// <summary>Provider with a model: --model, else RPG_LLM_MODEL, else the server's first chat model.</summary>
    public static async Task<(ILlmProvider Provider, LlmProviderOptions Options)> CreateChatProviderAsync(CliArgs cli)
    {
        var (provider, options) = CreateProvider(cli);
        if (!string.IsNullOrWhiteSpace(options.Model))
            return (provider, options);
        // The Anthropic API lists every model of the account: the current default is taken instead of the first one.
        if (options.Kind == LlmProviderKind.Anthropic)
            return CreateProvider(cli, AnthropicProvider.DefaultModel);
        // Codex lists no model: without one, its own default model answers.
        if (options.Kind == LlmProviderKind.Codex)
            return (provider, options);

        var models = await provider.ListModelsAsync();
        // Servers such as LM Studio also list embedding models, which cannot chat.
        var first = models.FirstOrDefault(m => !m.Contains("embed", StringComparison.OrdinalIgnoreCase)) ?? throw new LlmException(
            "Aucun modèle disponible sur le serveur ; précisez --model.", "No model available on the server; use --model.");
        return CreateProvider(cli, first);
    }

    /// <summary>
    /// Model for scene summaries: --summary-model (and optionally --summary-url, else the GM's server and key);
    /// null to use the game master's model.
    /// </summary>
    public static ILlmProvider? CreateSummaryProvider(CliArgs cli, LlmProviderOptions gameMaster)
    {
        if (cli.Get("summary-model") is not { } model)
            return null;
        var options = gameMaster with { Model = model, BaseUrl = cli.Get("summary-url") ?? gameMaster.BaseUrl };
        return LlmProviderFactory.Create(options, new HttpClient());
    }

    /// <summary>
    /// Model for the key moments of a game (start of a scene, a fight told, the end of an adventure): --key-model (and
    /// optionally --key-url, else the GM's server and key); null to use the game master's model throughout.
    /// </summary>
    public static ILlmProvider? CreateKeyMomentsProvider(CliArgs cli, LlmProviderOptions gameMaster)
    {
        if (cli.Get("key-model") is not { } model)
            return null;
        var options = gameMaster with { Model = model, BaseUrl = cli.Get("key-url") ?? gameMaster.BaseUrl };
        return LlmProviderFactory.Create(options, new HttpClient());
    }

    /// <summary>
    /// The judge's model of the evaluation bench: --judge-preset, --judge-model, --judge-url, --judge-key, --judge-timeout
    /// (each missing one taken from the GM's options); null when neither --judge-preset nor --judge-model is given.
    /// </summary>
    public static async Task<(ILlmProvider Provider, LlmProviderOptions Options)?> CreateJudgeProviderAsync(CliArgs cli)
    {
        if (cli.Get("judge-preset") is null && cli.Get("judge-model") is null)
            return null;
        var (provider, options) = CreateProvider(cli, prefix: "judge-");
        if (!string.IsNullOrWhiteSpace(options.Model) || options.Kind == LlmProviderKind.Codex)
            return (provider, options);
        if (options.Kind == LlmProviderKind.Anthropic)
            return CreateProvider(cli, AnthropicProvider.DefaultModel, "judge-");
        var models = await provider.ListModelsAsync();
        var first = models.FirstOrDefault(m => !m.Contains("embed", StringComparison.OrdinalIgnoreCase)) ?? throw new LlmException(
            "Aucun modèle disponible pour le juge ; précisez --judge-model.", "No model available for the judge; use --judge-model.");
        return CreateProvider(cli, first, "judge-");
    }

    /// <param name="prefix">Options of another model than the GM's ("judge-": --judge-preset…), each falling back to the GM's.</param>
    private static (ILlmProvider Provider, LlmProviderOptions Options) CreateProvider(CliArgs cli, string? modelOverride = null, string prefix = "")
    {
        string? Get(string name) => (prefix.Length > 0 ? cli.Get(prefix + name) : null) ?? cli.Get(name);
        var presetId = Get("preset") ?? LlmPresets.Ollama.Id;
        var preset = LlmPresets.Find(presetId) ?? throw new LocalizedException(
            $"Preset inconnu : {presetId}. Voir « rpg llm presets ».", $"Unknown preset: {presetId}. See \"rpg llm presets\".");
        // Another preset than the GM's: the GM's URL and model do not apply to it.
        bool samePreset = prefix.Length == 0 || cli.Get(prefix + "preset") is null || cli.Get(prefix + "preset") == cli.Get("preset");
        string? Own(string name) => prefix.Length > 0 && !samePreset ? cli.Get(prefix + name) : Get(name);
        var options = new LlmProviderOptions
        {
            Kind = preset.Kind,
            BaseUrl = Own("url") ?? preset.BaseUrl,
            Model = modelOverride ?? (prefix.Length > 0 ? cli.Get(prefix + "model") : null) ?? (samePreset ? cli.Get("model") ?? Environment.GetEnvironmentVariable("RPG_LLM_MODEL") : null) ?? "",
            ApiKey = Own("key") ?? Environment.GetEnvironmentVariable("RPG_LLM_API_KEY"),
            Timeout = TimeSpan.FromSeconds(int.TryParse(Get("timeout"), out var seconds) ? seconds : 300),
        };
        return (LlmProviderFactory.Create(options, new HttpClient()), options);
    }
}
