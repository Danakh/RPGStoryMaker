using System.Diagnostics;
using System.Text;
using Rpg.AI;
using Rpg.Cli;
using Rpg.Rules.Dice;

Console.OutputEncoding = Encoding.UTF8;

const string Usage = """
    Usage :
      rpg roll <expression> [--adv | --dis] [--seed N] [--count N]
          Lance des dés. Ex. : rpg roll 1d20+5 --adv ; rpg roll 4d6kh3 --count 6

      rpg llm presets
          Liste les serveurs LLM préconfigurés.

      rpg llm ping [options LLM]
          Vérifie la connexion au serveur LLM et liste ses modèles.

      rpg llm chat "<message>" [--system "<prompt>"] [--stream] [options LLM]
          Envoie un message au modèle. Sans --model, le premier modèle du serveur est utilisé.

    Options LLM :
      --preset <id>      ollama (défaut), lmstudio, llamacpp, openrouter, openai
      --url <url>        URL de base de l'API compatible OpenAI (remplace le preset)
      --model <id>       Modèle (ou variable RPG_LLM_MODEL)
      --key <clé>        Clé d'API (ou variable RPG_LLM_API_KEY)
      --timeout <s>      Délai max en secondes (défaut 300)
    """;

var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "adv", "dis", "stream", "help" };

try
{
    var cli = new CliArgs(args, flags);
    if (cli.HasFlag("help") || cli.Positional.Count == 0)
    {
        Console.WriteLine(Usage);
        return 0;
    }

    return (cli.Positional[0].ToLowerInvariant(), cli.Positional.ElementAtOrDefault(1)?.ToLowerInvariant()) switch
    {
        ("roll", _) => Roll(cli),
        ("llm", "presets") => ListPresets(),
        ("llm", "ping") => await PingAsync(cli),
        ("llm", "chat") => await ChatAsync(cli),
        _ => Fail($"Commande inconnue : {string.Join(' ', cli.Positional)}\n\n{Usage}"),
    };
}
catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException or LlmException)
{
    return Fail(ex.Message);
}

static int Roll(CliArgs cli)
{
    var expression = cli.Positional.ElementAtOrDefault(1) ?? throw new ArgumentException("Expression de dés manquante.");
    if (cli.HasFlag("adv") && cli.HasFlag("dis"))
        throw new ArgumentException("--adv et --dis sont incompatibles.");
    var mode = cli.HasFlag("adv") ? RollMode.Advantage : cli.HasFlag("dis") ? RollMode.Disadvantage : RollMode.Normal;

    var seed = cli.GetULong("seed");
    var roller = new DiceRoller(seed is { } s ? new SeededRandomSource(s) : SeededRandomSource.CreateRandom());
    var parsed = DiceExpression.Parse(expression);

    int count = cli.GetInt("count", 1);
    for (int i = 0; i < count; i++)
    {
        var result = roller.Roll(parsed, mode);
        var natural = result.NaturalD20 switch
        {
            20 => "  ← 20 naturel !",
            1 => "  ← 1 naturel !",
            _ => "",
        };
        Console.WriteLine(result.Describe() + natural);
    }
    return 0;
}

static int ListPresets()
{
    foreach (var preset in LlmPresets.All)
        Console.WriteLine($"{preset.Id,-12} {preset.DisplayName,-28} {preset.BaseUrl}{(preset.RequiresApiKey ? "  (clé d'API requise)" : "")}");
    return 0;
}

static async Task<int> PingAsync(CliArgs cli)
{
    var (provider, options) = CreateProvider(cli);
    Console.WriteLine($"Connexion à {options.BaseUrl}…");
    var models = await provider.ListModelsAsync();
    Console.WriteLine(models.Count == 0 ? "Connecté, mais aucun modèle n'est disponible." : $"Connecté. {models.Count} modèle(s) :");
    foreach (var model in models)
        Console.WriteLine($"  - {model}");
    return 0;
}

static async Task<int> ChatAsync(CliArgs cli)
{
    var message = cli.Positional.ElementAtOrDefault(2) ?? throw new ArgumentException("Message manquant.");
    var (provider, options) = CreateProvider(cli);

    if (string.IsNullOrWhiteSpace(options.Model))
    {
        var models = await provider.ListModelsAsync();
        var first = models.FirstOrDefault() ?? throw new LlmException("Aucun modèle disponible sur le serveur ; précisez --model.");
        (provider, options) = CreateProvider(cli, first);
    }

    var messages = new List<LlmMessage>();
    if (cli.Get("system") is { } system)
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
        Console.WriteLine($"[{stopwatch.Elapsed.TotalSeconds:F1} s]");
    }
    else
    {
        var response = await provider.CompleteAsync(request);
        Console.WriteLine(response.Content);
        var usage = response.Usage is { } u ? $", {u.PromptTokens} tokens en entrée / {u.CompletionTokens} en sortie" : "";
        Console.WriteLine($"[{stopwatch.Elapsed.TotalSeconds:F1} s{usage}]");
    }
    return 0;
}

static (ILlmProvider Provider, LlmProviderOptions Options) CreateProvider(CliArgs cli, string? modelOverride = null)
{
    var presetId = cli.Get("preset") ?? LlmPresets.Ollama.Id;
    var preset = LlmPresets.Find(presetId) ?? throw new ArgumentException($"Preset inconnu : {presetId}. Voir « rpg llm presets ».");
    var options = new LlmProviderOptions
    {
        BaseUrl = cli.Get("url") ?? preset.BaseUrl,
        Model = modelOverride ?? cli.Get("model") ?? Environment.GetEnvironmentVariable("RPG_LLM_MODEL") ?? "",
        ApiKey = cli.Get("key") ?? Environment.GetEnvironmentVariable("RPG_LLM_API_KEY"),
        Timeout = TimeSpan.FromSeconds(cli.GetInt("timeout", 300)),
    };
    return (LlmProviderFactory.Create(options, new HttpClient()), options);
}

static int Fail(string message)
{
    Console.Error.WriteLine($"Erreur : {message}");
    return 1;
}
