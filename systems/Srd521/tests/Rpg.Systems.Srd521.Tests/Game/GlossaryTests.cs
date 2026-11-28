using Rpg.Localization;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The SRD content as the player browses it in the web glossary.</summary>
public sealed class GlossaryTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    [Fact]
    public void TheGlossary_ListsEveryClassSpellAndMonster_ButNotTheSummonedStatBlocks()
    {
        var catalog = ContentLoader.LoadSrd();
        var categories = Rules.Glossary.ToDictionary(c => c.Id);

        Assert.Equal(catalog.Classes.Count, categories[Srd521Glossary.Classes].Entries.Count);
        Assert.Equal(catalog.Spells.Count, categories[Srd521Glossary.Spells].Entries.Count);
        Assert.Equal(catalog.Monsters.Values.Count(m => !m.Summoned), categories[Srd521Glossary.Monsters].Entries.Count);
        Assert.Null(Rules.GlossaryArticle(Srd521Glossary.Monsters, catalog.Monsters.Values.First(m => m.Summoned).Id));
        Assert.Null(Rules.GlossaryArticle("nope", "fireball"));
    }

    [Fact]
    public void EveryArticle_IsWritten_InBothLanguages()
    {
        foreach (var category in Rules.Glossary)
            foreach (var entry in category.Entries)
            {
                var article = Rules.GlossaryArticle(category.Id, entry.Id);
                Assert.NotNull(article);
                foreach (var language in new[] { Language.French, Language.English })
                {
                    var texts = new[] { entry.Name[language], entry.Summary[language], article.Name[language], article.Subtitle[language] }
                        .Concat(article.Facts.SelectMany(f => new[] { f.Label[language], f.Value[language] }))
                        .Concat(article.Sections.SelectMany(s => s.Items.Select(i => i.Text[language]).Append(s.Title[language])));
                    Assert.All(texts, text => Assert.False(string.IsNullOrWhiteSpace(text), $"{category.Id}/{entry.Id} ({language})"));
                }
            }
    }

    [Fact]
    public void AMonster_ShowsItsStatBlock_InTheOfficialTerms()
    {
        var goblin = Rules.GlossaryArticle(Srd521Glossary.Monsters, "goblin-warrior")!;

        Assert.Equal("Combattant gobelin", goblin.Name.French);
        Assert.Contains(goblin.Facts, f => f.Label.French == "CA");
        var actions = goblin.Sections.Single(s => s.Title.English == "Actions");
        Assert.Contains(actions.Items, i => i.Text.French.StartsWith("Jet d’attaque au corps à corps : +4", StringComparison.Ordinal));
    }

    [Fact]
    public void AClass_ListsItsFeaturesByLevel_ThenItsSubclass()
    {
        var fighter = Rules.GlossaryArticle(Srd521Glossary.Classes, "fighter")!;

        Assert.StartsWith("Niveau 1 : Style de combat", fighter.Sections[0].Items[0].Name.French, StringComparison.Ordinal);
        Assert.Contains(fighter.Sections, s => s.Title.English == "Subclass: Champion");
    }

    [Fact]
    public void ASpell_IsGroupedByLevel_AndTaggedWithItsClassLists()
    {
        var fireball = Rules.Glossary.Single(c => c.Id == Srd521Glossary.Spells).Entries.Single(e => e.Id == "fireball");

        Assert.Equal("Niveau 3", fireball.Group!.French);
        Assert.Contains(fireball.Tags!, t => t.French == "Magicien");
    }
}
