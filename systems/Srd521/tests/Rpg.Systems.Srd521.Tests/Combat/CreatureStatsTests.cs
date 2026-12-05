using Rpg.Core.Dice;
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
}
