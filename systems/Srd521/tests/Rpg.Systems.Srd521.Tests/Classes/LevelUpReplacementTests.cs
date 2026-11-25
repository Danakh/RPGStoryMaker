using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Replacing a spell, a cantrip or a Metamagic option when a level is gained.</summary>
public class LevelUpReplacementTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static Srd521PlayerCharacter Hero(CharacterSheet sheet) =>
        (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet with { LevelUpReplacementReady = true });

    private static Rpg.Game.Rules.ICharacterChoices Choices(Srd521PlayerCharacter hero) =>
        hero.PendingChoices ?? throw new InvalidOperationException("no pending choice");

    private static IReadOnlyList<string> Options(Rpg.Game.Rules.ICharacterChoices choices, params string[][] answers) =>
        choices.Next([.. answers]).Question!.Options.Select(o => o.Id).ToList();

    [Fact]
    public void Advancement_SetsTheFlag_OnlyForClassesThatReplace()
    {
        var bard = Builds.AtLevel(BardTests.Lirien(), 5, Catalog) with { Experience = 14000 };
        Assert.True(Advancement.Apply(bard, Catalog).Sheet.LevelUpReplacementReady);
        var fighter = Combat.FightTests.Thorin() with { Experience = 300 };
        Assert.False(Advancement.Apply(fighter, Catalog).Sheet.LevelUpReplacementReady);
    }

    [Fact]
    public void Sorcerer_ReplacesAMetamagicOption()
    {
        var hero = Hero(Builds.AtLevel(SorcererTests.Vesper(5), 6, Catalog));
        var before = hero.Sheet.Choices["class.sorcerer.metamagic"];
        var choices = Choices(hero);
        Assert.Contains("metamagic", Options(choices));
        string old = before[0];
        var replacements = Options(choices, ["metamagic"], [old]);
        Assert.DoesNotContain(old, replacements);
        Assert.DoesNotContain(before[1], replacements);
        string replacement = replacements[0];
        choices.Apply([["metamagic"], [old], [replacement]]);
        Assert.Contains(replacement, hero.Sheet.Choices["class.sorcerer.metamagic"]);
        Assert.DoesNotContain(old, hero.Sheet.Choices["class.sorcerer.metamagic"]);
        Assert.False(hero.Sheet.LevelUpReplacementReady);
        Assert.True(CharacterEvaluator.Evaluate(hero.Sheet, Catalog).IsComplete);
    }

    [Fact]
    public void Sorcerer_ReplacesASpell_WithOneOfAnotherLevelItCanCast()
    {
        var hero = Hero(Builds.AtLevel(SorcererTests.Vesper(5), 6, Catalog));
        var choices = Choices(hero);
        var spells = Options(choices, ["spell"]);
        string old = hero.Sheet.Choices.Where(c => c.Key.StartsWith("class.sorcerer.prepared")).SelectMany(c => c.Value)
            .First(id => Catalog.Spells[id].Level == 1);
        Assert.Contains(old, spells);
        var replacements = Options(choices, ["spell"], [old]);
        var thirdLevel = replacements.First(id => Catalog.Spells[id].Level == 3);
        Assert.DoesNotContain(replacements, id => Catalog.Spells[id].Level == 0 || Catalog.Spells[id].Level > 3);
        choices.Apply([["spell"], [old], [thirdLevel]]);
        var evaluation = CharacterEvaluator.Evaluate(hero.Sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English)));
        Assert.Contains(evaluation.Stats!.Spells, s => s.Spell.Id == thirdLevel);
        Assert.DoesNotContain(evaluation.Stats.Spells, s => s.Spell.Id == old);
    }

    [Fact]
    public void Cleric_ReplacesACantrip_ButHasNoSpellReplacement()
    {
        var hero = Hero(Builds.AtLevel(Game.SpellActionTests.Mira(), 6, Catalog));
        var choices = Choices(hero);
        var kinds = Options(choices);
        Assert.Contains("cantrip", kinds);
        Assert.DoesNotContain("spell", kinds);
        Assert.DoesNotContain("metamagic", kinds);
        var current = Options(choices, ["cantrip"]);
        string old = current[0];
        string replacement = Options(choices, ["cantrip"], [old])[0];
        choices.Apply([["cantrip"], [old], [replacement]]);
        Assert.True(CharacterEvaluator.Evaluate(hero.Sheet, Catalog).IsComplete);
        Assert.Contains(CharacterEvaluator.Evaluate(hero.Sheet, Catalog).Stats!.Spells, s => s.Spell.Id == replacement);
    }

    [Fact]
    public void KeepingEverything_ClearsTheFlag_AndTheChoiceNoLongerAppears()
    {
        var hero = Hero(Builds.AtLevel(BardTests.Lirien(), 6, Catalog));
        var choices = Choices(hero);
        choices.Apply([["keep"]]);
        Assert.False(hero.Sheet.LevelUpReplacementReady);
        Assert.Null(hero.PendingChoices);
    }

    [Fact]
    public void Bard_ReplacesASpell_AndAnInvalidAnswerIsRefused()
    {
        var hero = Hero(Builds.AtLevel(BardTests.Lirien(), 6, Catalog));
        var choices = Choices(hero);
        Assert.NotNull(choices.Next([["spell"], ["nonsense"]]).Error);
        string old = Options(choices, ["spell"])[0];
        string replacement = Options(choices, ["spell"], [old])[0];
        choices.Apply([["spell"], [old], [replacement]]);
        Assert.Contains(CharacterEvaluator.Evaluate(hero.Sheet, Catalog).Stats!.Spells, s => s.Spell.Id == replacement);
        // A swapped-in spell can itself be replaced later.
        hero.Update(hero.Sheet with { LevelUpReplacementReady = true });
        var again = Choices(hero);
        string second = Options(again, ["spell"], [replacement])[0];
        again.Apply([["spell"], [replacement], [second]]);
        Assert.True(CharacterEvaluator.Evaluate(hero.Sheet, Catalog).IsComplete);
    }
}
