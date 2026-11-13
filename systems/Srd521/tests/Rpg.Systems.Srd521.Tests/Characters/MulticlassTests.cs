using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Characters;

/// <summary>
/// Multiclassing (SRD 5.2.1, "Character Creation"): each level gained may go to another class the character qualifies for
/// (13 in its primary ability and the initial class's), class features count the class's level, a class taken later gives
/// some of its proficiencies, spell slots come from the Multiclass Spellcaster table. Thorin: Dwarf Fighter, STR 17, DEX 13.
/// </summary>
public class MulticlassTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterEvaluation Evaluate(CharacterSheet sheet) => CharacterEvaluator.Evaluate(sheet, Catalog);

    [Fact]
    public void ACharacterGainingALevel_ChoosesItsClass_AmongThoseTheyQualifyFor()
    {
        var thorin = FightTests.Thorin() with { Level = 2, Experience = 300, Multiclassing = true };
        var choice = Evaluate(thorin).PendingChoices[0];
        Assert.Equal(CharacterSheet.ClassChoiceId(2), choice.ChoiceId);
        Assert.Equal("fighter", choice.Options[0].Id); // the initial class first
        Assert.Contains(choice.Options, o => o.Id == "rogue");     // DEX 13
        Assert.Contains(choice.Options, o => o.Id == "barbarian"); // STR 17
        Assert.DoesNotContain(choice.Options, o => o.Id == "wizard");  // INT 10
        Assert.DoesNotContain(choice.Options, o => o.Id == "paladin"); // CHA 8: Strength AND Charisma

        // Without multiclassing (pregenerated characters, older sheets), every level goes to the initial class unasked.
        Assert.DoesNotContain(Evaluate(thorin with { Multiclassing = false }).PendingChoices, c => c.ChoiceId == CharacterSheet.ClassChoiceId(2));
    }

    [Fact]
    public void ALevelInAnotherClass_GivesItsLevel1Features_AndSomeOfItsProficiencies()
    {
        var thorin = (FightTests.Thorin() with { Level = 2, Experience = 300, Multiclassing = true })
            .WithChoice(CharacterSheet.ClassChoiceId(2), ["rogue"])
            .WithChoice("class.rogue.multiclass.skill", ["Stealth"])
            .WithChoice("class.rogue.expertise", ["Stealth", "Perception"])
            .WithChoice("class.rogue.language", ["elvish"])
            .WithChoice("class.rogue.weaponMastery", ["dagger", "shortsword"]);
        var evaluation = Evaluate(thorin);
        Assert.Empty(evaluation.Errors);
        Assert.Empty(evaluation.PendingChoices);
        var stats = evaluation.Stats!;

        Assert.Equal([("fighter", 1), ("rogue", 1)], stats.Classes.Select(c => (c.Class.Id, c.Level)));
        Assert.Equal("Guerrier 1 / Roublard 1", stats.ClassLabel.French);
        Assert.Equal(1, stats.SneakAttack!.Count);
        Assert.Contains("thieves-tools", stats.ToolProficiencies);
        Assert.True(stats.IsProficient(Skill.Stealth));
        // The rogue's saving throws are not gained by multiclassing.
        Assert.DoesNotContain(Ability.Intelligence, stats.SavingThrowProficiencies);
        // HP: d10 + CON 2 at level 1, then the rogue's fixed 5 + 2; Dwarven Toughness 1 per level.
        Assert.Equal(10 + 2 + 5 + 2 + 2, stats.MaxHitPoints);
        // Second Wind counts the Fighter level, not the character level.
        Assert.Equal(2, stats.SecondWind!.Maximum);
        Assert.Equal(2, stats.ProficiencyBonus);
    }

    [Fact]
    public void InPlay_TheClassOfTheNewLevel_IsAPendingChoice_FirstAsked()
    {
        var pc = (Rpg.Systems.Srd521.Game.Srd521PlayerCharacter)Rpg.Systems.Srd521.Game.Srd521GameRules.Instance.CreateCharacter(FightTests.Thorin() with { Level = 2, Experience = 300, Multiclassing = true });
        var question = pc.PendingChoices!.Next([]).Question!;
        Assert.Contains(question.Options, o => o.Id == "rogue");

        // Staying a Fighter: the level 2 features of the Fighter follow (nothing to choose), the sheet is complete.
        pc.PendingChoices!.Apply([["fighter"]]);
        Assert.Null(pc.PendingChoices);
        Assert.Equal(["fighter"], pc.Sheet.Choices[CharacterSheet.ClassChoiceId(2)]);
    }

    [Fact]
    public void AClassWithoutItsPrimaryAbility_CannotBeTaken()
    {
        var thorin = (FightTests.Thorin() with { Level = 2, Experience = 300, Multiclassing = true }).WithChoice(CharacterSheet.ClassChoiceId(2), ["wizard"]);
        Assert.Contains(Evaluate(thorin).Errors, e => e.French.Contains("Multiclassage en Magicien : il faut au moins 13 en Intelligence"));
    }

    [Fact]
    public void TwoSpellcastingClasses_UseTheMulticlassSpellcasterTable()
    {
        // Elora with WIS 13: Wizard 1 / Cleric 2 = caster level 3: four level 1 slots and two level 2 slots.
        var elora = MagicTests.Elora() with
        {
            BaseAbilityScores = MagicTests.Elora().BaseAbilityScores with { Wisdom = 13 },
            Level = 3, Experience = 900, Multiclassing = true,
        };
        elora = elora.WithChoice(CharacterSheet.ClassChoiceId(2), ["cleric"]).WithChoice(CharacterSheet.ClassChoiceId(3), ["cleric"]);
        var stats = Evaluate(elora).Stats!;
        Assert.Equal([("wizard", 1), ("cleric", 2)], stats.Classes.Select(c => (c.Class.Id, c.Level)));
        Assert.Equal([4, 2], stats.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(Ability.Wisdom, stats.SpellcastingAbilities["cleric"]);
        Assert.Equal(Ability.Intelligence, stats.SpellcastingAbilities["wizard"]);

        // Half casters count half their levels, rounded up.
        var paladin = Catalog.Classes["paladin"].Features.SelectMany(f => f.Feature.Grants).OfType<SpellcastingGrant>().Single();
        Assert.Equal((1, 2, 2), (paladin.CasterLevels(1), paladin.CasterLevels(3), paladin.CasterLevels(4)));
    }
}
