using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Characters;

/// <summary>Level 4: the Ability Score Improvement feature (a feat), Fighter's Second Wind and Weapon Mastery, spellcasting.</summary>
public class Level4Tests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly Srd521GameRules Rules = new(Catalog);

    private static CharacterEvaluation Evaluate(CharacterSheet sheet) => CharacterEvaluator.Evaluate(sheet, Catalog);

    /// <summary>The character raised to level 4 by its Experience Points, with its subclass (level 2–4 choices left).</summary>
    internal static CharacterSheet Level4(CharacterSheet sheet, string subclass) =>
        Advancement.Apply(sheet with { Experience = 2700 }, Catalog).Sheet.WithChoice($"class.{sheet.ClassId}.subclass", [subclass]);

    [Fact]
    public void Fighter_GainsAFeat_AFourthWeaponMastery_AndAThirdSecondWind()
    {
        var (sheet, note) = Advancement.Apply(FightTests.Thorin() with { Experience = 2700 }, Catalog);
        Assert.Equal(4, sheet.Level);
        Assert.Contains("Amélioration de caractéristique", note!.French);

        var evaluation = Evaluate(sheet.WithChoice("class.fighter.subclass", ["champion"]));
        Assert.Equal(["class.fighter.feat4", "class.fighter.weaponMastery4"], evaluation.PendingChoices.Select(c => c.ChoiceId).Order());
        var feats = evaluation.PendingChoices.Single(c => c.ChoiceId == "class.fighter.feat4").Options.Select(o => o.Id).ToList();
        Assert.Contains("ability-score-improvement", feats);
        Assert.Contains("grappler", feats); // Strength 17
        Assert.Contains("alert", feats);
        Assert.Contains("fighting-style-archery", feats);
        Assert.DoesNotContain("fighting-style-defense", feats); // already taken
        Assert.DoesNotContain("savage-attacker", feats);         // Soldier's feat, not repeatable
        Assert.Equal(3, evaluation.Stats!.SecondWind!.Maximum);
        Assert.Equal(2, Evaluate(FightTests.Thorin()).Stats!.SecondWind!.Maximum);
    }

    [Fact]
    public void AbilityScoreImprovement_AddsTwoToOneScore_OrOneToTwo()
    {
        var thorin = Level4(FightTests.Thorin(), "champion").WithChoice("class.fighter.weaponMastery4", ["longbow"])
            .WithChoice("class.fighter.feat4", ["ability-score-improvement"]);
        var pending = Assert.Single(Evaluate(thorin).PendingChoices);
        Assert.Equal("class.fighter.feat4/feat.abilityScoreImprovement.increases", pending.ChoiceId);
        Assert.Equal(PendingChoiceKind.AbilityScoreIncrease, pending.Kind);

        var plusTwo = Evaluate(thorin.WithChoice(pending.ChoiceId, ["Strength", "Strength"]));
        Assert.True(plusTwo.IsComplete);
        Assert.Equal(19, plusTwo.Stats!.Abilities.Strength);
        Assert.Contains(plusTwo.Stats.Features, f => f.Name.French == "Amélioration de caractéristique" && f.Source.French == "Amélioration de caractéristique");

        var plusOne = Evaluate(thorin.WithChoice(pending.ChoiceId, ["Strength", "Constitution"])).Stats!;
        Assert.Equal((18, 16), (plusOne.Abilities.Strength, plusOne.Abilities.Constitution));
        Assert.Contains("longbow", plusOne.WeaponMasteries);

        // Not above 20.
        var strong = thorin with { BaseAbilityScores = thorin.BaseAbilityScores with { Strength = 17 } };
        Assert.NotEmpty(Evaluate(strong.WithChoice(pending.ChoiceId, ["Strength", "Strength"])).Errors);
        Assert.Empty(Evaluate(strong.WithChoice(pending.ChoiceId, ["Strength", "Dexterity"])).Errors);
    }

    [Fact]
    public void Grappler_NeedsStrengthOrDexterity13_AndAddsOne()
    {
        var mira = Level4(SpellActionTests.Mira(), "life-domain"); // Strength 10, Dexterity 12
        var feats = Evaluate(mira).PendingChoices.Single(c => c.ChoiceId == "class.cleric.feat4").Options.Select(o => o.Id);
        Assert.DoesNotContain("grappler", feats);
        Assert.NotEmpty(Evaluate(mira.WithChoice("class.cleric.feat4", ["grappler"])).Errors);

        var thorin = Level4(FightTests.Thorin(), "champion").WithChoice("class.fighter.weaponMastery4", ["longbow"])
            .WithChoice("class.fighter.feat4", ["grappler"]);
        var increase = Assert.Single(Evaluate(thorin).PendingChoices);
        Assert.Equal(["Strength", "Dexterity"], increase.Options.Select(o => o.Id));
        var stats = Evaluate(thorin.WithChoice(increase.ChoiceId, ["Dexterity"])).Stats!;
        Assert.Equal(14, stats.Abilities.Dexterity);
    }

    [Fact]
    public void ARepeatableFeat_CanBeTakenAgain_WithItsOwnChoices()
    {
        // Mira took Skilled through Versatile (Human): its choices are under the feat's own ids.
        var mira = Level4(SpellActionTests.Mira(), "life-domain").WithChoice("class.cleric.feat4", ["skilled"]);
        var skills = Evaluate(mira).PendingChoices.Single(c => c.ChoiceId == "class.cleric.feat4/feat.skilled.skills");
        Assert.DoesNotContain(skills.Options, o => o.Id == "Athletics");

        mira = mira.WithChoice(skills.ChoiceId, ["Insight", "Medicine", "Nature"]);
        var stats = Evaluate(mira).Stats!;
        Assert.Contains(Skill.Medicine, stats.SkillProficiencies);
        Assert.Contains(Skill.Athletics, stats.SkillProficiencies);
        Assert.Equal(2, stats.Feats.Count(f => f == "skilled"));
    }

    [Fact]
    public void MagicInitiate_TakenAtLevel4_ScopesItsAbilityChoice()
    {
        var thorin = Level4(FightTests.Thorin(), "champion").WithChoice("class.fighter.weaponMastery4", ["longbow"])
            .WithChoice("class.fighter.feat4", ["magic-initiate-wizard"])
            .WithChoice("class.fighter.feat4/feat.magicInitiateWizard.ability", ["Intelligence"])
            .WithChoice("class.fighter.feat4/feat.magicInitiateWizard.cantrips", ["fire-bolt", "light"])
            .WithChoice("class.fighter.feat4/feat.magicInitiateWizard.spell", ["shield"]);
        var evaluation = Evaluate(thorin);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English)));
        var shield = Assert.Single(evaluation.Stats!.Spells, s => s.Spell.Id == "shield");
        Assert.Equal(Ability.Intelligence, shield.Ability);
        Assert.Single(evaluation.Stats.FreeCasts);
    }

    [Fact]
    public void Level4Casters_LearnACantrip_PrepareOneMoreSpell_AndHaveThreeLevel2Slots()
    {
        var mira = Evaluate(Level4(SpellActionTests.Mira(), "life-domain"));
        Assert.Contains(mira.PendingChoices, c => c.ChoiceId == "class.cleric.cantrips4");
        Assert.Contains(mira.PendingChoices, c => c.ChoiceId == "class.cleric.prepared4");
        Assert.Equal([4, 3], mira.Stats!.SpellSlots.Select(s => s.Maximum));

        var elora = Evaluate(Level4(MagicTests.Elora(), "evoker"));
        Assert.Contains(elora.PendingChoices, c => c.ChoiceId == "class.wizard.cantrips4");
        Assert.Contains(elora.PendingChoices, c => c.ChoiceId == "class.wizard.spellbook4");
        Assert.Contains(elora.PendingChoices, c => c.ChoiceId == "class.wizard.feat4");
    }

    [Fact]
    public void InPlay_TheFeatChoice_AsksForTheIncreasePattern()
    {
        var pc = (Srd521PlayerCharacter)Rules.CreateCharacter(Level4(FightTests.Pip(), "thief"));
        var choices = pc.PendingChoices!;
        var question = choices.Next([]).Question!;
        Assert.Contains(question.Options, o => o.Id == "ability-score-improvement");

        var pattern = choices.Next([["ability-score-improvement"]]).Question!;
        Assert.Equal(["2", "1-1"], pattern.Options.Select(o => o.Id));
        Assert.Contains("Dex 17", pattern.Help!.French);
        var ability = choices.Next([["ability-score-improvement"], ["2"]]).Question!;
        Assert.Equal("Caractéristique recevant +2", ability.Prompt.French);

        var pair = choices.Next([["ability-score-improvement"], ["1-1"]]).Question!;
        Assert.Equal(CreationInputKind.MultiChoice, pair.Kind);
        Assert.NotNull(choices.Next([["ability-score-improvement"], ["1-1"], ["Dexterity", "Dexterity"]]).Error);

        choices.Apply([["ability-score-improvement"], ["2"], ["Dexterity"]]);
        Assert.Null(pc.PendingChoices);
        Assert.Equal(19, Evaluate(pc.Sheet).Stats!.Abilities.Dexterity);
    }
}
