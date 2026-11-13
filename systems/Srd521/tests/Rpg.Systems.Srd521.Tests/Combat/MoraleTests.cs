using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Enemies lose heart: Bloodied with half their side down, a failed Wisdom save makes them flee and leave the fight.</summary>
public class MoraleTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static IEnumerable<Fight> Fights(string monster, int count, int seeds = 60)
    {
        for (ulong seed = 1; seed <= (ulong)seeds; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup(monster, count, CombatRange.Melee)], new SeededRandomSource(seed));
            CombatTactics.AutoResolve(fight);
            yield return fight;
        }
    }

    private static string Log(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void ABloodiedGoblin_WithHalfItsSideDown_MayFlee()
    {
        var fights = Fights("goblin-warrior", 3).ToList();
        Assert.Contains(fights, f => Log(f).Contains("moral (Sagesse)", StringComparison.Ordinal));
        var routed = fights.FirstOrDefault(f => f.Enemies.Any(e => e.Fled));
        Assert.True(routed is not null, Log(fights.First(f => Log(f).Contains("perd courage", StringComparison.Ordinal))));
        var fled = routed.Enemies.First(e => e.Fled);
        Assert.True(fled.Dead);
        Assert.False(fled.Killed);
        Assert.Equal("enfui (vivant)", Fight.OutOfFightName(fled).French);
        Assert.Contains("perd courage et cherche à fuir", Log(routed));
        Assert.Contains("s’enfuit et quitte le combat", Log(routed));
        Assert.Contains(routed.Log, e => e.Highlight?.French.Contains("perd courage") == true);
        // Saved and restored.
        var restored = Fight.Restore(Catalog, routed.Save(), new SeededRandomSource(1));
        Assert.True(restored.Find(fled.Id).Fled);
    }

    [Fact]
    public void Undead_NeverLoseHeart()
    {
        Assert.False(Fight.HasMorale(Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("skeleton", 1, CombatRange.Far)], new SeededRandomSource(1)).Enemies[0]));
        Assert.All(Fights("skeleton", 3, 20), f => Assert.DoesNotContain("moral (Sagesse)", Log(f)));
    }

    [Fact]
    public void ALoneUnhurtEnemy_HoldsItsGround()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new SeededRandomSource(2));
        Assert.True(Fight.HasMorale(fight.Enemies[0]));
        Assert.DoesNotContain("moral", Log(fight));
    }
}
