using Rpg.Cli.Abstractions;
using Rpg.Localization;
using Rpg.Core.Dice;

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

