using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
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
    public void TheItems_AreGroupedByRarity_WithTheirFiguresAndWhatTheyGive()
    {
        var catalog = ContentLoader.LoadSrd();
        var items = Rules.Glossary.Single(c => c.Id == Srd521Glossary.Items);

        // Every item of the catalog but the per-spell Spell Scrolls: the Spells category already lists what they cast.
        Assert.Equal(catalog.Items.Values.Count(i => i.Use is not ScrollItemUse), items.Entries.Count);
        Assert.Null(Rules.GlossaryArticle(Srd521Glossary.Items, Crafting.ScrollId("fireball")));

        var flameTongue = items.Entries.Single(e => e.Id == "flame-tongue");
        Assert.Equal("Objet rare", flameTongue.Group!.French);
        Assert.Equal(["Arme de guerre", "Harmonisation requise"], flameTongue.Tags!.Select(t => t.French));

        // A magic weapon: its damage, its extra damage and its price.
        var article = Rules.GlossaryArticle(Srd521Glossary.Items, "flame-tongue")!;
        Assert.Equal(("Arme ardente", "Arme de guerre, objet rare"), (article.Name.French, article.Subtitle.French));
        Assert.Contains(article.Facts, f => f.Label.French == "Dégâts" && f.Value.French == "1d8 tranchants (1d10 à deux mains)");
        Assert.Contains(article.Facts, f => f.Label.French == "Dégâts supplémentaires" && f.Value.French == "2d6 de feu");
        Assert.Contains(article.Facts, f => f.Label.English == "Price" && f.Value.English == "4,015 GP");
        Assert.NotNull(article.Description);

        // What it gives while equipped, and what using it does.
        var ring = Rules.GlossaryArticle(Srd521Glossary.Items, "ring-of-resistance-fire")!;
        Assert.Equal("Résistance aux dégâts de feu", ring.Sections.Single(s => s.Title.English == "While equipped").Items.Single().Text.French);
        var staff = Rules.GlossaryArticle(Srd521Glossary.Items, "staff-of-power")!;
        Assert.Contains(staff.Sections, s => s.Title.English == "While equipped");
        Assert.Contains(staff.Sections, s => s.Title.English == "Using it");
        Assert.Contains(staff.Facts, f => f.Label.English == "Charges" && f.Value.English == "20" && f.Hint!.English == "2d8+4 at dawn");

        // Mundane equipment is listed too, under its own heading, with a pack's contents.
        var pack = items.Entries.Single(e => e.Id == "explorers-pack");
        Assert.Equal("Équipement ordinaire", pack.Group!.French);
        Assert.Contains(Rules.GlossaryArticle(Srd521Glossary.Items, "explorers-pack")!.Sections.Single(s => s.Title.English == "Contents").Items,
            i => i.Name.French == "Corde" && i.Text.French == "×1");
    }

    [Fact]
    public void TheCompendium_HasEveryCategory_RulesFeatsSpeciesAndBackgroundsIncluded()
    {
        var catalog = ContentLoader.LoadSrd();
        Assert.Equal(["classes", "spells", "monsters", "items", "feats", "species", "backgrounds", "rules"], Rules.Glossary.Select(c => c.Id));
        var categories = Rules.Glossary.ToDictionary(c => c.Id);
        Assert.Equal(catalog.Feats.Count, categories[Srd521Glossary.Feats].Entries.Count);
        Assert.Equal(catalog.Species.Count, categories[Srd521Glossary.Species].Entries.Count);
        Assert.Equal(catalog.Backgrounds.Count, categories[Srd521Glossary.Backgrounds].Entries.Count);
        Assert.Equal(catalog.Rules.Count, categories[Srd521Glossary.Rules].Entries.Count);

        // A rules term: its family is its heading, and the article is the SRD's own definition.
        var prone = categories[Srd521Glossary.Rules].Entries.Single(e => e.Id == "prone");
        Assert.Equal(("À terre", "États"), (prone.Name.French, prone.Group!.French));
        var article = Rules.GlossaryArticle(Srd521Glossary.Rules, "prone")!;
        Assert.Equal(("À terre", "Règle du SRD (États)"), (article.Name.French, article.Subtitle.French));
        Assert.Contains("ramper", article.Description!.French);
        Assert.Contains("crawl", article.Description.English);

        // A feat with its prerequisite and what it gives; a species with its traits; a background with its feat.
        var grappler = Rules.GlossaryArticle(Srd521Glossary.Feats, "grappler")!;
        Assert.Contains(grappler.Facts, f => f.Label.English == "Ability required" && f.Value.French.StartsWith("Force ou Dextérité", StringComparison.Ordinal));
        Assert.Contains(Rules.GlossaryArticle(Srd521Glossary.Species, "dwarf")!.Sections.Single().Items, i => i.Name.French == "Résistance naine");
        Assert.Contains(Rules.GlossaryArticle(Srd521Glossary.Backgrounds, "soldier")!.Facts, f => f.Label.French == "Don" && f.Value.French == "Sauvagerie martiale");
    }

    [Fact]
    public void ASpell_IsGroupedByLevel_AndTaggedWithItsClassLists()
    {
        var fireball = Rules.Glossary.Single(c => c.Id == Srd521Glossary.Spells).Entries.Single(e => e.Id == "fireball");

        Assert.Equal("Niveau 3", fireball.Group!.French);
        Assert.Contains(fireball.Tags!, t => t.French == "Magicien");
    }
}
