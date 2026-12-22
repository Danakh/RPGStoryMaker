using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>The content as the player browses it, secrets included: what no inhabitant knows is marked as such.</summary>
public class GlossaryTests
{
    private static readonly HitloawGameRules Rules = HitloawGameRules.Instance;
    private static readonly Catalog Content = Catalog.Instance;
    private static readonly Language[] Languages = [Language.French, Language.English];

    private static GlossaryArticle Article(string category, string id) => Rules.GlossaryArticle(category, id) ?? throw new InvalidOperationException($"{category}/{id}");

    private static IEnumerable<string> Texts(GlossaryEntry entry, GlossaryArticle article, Language l) =>
        new[] { entry.Name, entry.Summary, article.Name, article.Subtitle, entry.Group, article.Description }.OfType<LocalizedText>().Concat(entry.Tags ?? [])
            .Concat(article.Facts.SelectMany(f => new[] { f.Label, f.Value, f.Hint }).OfType<LocalizedText>())
            .Concat(article.Sections.SelectMany(s => s.Items.Select(i => i.Text).Append(s.Title))).Select(t => t[l]);

    private static IEnumerable<string> Links(string text) => Rules.CompendiumLinks(LocalizedText.Invariant(text)).Select(l => l.Reference);

    [Fact]
    public void EveryEntry_HasItsArticle_InBothLanguages()
    {
        Assert.Equal(["rules", "jobs", "skills", "species", "monsters", "cards", "items", "isekai"], Rules.Glossary.Select(c => c.Id));
        foreach (var category in Rules.Glossary)
        {
            Assert.NotEmpty(category.Entries);
            Assert.Distinct(category.Entries.Select(e => e.Id));
            // The page writes a heading each time the group changes: those of a group stand together.
            var groups = category.Entries.Select(e => e.Group?.English).ToList();
            Assert.Equal(groups.Distinct().Count(), groups.Where((g, i) => i == 0 || g != groups[i - 1]).Count());
            foreach (var entry in category.Entries)
                foreach (var l in Languages)
                    Assert.All(Texts(entry, Article(category.Id, entry.Id), l), text =>
                    {
                        Assert.False(string.IsNullOrWhiteSpace(text), $"{category.Id}/{entry.Id} ({l})");
                        Assert.DoesNotContain(" | ", text);
                    });
        }
        Assert.Null(Rules.GlossaryArticle("nope", "warrior"));
        Assert.Null(Rules.GlossaryArticle("jobs", "nope"));
    }

    [Fact]
    public void EverythingTheContentHolds_IsListed()
    {
        var entries = Rules.Glossary.ToDictionary(c => c.Id, c => c.Entries.Select(e => e.Id).ToHashSet());
        Assert.Equal(Content.Jobs.Select(j => j.Id).ToHashSet(), entries["jobs"]);
        Assert.Equal(Content.Skills.Select(s => s.Id).ToHashSet(), entries["skills"]);
        Assert.Equal(Content.Monsters.Select(m => m.Id).ToHashSet(), entries["monsters"]);
        Assert.Equal(Content.Cards.Select(c => c.Id).Append(Catalog.Kobold).ToHashSet(), entries["cards"]);
        Assert.Equal(Content.Items.Select(i => i.Id).Where(i => i != Isekai.BonusRing).ToHashSet(), entries["items"]);
        Assert.Equal(Isekai.Options.Select(o => o.Id).ToHashSet(), entries["isekai"]);
    }

    /// <summary>Whether the entry as a whole is unknown to the inhabitants: its filter and its subtitle say so.</summary>
    private static bool IsHidden(GlossaryEntry entry, GlossaryArticle article)
    {
        bool hidden = entry.Tags?.Contains(HitloawGlossary.Unknown) == true;
        Assert.Equal(hidden, article.Subtitle.English.EndsWith("unknown to the inhabitants", StringComparison.Ordinal));
        return hidden;
    }

    [Fact]
    public void WhatNoInhabitantKnows_IsAlwaysMarked()
    {
        Assert.All(Content.Jobs, j => Assert.Equal(j.Secret, IsHidden(Rules.Glossary.Single(c => c.Id == "jobs").Entries.Single(e => e.Id == j.Id), Article("jobs", j.Id))));
        Assert.All(Rules.Glossary.Single(c => c.Id == "isekai").Entries, e => Assert.True(IsHidden(e, Article("isekai", e.Id))));

        // A secret name stands only in an entry unknown as a whole, or under the heading that says so. (Ordinary words left out.)
        var secretSkills = Content.Skills.Where(s => Content.KnownJobs.All(j => !j.Skills.Contains(s.Id))).ToList();
        var names = Content.Jobs.Where(j => j.Secret).Select(j => j.Name).Concat(secretSkills.Select(s => s.Name)).ToList();
        foreach (var l in Languages)
        {
            var told = string.Join("\n", from c in Rules.Glossary
                                         from e in c.Entries
                                         let article = Article(c.Id, e.Id)
                                         where !IsHidden(e, article)
                                         from text in Texts(e, article with { Sections = [.. article.Sections.Where(s => s.Title != HitloawGlossary.Unknown)] }, l)
                                         select text);
            Assert.All(names.Select(n => n[l]).Where(n => n is not ("Hero" or "Héros" or "Sage" or "Joueur" or "Lien" or "Bond" or "Refus" or "Domaine")), n => Assert.DoesNotContain(n, told));
        }
        // No link points at a secret in the middle of a game.
        Assert.Empty(Links("Labyrinth Lord, Jinx, Slow World, Hero"));
    }

    [Fact]
    public void TheSecrets_AreTold()
    {
        static string Told(string category, string id) => string.Join("\n", Article(category, id).Sections.Where(s => s.Title == HitloawGlossary.Unknown).SelectMany(s => s.Items).Select(i => i.Text.English));
        // Every job but the three whose condition everyone knows.
        Assert.All(Content.Jobs.Where(j => j.Id is not ("villager" or "outlaw" or "village-chief")), j => Assert.Contains(Article("jobs", j.Id).Sections.Single(s => s.Title == HitloawGlossary.Unknown).Items, i => i.Name.English == "Exact condition"));
        Assert.StartsWith("Mage level 30; Priest level 30.", Told("jobs", "sage"));
        Assert.Contains(Content.Job("sage").Dream!.English, Told("jobs", "sage"));
        Assert.StartsWith("Having unlocked 20 different jobs.", Told("jobs", "jobless"));
        Assert.Equal("Gambler", Told("skills", "killer-instinct"));
        Assert.Contains(Article("skills", "domain").Sections.Single(s => s.Title.English == "The Domain").Items, i => i.Name.English == "Hunger");
        Assert.Equal("2 at most. Out of ten items: 6 with none, 2 with 1, 2 with 2.", Told("items", "iron-long-sword"));
        Assert.Equal("None, ever: every fusion fails.", Told("items", "club"));
        Assert.Contains("sacrifice charm", Told("items", "ruin-orb"));
        Assert.Contains("always succeeds", Told("rules", "card-fusion-rule"));
    }

    [Fact]
    public void AJob_SaysWhatItGives_WhatPeopleSay_AndItsExactCondition()
    {
        var warrior = Article("jobs", "warrior");
        Assert.Equal("Common job", warrior.Subtitle.English);
        Assert.Contains(warrior.Sections.Single(s => s.Title.English == "Party effects").Items, i => i.Name.English == "Vitality (small)" && i.Text.English == "+1 at Ranks 1–3, +2 at Ranks 4–6, +3 at Ranks 7–10");
        Assert.Contains(warrior.Sections.Single(s => s.Title.English == "Party effects").Items, i => i.Name.French == "PV maximum (infime)" && i.Text.French == "+5 aux Rangs 1–3, +5 aux Rangs 4–6, +10 aux Rangs 7–10");
        Assert.Contains(warrior.Sections.Single(s => s.Title.English == "Skills").Items, i => i.Text.English.EndsWith("(2 + Rank MP)", StringComparison.Ordinal));
        Assert.Equal(Content.Job("warrior").Hearsay, warrior.Sections[^2].Items.Single().Text);
        Assert.Equal(("Inconnu des habitants", "Villageois de niveau 5 ; s'être battu."), (warrior.Sections[^1].Title.French, warrior.Sections[^1].Items.Single().Text.French));
        Assert.DoesNotContain(Article("jobs", "outlaw").Sections, s => s.Title == HitloawGlossary.Unknown);
        Assert.Equal("Racial job", Article("jobs", "blacksmith").Subtitle.English);
        Assert.Equal("Advanced job", Article("jobs", "beast-king").Subtitle.English);
    }

    [Fact]
    public void AMonster_ShowsTheFiguresOfItsBand_ItsHabitsAndItsBoss()
    {
        var goat = Article("monsters", "runaway-goat");
        Assert.Contains(goat.Facts, f => f.Label.English == "HP" && f.Value.English == "26 to 46");
        Assert.Contains(goat.Sections.Single(s => s.Title.English == "Peculiarities").Items, i => i.Text.English.StartsWith("Flees", StringComparison.Ordinal));
        var boss = goat.Sections.Single(s => s.Title.English == "Its boss").Items;
        Assert.Contains(boss, i => i.Name.English == "HP" && i.Text.English == "156 to 276");
        Assert.Contains(boss, i => i.Text.English == "Does not flee.");
        Assert.Contains(Article("monsters", "kobold-digger").Sections.Single(s => s.Title.English == "Loot").Items, i => i.Text.English == "Kobold knife, 33 times in 100");
    }

    [Fact]
    public void AnOption_ShowsWhatEachLevelIsWorth()
    {
        var gain = Article("isekai", Isekai.GreaterGain).Sections.Single().Items;
        Assert.Equal(("Level 4 (15 points)", "XP received × 10"), (gain[3].Name.English, gain[3].Text.English));
        Assert.Contains(Article("isekai", Isekai.Starfall).Facts, f => f.Label.English == "MP" && f.Value.English == "20 + 5 × Rank");
    }

    [Fact]
    public void ALineOfAFight_LinksTheTermsItNames()
    {
        Assert.Equal(["compendium:monsters/venom-ant", "compendium:rules/poisoned"], Links("Venom Ant hits: Kael is Poisoned."));
        Assert.Equal(["compendium:skills/power-strike", "compendium:items/iron-long-sword"], Links("Frappe puissante, Épée longue en fer"));
        Assert.All(Rules.CompendiumLinks(LocalizedText.Invariant("Warrior, Dwarf, Heal, Monster card (Cyclops), Asleep")), l => Assert.NotNull(Rules.GlossaryArticle(l.Category, l.Id)));
    }
}
