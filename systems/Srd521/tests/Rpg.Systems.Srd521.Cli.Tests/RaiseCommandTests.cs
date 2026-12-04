using Rpg.Cli.Abstractions;
using Rpg.Game.Storage;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Cli.Commands;

namespace Rpg.Systems.Srd521.Cli.Tests;

public sealed class RaiseCommandTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rpg-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private int Run(params string[] args)
    {
        var cli = new CliArgs(["character", "raise", .. args], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return CharacterCommands.Raise(new CliContext(cli, CliOptions.Language(cli), Srd521System.Instance, _directory));
    }

    [Fact]
    public void APregeneratedCharacter_IsSavedRaisedToTheLevel_WithFullHitPoints()
    {
        Assert.Equal(0, Run("thorin", "--level", "6"));

        var saved = new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1")).Find("Thorin6");
        Assert.Equal(6, saved.Level);
        Assert.Equal("fighter", saved.ClassId);
        var evaluation = CharacterEvaluator.Evaluate(saved, Srd521System.Instance.Catalog);
        Assert.True(evaluation.IsComplete);
        Assert.Equal(evaluation.Stats!.MaxHitPoints, saved.CurrentHitPoints);
        // The pregenerated one is untouched, and a name can be given.
        Assert.Equal(1, new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1")).Find("thorin").Level);
        Assert.Equal(0, Run("elora", "--level", "7", "--name", "Elora la Grise"));
        Assert.Equal(7, new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1")).Find("Elora la Grise").Level);
    }

    [Fact]
    public void WithoutALevel_ItIsRefused()
    {
        Assert.Throws<Rpg.Localization.LocalizedException>(() => Run("thorin"));
    }
}
