using Rpg.Localization;
using Rpg.Rules.Dice;

namespace Rpg.Cli.Commands;

public static class DiceCommands
{
    public static int Roll(CliArgs cli, Language language)
    {
        var expression = cli.Positional.ElementAtOrDefault(1)
            ?? throw new LocalizedException("Expression de dés manquante.", "Missing dice expression.");
        var mode = CliOptions.RollMode(cli);
        var roller = new DiceRoller(CliOptions.Random(cli));
        var parsed = DiceExpression.Parse(expression);

        int count = cli.GetInt("count", 1);
        for (int i = 0; i < count; i++)
        {
            var result = roller.Roll(parsed, mode);
            var natural = result.NaturalD20 switch
            {
                20 => language.Pick("  ← 20 naturel !", "  ← natural 20!"),
                1 => language.Pick("  ← 1 naturel !", "  ← natural 1!"),
                _ => "",
            };
            Console.WriteLine(result.Describe(language) + natural);
        }
        return 0;
    }
}

/// <summary>Options shared by several commands.</summary>
public static class CliOptions
{
    /// <summary>--lang fr|en, else RPG_LANG, else French.</summary>
    public static Language Language(CliArgs cli)
    {
        var text = cli.Get("lang") ?? Environment.GetEnvironmentVariable("RPG_LANG");
        if (text is null)
            return Languages.Default;
        return Languages.TryParse(text, out var language)
            ? language
            : throw new LocalizedException($"Langue inconnue : « {text} » (fr ou en).", $"Unknown language: \"{text}\" (fr or en).");
    }

    public static RollMode RollMode(CliArgs cli)
    {
        if (cli.HasFlag("adv") && cli.HasFlag("dis"))
            throw new LocalizedException("--adv et --dis sont incompatibles.", "--adv and --dis are mutually exclusive.");
        return cli.HasFlag("adv") ? Rules.Dice.RollMode.Advantage
            : cli.HasFlag("dis") ? Rules.Dice.RollMode.Disadvantage
            : Rules.Dice.RollMode.Normal;
    }

    /// <summary>--seed N for reproducible rolls, otherwise a random seed.</summary>
    public static IRandomSource Random(CliArgs cli) =>
        cli.GetULong("seed") is { } seed ? new SeededRandomSource(seed) : SeededRandomSource.CreateRandom();
}
