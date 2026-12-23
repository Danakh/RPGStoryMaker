using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Druid levels 1–5: Druidic, Primal Order, Wild Shape, Circle of the Land (Land's Aid), Wild Resurgence, Faerie Fire.</summary>
public class DruidTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Halfling Druid (Criminal), Warden: WIS 15 (spell DC 12), leather armor and shield (AC 15).</summary>
    internal static CharacterSheet Brin(int level = 1)
    {
        var sheet = new CharacterSheet
        {
            Id = "brin", Name = "Brin", SpeciesId = "halfling", BackgroundId = "criminal", ClassId = "druid",
            BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 14, Constitution: 13, Intelligence: 10, Wisdom: 15, Charisma: 12),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 1, [Ability.Constitution] = 1, [Ability.Intelligence] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["halfling", "elvish"],
                ["class.druid.skills"] = ["Nature", "Perception"],
                ["class.druid.cantrips"] = ["starry-wisp", "guidance"],
                ["class.druid.prepared"] = ["cure-wounds", "faerie-fire", "entangle", "thunderwave"],
                ["class.druid.primalOrder"] = ["warden"],
            },
        };
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A");
        if (level >= 2)
            sheet = sheet.WithChoice("class.druid.wildShapeForms", ["wolf", "boar", "riding-horse", "rat"]).WithChoice("class.druid.prepared2", ["healing-word"]);
        if (level >= 3)
            sheet = sheet.WithChoice("class.druid.subclass", ["circle-of-the-land"]).WithChoice("class.druid.land", ["temperate"]).WithChoice("class.druid.prepared3", ["barkskin"]);
        if (level >= 4)
            sheet = sheet.WithChoice("class.druid.cantrips4", ["druidcraft"]).WithChoice("class.druid.prepared4", ["pass-without-trace"])
                .WithChoice("class.druid.wildShapeForms4", ["giant-rat", "spider"])
                .WithChoice("class.druid.feat4", ["ability-score-improvement"]).WithChoice("class.druid.feat4/feat.abilityScoreImprovement.increases", ["Wisdom", "Wisdom"]);
        if (level >= 5)
            sheet = sheet.WithChoice("class.druid.prepared5", ["revivify", "dispel-magic"]);
        return CharacterCreation.WithFullHitPoints(sheet with { Level = level, Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
    }

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, int count, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, count, range)], new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void Level1_Druidic_PrimalOrder_AndSpells()
    {
        var stats = Stats(Brin());
        Assert.Contains("druidic", stats.Languages);
        Assert.Contains(stats.Spells, s => s.Spell.Id == "speak-with-animals");
        Assert.Contains(WeaponCategory.Martial, stats.WeaponCategories);
        Assert.Equal(15, stats.ArmorClass.Total);
        Assert.Equal(12, stats.SpellSaveDc(Ability.Wisdom));
        Assert.Contains("herbalism-kit", stats.ToolProficiencies);

        // Wild Shape forms: Beasts of CR 1/4 or less.
        var forms = CharacterEvaluator.Evaluate(Brin(2) with { Choices = Brin(2).Choices.Where(c => c.Key != "class.druid.wildShapeForms").ToDictionary() }, Catalog)
            .PendingChoices.Single(c => c.ChoiceId == "class.druid.wildShapeForms");
        Assert.Contains(forms.Options, o => o.Id == "wolf");
        Assert.DoesNotContain(forms.Options, o => o.Id is "goblin-warrior" or "zombie");
    }

    [Fact]
    public void WildShape_TakesTheBeastsStatistics_AndKeepsHitPoints()
    {
        var fight = Start(Brin(2), "goblin-warrior", 1, CombatRange.Melee, 20, 1);
        int hp = fight.Player.HitPoints;
        FightCommands.Execute(fight, "forme loup");
        Assert.Equal(12, fight.Player.ArmorClass);
        Assert.Equal(2, fight.Player.TemporaryHitPoints);
        Assert.Equal(hp, fight.Player.HitPoints);
        Assert.Equal(40, fight.Speed(fight.Player));
        Assert.Equal(["bite"], fight.AttacksOf(fight.Player).Select(o => o.Id));
        Assert.Equal("Impossible de lancer un sort sous une Forme sauvage.", fight.CanCast("starry-wisp", "goblin-warrior")!.French);
        fight.Attack("bite", "goblin-warrior");
        fight.EndTurn();
        FightCommands.Execute(fight, "reprendre");
        Assert.Equal(15, fight.Player.ArmorClass);
        Assert.Contains("Brin reprend sa forme", Text(fight));
        Assert.Equal(1, fight.RemainingWildShapes);
    }

    [Fact]
    public void WildShape_TakesTheBeastsPhysicalScores_AndKeepsTheCharactersProficiencies()
    {
        var fight = Start(Brin(2), "goblin-warrior", 1, CombatRange.Far, 20, 1);
        var own = Stats(Brin(2));
        fight.WildShape("wolf");
        var wolf = fight.CreatureOf(fight.Player);
        // Wolf: Strength 14, Dexterity 15, Constitution 12; Stealth +4 and Perception +5 written in its stat block.
        Assert.Equal(-1, own.SavingThrowModifier(Ability.Strength));
        Assert.Equal(2, wolf.SavingThrowModifier(Ability.Strength));
        Assert.Equal(1, wolf.SavingThrowModifier(Ability.Constitution));
        Assert.Equal(2, wolf.BuildTest(D20TestSpec.Check(Skill.Athletics)).TotalModifier);
        // Stealth: the wolf's Dexterity with Brin's proficiency (Criminal), as high as the stat block's +4.
        Assert.Equal(4, wolf.BuildTest(D20TestSpec.Check(Skill.Stealth)).TotalModifier);
        // Wisdom and its proficient save are Brin's own.
        Assert.Equal(own.SavingThrowModifier(Ability.Wisdom), wolf.SavingThrowModifier(Ability.Wisdom));
        Assert.Equal(own.SkillModifier(Skill.Nature), wolf.BuildTest(D20TestSpec.Check(Skill.Nature)).TotalModifier);
    }

    [Fact]
    public void WildShape_UsesAModifierOfTheStatBlock_WhenItIsHigher()
    {
        var fight = Start(Brin(4), "goblin-warrior", 1, CombatRange.Far, 20, 1);
        fight.WildShape("giant-rat");
        // Giant Rat: Dexterity 16 (+3), Dexterity save +5 written in its stat block.
        var save = fight.CreatureOf(fight.Player).BuildTest(D20TestSpec.Save(Ability.Dexterity));
        Assert.Equal(5, save.TotalModifier);
        Assert.Contains(save.Modifiers, m => m.Source.English == "Giant Rat" && m.Value == 2);
        // Initiative: the rat's Dexterity (+3) with Alert (Criminal), which Brin keeps.
        Assert.Equal(3 + 2, fight.CreatureOf(fight.Player).Initiative().TotalModifier);
    }

    [Fact]
    public void WildShape_TakesTheBeastsResistances_AndMultiattack()
    {
        var badger = Fight.Start(Catalog, Brin(2) with { WildShapeForm = "giant-badger" }, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ThenTen(20, 1));
        var stats = badger.CreatureOf(badger.Player);
        Assert.Contains(DamageType.Poison, stats.Resistances);
        Assert.Equal(3, stats.SavingThrowModifier(Ability.Constitution));
        Assert.Equal(1, stats.AttacksPerAction(badger.AttacksOf(badger.Player)[0]));

        var bear = Fight.Start(Catalog, Brin(2) with { WildShapeForm = "brown-bear" }, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ThenTen(20, 1));
        Assert.Equal(2, bear.CreatureOf(bear.Player).AttacksPerAction(bear.AttacksOf(bear.Player)[0]));
        Assert.DoesNotContain(DamageType.Poison, bear.CreatureOf(bear.Player).Resistances);
    }

    [Fact]
    public void WildShape_OutsideAFight_RollsWithTheBeastsScores()
    {
        var wolf = new Srd521PlayerCharacter(Brin(2) with { WildShapeForm = "wolf" }, Catalog);
        Assert.Equal(2, wolf.BuildTest(D20TestSpec.Check(Skill.Athletics)).TotalModifier);
        Assert.Equal(-1, new Srd521PlayerCharacter(Brin(2), Catalog).BuildTest(D20TestSpec.Check(Skill.Athletics)).TotalModifier);
    }

    [Fact]
    public void LandsAid_DamagesTheGroup_AndHealsInMelee()
    {
        var brin = Brin(3) with { CurrentHitPoints = 5 };
        var fight = Start(brin, "goblin-warrior", 2, CombatRange.Melee, 20, 1, 1, /* 2d6 */ 3, 3, /* saves */ 2, 2, /* heal 2d6 */ 4, 4);
        FightCommands.Execute(fight, "aval de la terre 1");
        Assert.Equal(10 - 6, fight.Enemies[0].HitPoints);
        Assert.Equal(10 - 6, fight.Enemies[1].HitPoints);
        Assert.Equal(13, fight.Player.HitPoints);
        Assert.Contains(Stats(Brin(3)).Spells, s => s.Spell.Id == "misty-step");
        Assert.Contains(Stats(Brin(5)).Spells, s => s.Spell.Id == "lightning-bolt");
    }

    [Fact]
    public void WildResurgence_SpendsASpellSlot_WhenNoUseIsLeft()
    {
        var brin = Brin(5).WithExpendedUse(CharacterStats.WildShapeId, 2);
        var fight = Start(brin, "goblin-warrior", 1, CombatRange.Far, 20, 1);
        Assert.Null(fight.CanWildShape("wolf"));
        fight.WildShape("wolf");
        Assert.Contains("Regain sauvage : un emplacement du niveau 1 redonne une utilisation de Forme sauvage.", Text(fight));
        Assert.Equal(1, fight.ResultingSheet.ExpendedUses[CharacterStats.SpellSlotId(1)]);
    }

    [Fact]
    public void FaerieFire_GivesAdvantage_AgainstOutlinedCreatures()
    {
        var fight = Start(Brin(), "goblin-warrior", 1, CombatRange.Near, 20, 1, /* save */ 2);
        fight.CastSpell("lueurs féeriques", "goblin-warrior");
        Assert.Contains("Combattant gobelin est entouré de lueurs", Text(fight));
        var goblin = fight.Enemies[0];
        var setup = fight.BuildAttack(fight.Player, fight.AttacksOf(fight.Player)[0], goblin, fight.Distance(fight.Player, goblin));
        Assert.Contains(setup.AdvantageSources, a => a.Source.French == "cible illuminée");
    }
}
