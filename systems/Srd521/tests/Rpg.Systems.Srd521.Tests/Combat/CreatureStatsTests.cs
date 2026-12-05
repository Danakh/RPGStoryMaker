using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary><see cref="ICreatureStats"/>: one shape for a creature's body and defenses, whether it has a sheet or a stat block.</summary>
public class CreatureStatsTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static Fight Start(CharacterSheet hero, string enemies, params FightCompanion[] companions) =>
        Fight.Start(Catalog, hero, Encounters.Parse(Catalog, enemies, CombatRange.Far), new SeededRandomSource(1), companions: companions);

    [Fact]
    public void AMonster_IsReadFromItsStatBlock()
    {
        var fight = Start(FightTests.Thorin(), "zombie");
        var zombie = fight.Enemies.Single();
        var creature = fight.CreatureOf(zombie);
        var block = Catalog.Monsters["zombie"];
        Assert.Equal((block.Size, block.Speed, block.Darkvision), (creature.Size, creature.Speed, creature.Darkvision));
        Assert.Contains(DamageType.Poison, creature.Immunities);
        Assert.Contains(Condition.Poisoned, creature.ConditionImmunities);
        Assert.Equal(0, fight.DefenseFactor(zombie, DamageType.Poison));
    }

    [Fact]
    public void APartyCharacter_IsReadFromTheirSheet()
    {
        var fight = Start(FightTests.Thorin(), "zombie");
        var stats = fight.StatsOf(fight.Player);
        var creature = fight.CreatureOf(fight.Player);
        Assert.Equal((stats.Size, stats.Speed, stats.Darkvision), (creature.Size, creature.Speed, creature.Darkvision));
        Assert.Empty(creature.Immunities);
    }

    [Fact]
    public void Resistances_AreTheTargetsOwn_NotTheActingCharacters()
    {
        // Mira (human) leads, Thorin (dwarf, Dwarven Resilience) follows: whoever acts, Poison is halved on Thorin only.
        var fight = Start(SpellActionTests.Mira(), "zombie", new FightCompanion("thorin", FightTests.Thorin(), CompanionTactics.Parse("fighter")));
        var thorin = fight.CompanionOf("thorin")!;
        Assert.Equal(0.5, fight.DefenseFactor(thorin, DamageType.Poison));
        Assert.Equal(1, fight.DefenseFactor(fight.Player, DamageType.Poison));
    }

    [Fact]
    public void SavesAndChecks_TakeTheSheetsOrTheStatBlocksBonus_AndTheCreaturesConditions()
    {
        var fight = Start(FightTests.Thorin(), "zombie");
        var zombie = fight.Enemies.Single();
        var block = Catalog.Monsters["zombie"];
        var save = fight.CreatureOf(zombie).BuildTest(D20TestSpec.Save(Ability.Wisdom, 10));
        Assert.Equal(block.SavingThrow(Ability.Wisdom), save.TotalModifier);
        Assert.Equal(block.SkillModifier(Skill.Perception), fight.CreatureOf(zombie).BuildTest(D20TestSpec.Check(Skill.Perception)).TotalModifier);
        Assert.Equal(zombie.InitiativeModifier, fight.CreatureOf(zombie).Initiative().TotalModifier);

        // Poisoned: Disadvantage on ability checks, whoever makes them.
        zombie.Conditions = zombie.Conditions.With(Condition.Poisoned);
        fight.Player.Conditions = fight.Player.Conditions.With(Condition.Poisoned);
        Assert.Equal(RollMode.Disadvantage, fight.CreatureOf(zombie).BuildTest(D20TestSpec.Check(Ability.Strength)).EffectiveMode);
        Assert.Equal(RollMode.Disadvantage, fight.CreatureOf(fight.Player).BuildTest(D20TestSpec.Check(Ability.Strength)).EffectiveMode);
        Assert.Equal(fight.StatsOf(fight.Player).SavingThrowModifier(Ability.Constitution), fight.CreatureOf(fight.Player).SavingThrowModifier(Ability.Constitution));
    }

    [Fact]
    public void Attacks_AreTheStatBlocksOrTheSheets_AndTheirCountPerAction()
    {
        var fight = Start(FightTests.Thorin(), "brown-bear");
        var bear = fight.Enemies.Single();
        var creature = fight.CreatureOf(bear);
        Assert.Equal(["bite", "claw"], creature.Attacks.Select(o => o.Id));
        Assert.Equal(2, creature.AttacksPerAction(creature.Attacks[0]));

        var hero = fight.CreatureOf(fight.Player);
        var stats = fight.StatsOf(fight.Player);
        Assert.Equal(AttackOptions.ForCharacter(() => stats, Catalog).Select(o => o.Id), hero.Attacks.Select(o => o.Id));
        Assert.All(hero.Attacks, o => Assert.Equal(stats.AttacksWith(o.ItemId), hero.AttacksPerAction(o)));
        Assert.Equal(hero.Attacks.Select(o => o.Id), fight.AttacksOf(fight.Player).Select(o => o.Id));
    }

    [Fact]
    public void SpellFigures_AreTheStatBlocksSpellcasting_WithTheMonstersConditions()
    {
        var fight = Start(FightTests.Thorin(), "cultist-fanatic");
        var fanatic = fight.Enemies.Single();
        var creature = fight.CreatureOf(fanatic);
        Assert.Equal(12, creature.SpellSaveDc(Ability.Wisdom));
        Assert.Equal(4, creature.SpellAttack(Ability.Wisdom).TotalModifier);
        fanatic.Conditions = fanatic.Conditions.With(Condition.Poisoned);
        Assert.Equal(RollMode.Disadvantage, fight.CreatureOf(fanatic).SpellAttack(Ability.Wisdom).EffectiveMode);
    }

    [Fact]
    public void ASpellAttackInAFight_TakesTheItemBonusOfTheSheet()
    {
        // Wand of the War Mage +2: +2 to spell attack rolls, counted by the sheet and by the fight alike.
        var elora = Characters.MagicTests.Elora();
        elora = Equipment.Equip(elora with { Inventory = [.. elora.Inventory, new InventoryEntry("wand-of-the-war-mage-2")] }, Catalog, "wand-of-the-war-mage-2").Sheet;
        var fight = Start(elora, "zombie");
        var stats = fight.StatsOf(fight.Player);
        var fireBolt = stats.Spells.First(s => s.Spell.Id == "fire-bolt");
        var setup = fight.SpellAttackOption(fireBolt).BuildTest();
        Assert.Equal(stats.SpellAttackBonus(Ability.Intelligence), setup.TotalModifier);
        Assert.Contains(setup.Modifiers, m => m.Value == 2);
    }

    [Fact]
    public void RaiseDeadsPenalty_WeighsOnceOnAnAttackRoll()
    {
        var fight = Start(FightTests.Thorin() with { D20Penalty = 4 }, "zombie");
        var zombie = fight.Enemies.Single();
        var option = fight.AttacksOf(fight.Player).First(o => o.Melee);
        var setup = fight.BuildAttack(fight.Player, option, zombie, CombatRange.Melee);
        Assert.Single(setup.Modifiers, m => m.Value == -4);
        Assert.Equal(option.BuildTest().TotalModifier, setup.TotalModifier);
    }
}
