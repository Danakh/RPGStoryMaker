using Rpg.Rules.Dice;

namespace Rpg.Cli.Commands;

public static class DiceCommands
{
    public static int Roll(CliArgs cli)
    {
        var expression = cli.Positional.ElementAtOrDefault(1) ?? throw new ArgumentException("Expression de dés manquante.");
        var mode = CliOptions.RollMode(cli);
        var roller = new DiceRoller(CliOptions.Random(cli));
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
}

/// <summary>Options shared by several commands.</summary>
public static class CliOptions
{
    public static RollMode RollMode(CliArgs cli)
    {
        if (cli.HasFlag("adv") && cli.HasFlag("dis"))
            throw new ArgumentException("--adv et --dis sont incompatibles.");
        return cli.HasFlag("adv") ? Rules.Dice.RollMode.Advantage
            : cli.HasFlag("dis") ? Rules.Dice.RollMode.Disadvantage
            : Rules.Dice.RollMode.Normal;
    }

    /// <summary>--seed N for reproducible rolls, otherwise a random seed.</summary>
    public static IRandomSource Random(CliArgs cli) =>
        cli.GetULong("seed") is { } seed ? new SeededRandomSource(seed) : SeededRandomSource.CreateRandom();
}
