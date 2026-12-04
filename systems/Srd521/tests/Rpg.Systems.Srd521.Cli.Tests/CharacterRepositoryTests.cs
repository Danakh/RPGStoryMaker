using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Game.Storage;

namespace Rpg.Systems.Srd521.Cli.Tests;

public sealed class CharacterRepositoryTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rpg-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private static CharacterSheet Sample(string id, string name) => new()
    {
        Id = id,
        Name = name,
        SpeciesId = "elf",
        BackgroundId = "sage",
        ClassId = "wizard",
        BaseAbilityScores = new AbilityScores(8, 14, 13, 15, 12, 10),
        AbilityIncreases = new Dictionary<Ability, int> { [Ability.Intelligence] = 2, [Ability.Constitution] = 1 },
        Choices = new Dictionary<string, IReadOnlyList<string>> { ["species.elf.lineage"] = ["wood-elf"] },
        Inventory = [new InventoryEntry("dagger", 2), new InventoryEntry("leather-armor", Equipped: true)],
        Purse = Money.Gp(13),
        CurrentHitPoints = 7,
        ActiveConditions = [Condition.Poisoned],
        ExhaustionLevel = 1,
        Size = Size.Medium,
    };

    [Fact]
    public void SaveThenFind_RoundTripsEveryField()
    {
        var repository = new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1"));
        var sheet = Sample("elora", "Élora");

        repository.Save(sheet);
        var loaded = repository.Find("elora");

        Assert.Equal(sheet.BaseAbilityScores, loaded.BaseAbilityScores);
        Assert.Equal(sheet.AbilityIncreases, loaded.AbilityIncreases);
        Assert.Equal(sheet.Choices["species.elf.lineage"], loaded.Choices["species.elf.lineage"]);
        Assert.Equal(sheet.Inventory, loaded.Inventory);
        Assert.Equal(sheet.Purse, loaded.Purse);
        Assert.Equal(sheet.ActiveConditions, loaded.ActiveConditions);
        Assert.Equal((sheet.ExhaustionLevel, sheet.CurrentHitPoints, sheet.Size), (loaded.ExhaustionLevel, loaded.CurrentHitPoints, loaded.Size));
    }

    [Fact]
    public void Find_ByNameIgnoresCaseAndAccents()
    {
        var repository = new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1"));
        repository.Save(Sample("elora", "Élora"));

        Assert.Equal("elora", repository.Find("ELORA").Id);
        Assert.Throws<LocalizedException>(() => repository.Find("Bob"));
    }

    [Fact]
    public void NewId_IsUniqueSlug()
    {
        var repository = new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1"));
        Assert.Equal("elora", repository.NewId("Élora"));

        repository.Save(Sample("elora", "Élora"));

        Assert.Equal("elora-2", repository.NewId("Élora"));
    }
}
