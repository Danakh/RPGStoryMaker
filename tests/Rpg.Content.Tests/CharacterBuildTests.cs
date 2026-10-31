using Rpg.Rules.Abilities;
using Rpg.Rules.Characters;
using Rpg.Rules.Checks;
using Rpg.Rules.Conditions;
using Rpg.Rules.Definitions;
using Rpg.Rules.Dice;

namespace Rpg.Content.Tests;

/// <summary>End-to-end character creation against the real SRD content.</summary>
public class CharacterBuildTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Sheet(string species, string background, string @class, AbilityScores scores,
        Dictionary<Ability, int> increases, Dictionary<string, string[]> choices, Size? size = null) => new()
        {
            Id = "test",
            Name = "Test",
            SpeciesId = species,
            BackgroundId = background,
            ClassId = @class,
            Size = size,
            BaseAbilityScores = scores,
            AbilityIncreases = increases,
            Choices = choices.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value),
        };

    /// <summary>Dwarf Fighter (Soldier), standard array, Defense fighting style, starting gear A/A.</summary>
    private static CharacterSheet DwarfFighter()
    {
        var sheet = Sheet("dwarf", "soldier", "fighter",
            new AbilityScores(Strength: 15, Dexterity: 13, Constitution: 14, Intelligence: 10, Wisdom: 12, Charisma: 8),
            new() { [Ability.Strength] = 2, [Ability.Constitution] = 1 },
            new()
            {
                ["creation.languages"] = ["dwarvish", "giant"],
                ["background.soldier.gamingSet"] = ["dice-set"],
                ["class.fighter.skills"] = ["Perception", "Survival"],
                ["class.fighter.fightingStyle"] = ["fighting-style-defense"],
                ["class.fighter.weaponMastery"] = ["greatsword", "flail", "javelin"],
            });
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A");
        return CharacterCreation.WithFullHitPoints(sheet, Catalog);
    }

    /// <summary>Halfling Rogue (Criminal), point buy.</summary>
    private static CharacterSheet HalflingRogue(string[]? rogueSkills = null) =>
        Sheet("halfling", "criminal", "rogue",
            new AbilityScores(Strength: 8, Dexterity: 15, Constitution: 14, Intelligence: 12, Wisdom: 13, Charisma: 10),
            new() { [Ability.Dexterity] = 2, [Ability.Constitution] = 1 },
            new()
            {
                ["creation.languages"] = ["halfling", "elvish"],
                ["class.rogue.skills"] = rogueSkills ?? ["Acrobatics", "Perception", "Investigation", "Deception"],
                ["class.rogue.expertise"] = ["Stealth", "Perception"],
                ["class.rogue.language"] = ["draconic"],
                ["class.rogue.weaponMastery"] = ["dagger", "shortbow"],
            });

    [Fact]
    public void DwarfFighter_IsCompleteWithExpectedStats()
    {
        var evaluation = CharacterEvaluator.Evaluate(DwarfFighter(), Catalog);
        Assert.True(evaluation.IsComplete, string.Join("\n", evaluation.Errors.Concat(evaluation.PendingChoices.Select(p => p.Prompt))));
        var stats = evaluation.Stats!;

        Assert.Equal(17, stats.Abilities.Strength);
        Assert.Equal(15, stats.Abilities.Constitution);
        Assert.Equal(2, stats.ProficiencyBonus);
        Assert.Equal(10 + 2 + 1, stats.MaxHitPoints); // d10 + CON + Dwarven Toughness
        Assert.Equal(stats.MaxHitPoints, stats.Sheet.CurrentHitPoints);
        Assert.Equal(120, stats.Darkvision);
        Assert.Contains(DamageType.Poison, stats.Resistances);
        Assert.Equal(30, stats.Speed);

        // Chain mail 16 + Defense 1, no Dexterity for heavy armor
        Assert.Equal(17, stats.ArmorClass.Total);
        Assert.Equal(("Cotte de mailles", "Chain Mail"), (stats.EquippedArmor!.Name.French, stats.EquippedArmor.Name.English));
        Assert.Empty(stats.Warnings);

        Assert.Equal(3 + 2, stats.SkillModifier(Skill.Athletics));   // Soldier skill
        Assert.Equal(1 + 2, stats.SkillModifier(Skill.Perception));  // class choice
        Assert.Equal(1, stats.SkillModifier(Skill.Stealth));         // not proficient
        Assert.Equal(3 + 2, stats.SavingThrowModifier(Ability.Strength));
        Assert.Equal(-1, stats.SavingThrowModifier(Ability.Charisma));
        Assert.Equal(13, stats.PassivePerception);

        Assert.Equal(["common", "dwarvish", "giant"], stats.Languages.Order());
        Assert.Contains("dice-set", stats.ToolProficiencies);
        Assert.Contains("savage-attacker", stats.Feats);
        Assert.Contains("fighting-style-defense", stats.Feats);
        Assert.Equal(["flail", "greatsword", "javelin"], stats.WeaponMasteries.Order());
    }

    [Fact]
    public void DwarfFighter_StartingEquipmentIsUnpackedAndMerged()
    {
        var sheet = DwarfFighter();

        Assert.Equal(Money.Gp(4 + 14), sheet.Purse);
        Assert.Equal(8, sheet.Inventory.Single(e => e.ItemId == "javelin").Quantity);
        Assert.Equal(10, sheet.Inventory.Single(e => e.ItemId == "torch").Quantity);
        Assert.Contains(sheet.Inventory, e => e.ItemId == "dice-set");
        Assert.DoesNotContain(sheet.Inventory, e => e.ItemId == "dungeoneers-pack");
        Assert.True(sheet.Inventory.Single(e => e.ItemId == "chain-mail").Equipped);
    }

    [Fact]
    public void ChainMail_GivesStealthDisadvantage()
    {
        var stats = CharacterEvaluator.Evaluate(DwarfFighter(), Catalog).Stats!;

        Assert.Equal(RollMode.Disadvantage, stats.BuildTest(D20TestSpec.Check(Skill.Stealth)).EffectiveMode);
        Assert.Equal(RollMode.Normal, stats.BuildTest(D20TestSpec.Check(Skill.Perception)).EffectiveMode);
    }

    [Fact]
    public void Dwarf_HasAdvantageOnSavesAgainstPoison()
    {
        var stats = CharacterEvaluator.Evaluate(DwarfFighter(), Catalog).Stats!;
        var save = D20TestSpec.Save(Ability.Constitution) with { Against = Condition.Poisoned };

        Assert.Equal(RollMode.Advantage, stats.BuildTest(save).EffectiveMode);
        Assert.Equal(RollMode.Normal, stats.BuildTest(D20TestSpec.Save(Ability.Constitution)).EffectiveMode);
    }

    [Fact]
    public void HeavyArmorWithoutStrength_ReducesSpeed()
    {
        var weak = DwarfFighter() with { BaseAbilityScores = new AbilityScores(8, 13, 14, 10, 12, 15), AbilityIncreases = new Dictionary<Ability, int> { [Ability.Constitution] = 2, [Ability.Dexterity] = 1 } };

        var stats = CharacterEvaluator.Evaluate(weak, Catalog).Stats!;

        Assert.Equal(20, stats.Speed);
        Assert.Contains(stats.Warnings, w => w.French.Contains("Force 13 requise"));
        Assert.Contains(stats.Warnings, w => w.French.Contains("capacité")); // STR 8: 120 lb capacity
    }

    [Fact]
    public void HalflingRogue_ExpertiseLuckAndProficiencies()
    {
        var evaluation = CharacterEvaluator.Evaluate(HalflingRogue(), Catalog);
        Assert.True(evaluation.IsComplete, string.Join("\n", evaluation.Errors.Concat(evaluation.PendingChoices.Select(p => p.Prompt))));
        var stats = evaluation.Stats!;

        Assert.Equal(17, stats.Abilities.Dexterity);
        Assert.Equal(8 + 2, stats.MaxHitPoints);
        Assert.Equal(Size.Small, stats.Size);
        Assert.Equal(3 + 4, stats.SkillModifier(Skill.Stealth));       // expertise
        Assert.Equal(1 + 4, stats.SkillModifier(Skill.Perception));    // expertise
        Assert.Equal(3 + 2, stats.SkillModifier(Skill.SleightOfHand)); // criminal
        Assert.NotNull(stats.RerollNaturalOnesSource);

        Assert.True(stats.IsProficientWith(Catalog.Item<WeaponDefinition>("rapier")));     // martial, finesse
        Assert.True(stats.IsProficientWith(Catalog.Item<WeaponDefinition>("hand-crossbow"))); // martial, light
        Assert.False(stats.IsProficientWith(Catalog.Item<WeaponDefinition>("longsword")));
        Assert.Contains("thieves-cant", stats.Languages);
        Assert.Contains("draconic", stats.Languages);
    }

    [Fact]
    public void HalflingRogue_LuckRerollsNaturalOnes()
    {
        var stats = CharacterEvaluator.Evaluate(HalflingRogue(), Catalog).Stats!;

        var result = D20TestResolver.Resolve(stats.BuildTest(D20TestSpec.Check(Skill.Stealth, dc: 15)), new SequenceRandom(1, 9));

        Assert.Equal(9, result.Natural);
        Assert.Equal(9 + 7, result.Total);
        Assert.True(result.Success);
    }

    [Fact]
    public void SkillChosenTwice_IsReported()
    {
        // Stealth already comes from the Criminal background.
        var evaluation = CharacterEvaluator.Evaluate(HalflingRogue(["Acrobatics", "Perception", "Investigation", "Stealth"]), Catalog);

        Assert.Contains(evaluation.Errors, e => e.French.Contains("Discrétion"));
    }

    [Fact]
    public void ExpertiseInUnproficientSkill_IsReported()
    {
        var sheet = HalflingRogue().WithChoice("class.rogue.expertise", ["Stealth", "Arcana"]);

        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);

        Assert.Contains(evaluation.Errors, e => e.French.Contains("Arcana"));
    }

    [Fact]
    public void Conditions_AffectCharacterTests()
    {
        var sheet = HalflingRogue().WithConditions(ConditionState.None.With(Condition.Poisoned).WithExhaustion(1));
        var stats = CharacterEvaluator.Evaluate(sheet, Catalog).Stats!;

        var setup = stats.BuildTest(D20TestSpec.Check(Skill.Stealth));

        Assert.Equal(RollMode.Disadvantage, setup.EffectiveMode);
        Assert.Equal(7 - 2, setup.TotalModifier);
        Assert.Equal(7, stats.SkillModifier(Skill.Stealth)); // sheet value ignores conditions
    }

    [Fact]
    public void HumanCleric_ThaumaturgeAndVersatileFeat()
    {
        var sheet = Sheet("human", "acolyte", "cleric",
            new AbilityScores(Strength: 10, Dexterity: 12, Constitution: 14, Intelligence: 8, Wisdom: 15, Charisma: 13),
            new() { [Ability.Wisdom] = 2, [Ability.Charisma] = 1 },
            new()
            {
                ["creation.languages"] = ["celestial", "elvish"],
                ["species.human.skillful"] = ["Perception"],
                ["species.human.versatile"] = ["skilled"],
                ["feat.skilled.skills"] = ["Athletics", "Stealth", "Arcana"],
                ["class.cleric.skills"] = ["History", "Persuasion"],
                ["class.cleric.divineOrder"] = ["thaumaturge"],
            },
            size: Size.Medium);
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "B");

        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);

        // Celestial is a rare language: not allowed for the creation choice.
        Assert.Contains(evaluation.Errors, e => e.French.Contains("celestial"));

        evaluation = CharacterEvaluator.Evaluate(sheet.WithChoice("creation.languages", ["dwarvish", "elvish"]), Catalog);
        Assert.True(evaluation.IsComplete, string.Join("\n", evaluation.Errors));
        var stats = evaluation.Stats!;

        Assert.Equal(17, stats.Abilities.Wisdom);
        Assert.Equal(-1 + 2 + 3, stats.SkillModifier(Skill.Arcana));   // INT −1, Skilled, Thaumaturge (WIS +3)
        Assert.Equal(-1 + 2 + 3, stats.SkillModifier(Skill.Religion)); // INT −1, Acolyte, Thaumaturge
        Assert.Equal(-1, stats.SkillModifier(Skill.History) - 2);      // INT −1 + proficiency
        Assert.Equal(13 + 1 + 2, stats.ArmorClass.Total);              // chain shirt + DEX + shield
        Assert.Equal(Money.Gp(7 + 50), sheet.Purse);
        Assert.Equal(["magic-initiate-cleric", "skilled"], stats.Feats.Order());
    }

    [Fact]
    public void ElfWizard_WoodElfLineage()
    {
        var sheet = Sheet("elf", "sage", "wizard",
            new AbilityScores(Strength: 8, Dexterity: 14, Constitution: 13, Intelligence: 15, Wisdom: 12, Charisma: 10),
            new() { [Ability.Intelligence] = 2, [Ability.Constitution] = 1 },
            new()
            {
                ["creation.languages"] = ["elvish", "draconic"],
                ["species.elf.lineage"] = ["wood-elf"],
                ["species.elf.keenSenses"] = ["Perception"],
                ["class.wizard.skills"] = ["Investigation", "Medicine"],
            });
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A");

        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join("\n", evaluation.Errors));
        var stats = evaluation.Stats!;

        Assert.Equal(35, stats.Speed);
        Assert.Equal(60, stats.Darkvision);
        Assert.Equal(6 + 2, stats.MaxHitPoints); // CON 14
        Assert.Equal(10 + 2, stats.ArmorClass.Total); // no armor
        Assert.Equal(1, sheet.Inventory.Single(e => e.ItemId == "quarterstaff").Quantity);        // Sage
        Assert.Equal(1, sheet.Inventory.Single(e => e.ItemId == "arcane-focus-staff").Quantity);  // Wizard: Arcane Focus (Quarterstaff)
    }

    [Fact]
    public void NewSheet_ListsPendingChoicesWithValidOptions()
    {
        var sheet = Sheet("elf", "criminal", "rogue", new AbilityScores(10, 10, 10, 10, 10, 10), [], []);

        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);

        Assert.False(evaluation.IsComplete);
        var ids = evaluation.PendingChoices.Select(p => p.ChoiceId).ToList();
        Assert.Contains("species.elf.lineage", ids);
        Assert.Contains("class.rogue.skills", ids);
        Assert.Contains("class.rogue.expertise", ids);
        Assert.Contains(CharacterEvaluator.AbilityIncreasesChoiceId, ids);

        // Stealth comes from Criminal: it is not offered again by the Rogue skill choice.
        var rogueSkills = evaluation.PendingChoices.Single(p => p.ChoiceId == "class.rogue.skills");
        Assert.DoesNotContain(rogueSkills.Options, o => o.Id == "Stealth");
        Assert.Contains(rogueSkills.Options, o => o.Id == "Acrobatics");

        // Expertise is offered among skills already proficient.
        var expertise = evaluation.PendingChoices.Single(p => p.ChoiceId == "class.rogue.expertise");
        Assert.Contains(expertise.Options, o => o.Id == "Stealth");
    }

    [Theory]
    [InlineData(Ability.Strength, 2)]                 // not a Criminal ability
    [InlineData(Ability.Dexterity, 3)]                // invalid pattern
    public void InvalidAbilityIncreases_AreReported(Ability ability, int value)
    {
        var sheet = HalflingRogue() with { AbilityIncreases = new Dictionary<Ability, int> { [ability] = value, [Ability.Constitution] = 1 } };

        Assert.NotEmpty(CharacterEvaluator.Evaluate(sheet, Catalog).Errors);
    }

    [Fact]
    public void UnknownReferences_AreReported()
    {
        var evaluation = CharacterEvaluator.Evaluate(HalflingRogue() with { ClassId = "bard" }, Catalog);

        Assert.Null(evaluation.Stats);
        Assert.Contains(evaluation.Errors, e => e.French.Contains("bard"));
    }

    private sealed class SequenceRandom(params int[] values) : IRandomSource
    {
        private int _index;
        public int NextInt(int minInclusive, int maxInclusive) => values[_index++];
    }
}
