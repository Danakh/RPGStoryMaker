using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Characters;
using Rpg.Systems.Srd521.Tests.Classes;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Level 3: the SRD subclasses (Champion, Thief, Life Domain, Evoker) and Steady Aim.</summary>
public class SubclassTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>The character raised to level 3 by its Experience Points, with its subclass and the level 2–3 choices.</summary>
    internal static CharacterSheet Level3(CharacterSheet sheet, string subclass) =>
        Advancement.Apply(sheet with { Experience = 900 }, Catalog).Sheet.WithChoice($"class.{sheet.ClassId}.subclass", [subclass]);

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void Advancement_ReachesLevel3_AndAsksForTheSubclass()
    {
        var (sheet, note) = Advancement.Apply(FightTests.Thorin() with { Experience = 900 }, Catalog);

        Assert.Equal(3, sheet.Level);
        Assert.Contains("Niveau 3 atteint", note!.French);
        Assert.Contains("Sous-classe de Guerrier", note.French);
        var choice = Assert.Single(CharacterEvaluator.Evaluate(sheet, Catalog).PendingChoices);
        Assert.Equal("class.fighter.subclass", choice.ChoiceId);
        Assert.Equal(["champion"], choice.Options.Select(o => o.Id));
        Assert.Equal(Advancement.LevelCap(Catalog.Classes["fighter"]), Advancement.Apply(sheet with { Experience = 1000000 }, Catalog).Sheet.Level);
    }

    [Fact]
    public void Champion_ScoresACriticalHitOn19_AndHasAdvantageOnAthleticsAndInitiative()
    {
        var thorin = Level3(FightTests.Thorin(), "champion");
        var stats = CharacterEvaluator.Evaluate(thorin, Catalog).Stats!;
        Assert.Equal(19, stats.CriticalMinimum);
        Assert.Contains(stats.BuildTest(D20TestSpec.Check(Skill.Athletics)).AdvantageSources,
            s => s.Source.French == "Athlète accompli" && s.Mode == RollMode.Advantage);

        var dice = new int[] { /* Initiative with Advantage */ 2, 15, /* goblin */ 1, /* attack */ 19 }.Concat(Enumerable.Repeat(1, 12)).ToArray();
        var fight = Fight.Start(Catalog, thorin, [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource(dice));
        Assert.Contains("Thorin 16", Text(fight)); // the higher die, 15, + 1 (Dexterity)
        fight.Attack("greatsword", "goblin-warrior");
        Assert.Contains("Coup critique !", Text(fight));
    }

    [Fact]
    public void SteadyAim_GivesAdvantage_WithoutMoving_AndSpeedDropsToZero()
    {
        var pip = Equipment.Equip(Level3(FightTests.Pip(), "thief"), Catalog, "shortbow").Sheet;
        var fight = Fight.Start(Catalog, pip, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1]));
        var pc = fight.Player;
        Assert.Null(fight.CanSteadyAim());

        Assert.True(FightCommands.Execute(fight, "visée"));
        Assert.Equal(0, pc.MovementLeft);
        Assert.True(pc.BonusActionUsed);
        var shortbow = fight.AttacksOf(pc).Single(o => o.Id == "shortbow");
        Assert.Contains(fight.BuildAttack(pc, shortbow, fight.Enemies[0], 30).AdvantageSources, s => s.Source.French == "Visée appliquée");
        Assert.NotNull(fight.CanSteadyAim());
        Assert.Equal(2, CharacterEvaluator.Evaluate(pip, Catalog).Stats!.SneakAttack!.Count);
    }

    /// <summary>With an action or a Bonus Action but not both, the automatic turn attacks rather than aims.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SteadyAim_DoesNotTakeThePlaceOfTheAttack_OfASlowedCharacter(bool slowed)
    {
        var pip = Equipment.Equip(Level3(FightTests.Pip(), "thief"), Catalog, "shortbow").Sheet;
        var fight = Fight.Start(Catalog, pip, [new EnemyGroup("ogre", 1, CombatRange.Near)], new ThenTen(20, 1));
        if (slowed)
            fight.Player.Hindrances = [new Hindrance(MonsterHindrance.Slowed, "stone-golem", "slow", Ability.Wisdom, 17, 0)];
        CombatTactics.PlayPlayerTurn(fight);
        Assert.Contains("Pip → Ogre, Arc court", Text(fight));
        Assert.Equal(!slowed, Text(fight).Contains("Visée appliquée"));
    }

    [Fact]
    public void SteadyAim_IsNotPossibleAfterMoving()
    {
        var fight = Fight.Start(Catalog, Level3(FightTests.Pip(), "thief"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1]));
        fight.Approach("goblin-warrior");
        Assert.NotNull(fight.CanSteadyAim());
    }

    [Fact]
    public void LifeDomain_PreparesItsSpells_AndPreserveLifeHealsUpToHalf()
    {
        var mira = FightSpellTests.MiraLevel3() with { CurrentHitPoints = 3 };
        var stats = CharacterEvaluator.Evaluate(mira, Catalog).Stats!;
        Assert.Empty(CharacterEvaluator.Evaluate(mira, Catalog).Errors);
        Assert.Contains(stats.Spells, s => s.Spell.Id == "aid");
        Assert.Contains(stats.Spells, s => s.Spell.Id == "lesser-restoration");
        Assert.Single(stats.Spells, s => s.Spell.Id == "cure-wounds"); // already prepared: not twice

        var fight = Fight.Start(Catalog, mira, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new ScriptedRandomSource([20, 1]));
        Assert.Null(fight.CanPreserveLife());
        Assert.True(FightCommands.Execute(fight, "survivance"));
        Assert.Equal(stats.MaxHitPoints / 2, fight.Player.HitPoints);
        Assert.Equal(1, fight.RemainingChannelDivinity);
        Assert.NotNull(fight.CanPreserveLife()); // the action is spent
    }

    [Fact]
    public void Evoker_Level5_AddsOneFreeEvocationSpellOfLevel3()
    {
        var elora = Level3SpellTests.Elora5();
        Assert.Contains("lightning-bolt", elora.Choices["class.wizard.evocationSavant5"]);
        Assert.True(CharacterEvaluator.Evaluate(elora, Catalog).IsComplete);
        var without = elora with { Choices = elora.Choices.Where(c => c.Key != "class.wizard.evocationSavant5").ToDictionary(c => c.Key, c => c.Value) };
        var choice = Assert.Single(CharacterEvaluator.Evaluate(without, Catalog).PendingChoices);
        Assert.Equal("class.wizard.evocationSavant5", choice.ChoiceId);
        Assert.Contains(choice.Options, o => o.Id == "lightning-bolt");
        Assert.DoesNotContain(choice.Options, o => o.Id == "fireball"); // chosen for the spellbook already
        Assert.DoesNotContain(choice.Options, o => o.Id == "fear"); // Necromancy
    }

    [Fact]
    public void Evoker_ChoosesEvocationSpells_AndPotentCantripHurtsOnAMiss()
    {
        var elora = MagicTests.Elora()
            .WithChoice("class.wizard.spellbook2", ["shield", "charm-person"]).WithChoice("class.wizard.prepared2", ["thunderwave"])
            .WithChoice("class.wizard.scholar", ["Investigation"]).WithChoice("class.wizard.spellbook3", ["web", "misty-step"])
            .WithChoice("class.wizard.prepared3", ["web"]).WithChoice("class.wizard.subclass", ["evoker"]) with { Level = 3, Experience = 2700 };
        var choice = Assert.Single(CharacterEvaluator.Evaluate(elora, Catalog).PendingChoices);
        Assert.Equal("class.wizard.evocationSavant", choice.ChoiceId);
        Assert.Contains(choice.Options, o => o.Id == "scorching-ray");
        Assert.Contains(choice.Options, o => o.Id == "shatter");
        Assert.DoesNotContain(choice.Options, o => o.Id == "magic-missile"); // already in the spellbook
        Assert.DoesNotContain(choice.Options, o => o.Id == "invisibility"); // Illusion

        elora = elora.WithChoice("class.wizard.evocationSavant", ["scorching-ray", "shatter"]);
        var fight = Fight.Start(Catalog, elora, [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new ScriptedRandomSource([20, 1, /* miss */ 2, /* 1d10 */ 8]));
        fight.CastSpell("fire-bolt", "goblin-warrior");
        Assert.Equal(10 - 4, fight.Enemies[0].HitPoints);
        Assert.Contains("Sort mineur appuyé", Text(fight));
    }
}
