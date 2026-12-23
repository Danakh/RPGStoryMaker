using Rpg.Cli.Abstractions;
using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Cli.Commands;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Game.Storage;

namespace Rpg.Systems.Srd521.Cli.Tests;

public sealed class CombatCommandsTests : IDisposable
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rpg-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private static readonly string[] ThorinAnswers =
    [
        "Thorin", "2", "4", "1", "1", "1", "2", "1", "2", "1", "3 5", "1", "6 7", "2", "19 16 5", "1", "1", "2", "1", "1", "2", "1",
    ];

    private (int ExitCode, string Output, CharacterRepository Repository) Run(string commands, params string[] args)
    {
        var repository = new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1"));
        if (repository.List().Count == 0)
        {
            var wizard = new CharacterWizard(Catalog, new StringReader(string.Join('\n', ThorinAnswers) + '\n'), TextWriter.Null, new SeededRandomSource(1), Language.English);
            repository.Save(wizard.Run("thorin"));
        }
        // The fights are read in French unless a test asks otherwise (English is the CLI's default).
        var cli = new CliArgs(["combat", "thorin", .. (args.Contains("--lang") ? args : [.. args, "--lang", "fr"])], new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "auto", "save" });
        var context = new CliContext(cli, CliOptions.Language(cli), Srd521System.Instance, _directory);
        var output = new StringWriter();
        int code = CombatCommands.Run(context, new StringReader(commands), output);
        return (code, output.ToString(), repository);
    }

    [Fact]
    public void Auto_PlaysTheWholeFight()
    {
        var (code, output, _) = Run("", "--monsters", "2 goblin-warrior", "--auto", "--seed", "3");

        Assert.Equal(0, code);
        Assert.Contains("Difficulté Élevée (100 PX", output);
        Assert.Contains("Ordre d’Initiative", output);
        Assert.Matches("Victoire|Défaite|fuite", output);
    }

    [Fact]
    public void Commands_AreReadLineByLine_InEnglish()
    {
        var (code, output, repository) = Run("help\ndance\napproach 1\nattack 1 1\nend\nauto\nauto\nauto\nauto\nauto\nauto\nauto\nauto\nauto\nauto\n",
            "--monsters", "zombie:far", "--seed", "1", "--lang", "en", "--save");

        Assert.Equal(0, code);
        Assert.Contains("Combat commands", output);
        Assert.Contains("Unknown combat command: \"dance\"", output);
        Assert.Contains("Thorin moves toward Zombie (near (30 ft.)).", output);
        Assert.Contains("Zombie is out of reach", output);
        Assert.Contains("Character updated.", output);
        var sheet = repository.Find("thorin");
        if (output.Contains("Victory!", StringComparison.Ordinal))
            Assert.Equal(50, sheet.Experience);
    }
}
