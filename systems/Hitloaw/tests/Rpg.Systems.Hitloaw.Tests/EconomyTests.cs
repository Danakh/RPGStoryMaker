using Rpg.Core.Dice;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Cli;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>The world is harsh for its natives; danger and an isekai hero's bonus points are what goes fast (RULES.md, 8.4).</summary>
public class EconomyTests
{
    private const int DayOfWork = 2 * Terms.CopperPerSilver;

    private static MonsterStats Monster(string id) => (MonsterStats)Catalog.Instance.FindCreature(id)!;

    [Fact]
    public void AMonster_LeavesMoreCharges_TheDeeperItLives()
    {
        Assert.Equal(1, Monster("walking-bramble-1").Charges);
        Assert.Equal(12, Monster("cave-ram-5").Charges);
        Assert.Equal(200, Monster("iron-troll-20").Charges);
        Assert.Equal(10, Monster("boss-walking-bramble-1").Charges);
    }

    [Fact]
    public void AMonsterCard_IsARareStrokeOfLuck()
    {
        var random = new SeededRandomSource(5);
        int cards = Enumerable.Range(0, 20_000).Sum(_ => Spoils.Draw([Monster("hopping-coral-8")], random).Count(l => l.Item.CardOf is not null));
        Assert.InRange(cards, 8, 35);
    }

    [Fact]
    public void Natives_EarnLessThanALaborerOnTheFirstFloors_AndALivingOnlyDeeper()
    {
        var labyrinth = Livelihood.Shipped("thousand-steps");
        double Each(int level, int floor) => Livelihood.Days(Livelihood.Natives(level), labyrinth, floor, 8).Income / 4;
        Assert.True(Each(5, 2) < DayOfWork);
        Assert.True(Each(20, 15) > DayOfWork + Livelihood.Entry);
        // Even there, a winter's tax is more than a month of labyrinth, and a slave more than two.
        Assert.True(Each(20, 15) * 30 < Livelihood.Tax);
    }

    [Theory]
    [InlineData(1, 12)]
    [InlineData(4, 12 * 16)]
    public void Crystallization_MultipliesTheChargesOfWhatTheHeroFinishesOff(int level, int charges)
    {
        var hero = new HitloawCharacter(Livelihood.Isekai() with
        {
            Jobs = new Dictionary<string, JobLevel> { ["villager"] = new(60) },
            Bonus = level == 1 ? new Dictionary<string, int>() : new Dictionary<string, int> { [Isekai.Crystallization] = level },
        });
        var fight = Simulation.Play([hero], [new FoeGroup(Monster("cave-ram-5"), 1)], new SeededRandomSource(1));
        Assert.Equal(FightOutcome.Victory, fight.Outcome);
        Assert.Equal(charges, hero.Sheet.ManaStone);
    }

    [Fact]
    public void TwoBandits_AreDangerousForTwoNatives() =>
        Assert.InRange(Simulation.Run([.. Livelihood.Natives(6).Take(2)], [new FoeGroup(Catalog.Instance.FindCreature("outlaw-7")!, 1), new FoeGroup(Catalog.Instance.FindCreature("outlaw-5")!, 1)], 100).WinRate, 0.2, 0.85);
}
