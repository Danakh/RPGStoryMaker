using Rpg.Core.Dice;
using Rpg.Localization;

namespace Rpg.Cli.Abstractions;

/// <summary>Options shared by the CLI and every rule system module.</summary>
public static class CliOptions
{
    /// <summary>Flags (options without value) understood by the CLI itself; modules declare their own in <see cref="ICliModule.Flags"/>.</summary>
    public static IReadOnlySet<string> Flags { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "adv", "dis", "stream", "help", "no-highlights", "no-suggestions", "no-example", "check", "no-schema", "no-world-tools", "check-rewards", "no-read-intents", "vary", "all", "no-generate-scenes", "no-introduction", "no-quest-rewrite", "no-quest-writing", "no-map-writing", "json", "portraits", "force" };

    /// <summary>--lang fr|en, else RPG_LANG, else English.</summary>
    public static Language Language(CliArgs cli)
    {
        var text = cli.Get("lang") ?? Environment.GetEnvironmentVariable("RPG_LANG");
        if (text is null)
            return Languages.Default;
        return Languages.TryParse(text, out var language)
            ? language
            : throw new LocalizedException($"Langue inconnue : « {text} » (fr ou en).", $"Unknown language: \"{text}\" (fr or en).");
    }

    /// <summary>--system &lt;id&gt;, else RPG_SYSTEM, else null (the registry's default system).</summary>
    public static string? System(CliArgs cli) => cli.Get("system") ?? Environment.GetEnvironmentVariable("RPG_SYSTEM");

    /// <summary>--saves &lt;dir&gt;, else RPG_SAVES_DIR, else ./saves.</summary>
    public static string SavesDirectory(CliArgs cli) =>
        cli.Get("saves") ?? Environment.GetEnvironmentVariable("RPG_SAVES_DIR") ?? "saves";

    public static RollMode RollMode(CliArgs cli)
    {
        if (cli.HasFlag("adv") && cli.HasFlag("dis"))
            throw new LocalizedException("--adv et --dis sont incompatibles.", "--adv and --dis are mutually exclusive.");
        return cli.HasFlag("adv") ? Core.Dice.RollMode.Advantage
            : cli.HasFlag("dis") ? Core.Dice.RollMode.Disadvantage
            : Core.Dice.RollMode.Normal;
    }

    /// <summary>--seed N for reproducible rolls, otherwise a random seed.</summary>
    public static IRandomSource Random(CliArgs cli) =>
        cli.GetULong("seed") is { } seed ? new SeededRandomSource(seed) : SeededRandomSource.CreateRandom();
}
