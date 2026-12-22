using Rpg.Game;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;
using Rpg.Systems.Srd521.Tests.Game;
using Rpg.Game.Storage;

namespace Rpg.Systems.Srd521.Tests.Characters;

public sealed class PregeneratedTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "rpg-pregen-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void ThePregeneratedCharacters_AreValid_AndReadyToPlay()
    {
        var catalog = ContentLoader.LoadSrd();
        Assert.Equal(["fighter", "wizard", "rogue", "cleric", "barbarian", "bard", "druid", "monk", "paladin", "ranger", "sorcerer", "warlock"], Pregenerated.All.Select(s => s.ClassId));
        Assert.Equal(catalog.Classes.Keys.Order(), Pregenerated.All.Select(s => s.ClassId).Order()); // one per class
        foreach (var sheet in Pregenerated.All)
        {
            var evaluation = CharacterEvaluator.Evaluate(sheet, catalog);
            Assert.Empty(evaluation.Errors);
            Assert.Empty(evaluation.PendingChoices);
            Assert.Equal(evaluation.Stats!.MaxHitPoints, sheet.CurrentHitPoints);
            Assert.True(Pregenerated.IsPregenerated(sheet.Id));
        }
    }

    [Fact]
    public void ThePregeneratedCharacters_AreYoung_AndHaveTheirPortrait()
    {
        foreach (var sheet in Pregenerated.All)
        {
            var description = Pregenerated.Description(sheet.Id);
            Assert.NotNull(description);
            Assert.StartsWith("Young adult ", description[Language.English]);
            Assert.Contains("tout juste adulte", description[Language.French]);
            var portrait = Pregenerated.Portrait(sheet.Id);
            Assert.NotNull(portrait);
            Assert.Equal("image/jpeg", Rpg.AI.ImageProviders.MediaType(portrait.Bytes));
            Assert.InRange(portrait.Bytes.Length, 10_000, 120_000); // shipped in the browser page: kept light
            // What the portraits are drawn from in a game.
            Assert.Contains(description[Language.English], Srd521GameRules.Instance.CreateCharacter(sheet).Portrait[Language.English]);
        }
        Assert.Null(Pregenerated.Description("thorin"));
        Assert.Null(Pregenerated.Portrait("thorin"));
        // A recruit made from a pregenerated sheet is someone else.
        var recruit = Pregenerated.All[0] with { Id = "recruit-bram", Name = "Bram" };
        Assert.Equal("Dwarf, level 1 Fighter", Srd521GameRules.Instance.CreateCharacter(recruit).Portrait[Language.English]);
    }

    [Fact]
    public void ThePregeneratedCharacters_ComeAfterThePlayers_AndCannotBeChangedNorDeleted()
    {
        var repository = new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1"));
        repository.Save(SpellActionTests.Mira() with { Id = "zelda", Name = "Zelda" });

        var store = Srd521GameRules.Instance.Characters(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1"));
        var list = store.List();
        Assert.Equal(["Zelda", "Thorin", "Elora", "Pip", "Mira", "Korga", "Lirien", "Brin", "Shen", "Sigrun", "Lyra", "Vesper", "Morwen"], list.Select(c => c.Name));
        Assert.False(list[0].Pregenerated);
        Assert.All(list.Skip(1), c => Assert.True(c.Pregenerated));
        Assert.Equal("Thorin", store.Load("Thorin").Name);

        var thorin = repository.Find("thorin");
        Assert.Throws<LocalizedException>(() => repository.Delete(thorin));
        Assert.Throws<LocalizedException>(() => repository.Save(thorin with { CurrentHitPoints = 1 }));
        Assert.Single(repository.List());

        // A character of the player with the same name comes first.
        repository.Save(FightTests.Thorin());
        Assert.Equal("thorin", repository.Find("Thorin").Id);
    }

    [Fact]
    public void TheSuggestedCompanion_IsTheFighter_AndTheBarbarianForAFighter()
    {
        var store = Srd521GameRules.Instance.Characters(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1"));
        Assert.Equal([Pregenerated.BarbarianId], store.SuggestedCompanions(Pregenerated.FighterId));
        Assert.Equal([Pregenerated.FighterId], store.SuggestedCompanions(Pregenerated.RogueId));
        Assert.Equal([Pregenerated.FighterId], store.SuggestedCompanions(Pregenerated.WizardId));
        Assert.Equal([Pregenerated.FighterId], store.SuggestedCompanions(Pregenerated.ClericId));
    }

    [Fact]
    public void AGame_TakesThreeCompanionsAtMost()
    {
        var rules = Srd521GameRules.Instance;
        var store = rules.Characters(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1"));
        var three = new[] { "Elora", "Pip", "Mira" }.Select(n => new NewCompanion(store.Load(n))).ToList();
        Assert.Equal(3, GameSession.Create("g", "g", rules, store.Load("Thorin"), Language.French, 1, companions: three).Companions.Count);

        new CharacterRepository(new Rpg.Storage.SavesDatabase(_directory).Space("srd-5.2.1")).Save(FightTests.Thorin() with { Id = "borin", Name = "Borin" });
        Assert.Throws<LocalizedException>(() => GameSession.Create("g", "g", rules, store.Load("Thorin"), Language.French, 1,
            companions: [.. three, new NewCompanion(store.Load("Borin"))]));
    }
}
