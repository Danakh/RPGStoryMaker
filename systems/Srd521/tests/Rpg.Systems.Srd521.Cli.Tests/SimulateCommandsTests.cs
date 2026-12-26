using Rpg.Cli.Abstractions;
using Rpg.Systems.Srd521.Cli.Commands;

namespace Rpg.Systems.Srd521.Cli.Tests;

public sealed class SimulateCommandsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rpg-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private string Run(params string[] args)
    {
        // French unless a test asks otherwise (English is the CLI's default).
        var cli = new CliArgs(["simulate", .. (args.Contains("--lang") ? args : [.. args, "--lang", "fr"])], new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "log", "map?" });
        var context = new CliContext(cli, CliOptions.Language(cli), Srd521System.Instance, _directory);
        var output = new StringWriter();
        Assert.Equal(0, SimulateCommands.Run(context, output));
        return output.ToString();
    }

    [Fact]
    public void AnAdventure_IsSimulatedForTheChosenClasses()
    {
        var text = Run("willowford-shrine", "--classes", "fighter,magicien", "--seeds", "5", "--lang", "en");

        Assert.Contains("## The Willowford Shrine (willowford-shrine) — level 1, 5 fights per cell", text);
        Assert.Contains("| Fight | Difficulty | Thorin (Fighter) | Elora (Wizard) |", text);
        Assert.Contains("| forest : Fight against the wolf | Low (50 XP) | ", text);
        Assert.Equal(4, text.Split('\n').Count(line => line.StartsWith("| ") && line.Contains(" % (")));
        // Same seeds, same numbers.
        Assert.Equal(text, Run("willowford-shrine", "--classes", "fighter,magicien", "--seeds", "5", "--lang", "en"));
    }

    [Theory]
    [InlineData("--map")]
    [InlineData("--map", "cave")]
    public void OnAMap_TheThemeMayBeLeftOut(params string[] map)
    {
        var text = Run(["willowford-shrine", "--classes", "fighter", .. map, "--seeds", "2", "--lang", "en"]);

        Assert.Contains("level 1, 2 fights per cell", text);
        Assert.NotEqual(text, Run("willowford-shrine", "--classes", "fighter", "--seeds", "2", "--lang", "en"));
    }

    [Fact]
    public void Log_ShowsTheFightsOfTheFirstSeed_AndACompanionJoins()
    {
        var text = Run("mistmere-relics", "--classes", "wizard", "--companions", "auto", "--log", "--seed", "3");

        Assert.Contains("### Elora — lake-road : Combat contre les bandits de la route", text);
        Assert.Contains("Thorin", text); // the Fighter goes with a spellcaster
        Assert.Contains("Ordre d’Initiative", text);
    }
}
