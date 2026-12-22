using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>The year: the winter tax, ordinary life, and the Dragonkin's needs.</summary>
public class LifeTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static Surroundings On(long day, int minute = 600) => new("town", LightLevel.Bright, Time: day * GameTime.MinutesPerDay + minute);

    private static (HitloawParty Party, HitloawCharacter Hero) Alone(string job = "villager", int level = 5, string species = "human")
    {
        var hero = new HitloawCharacter(CharacterBuilder.Recruit("Hale", Content.FindSpecies(species), Content.Job(job), level));
        var party = new HitloawParty(new Party(hero));
        party.Perceive(On(0));
        return (party, hero);
    }

    [Fact]
    public void TheTax_FallsEachWinter_AndIsLateOnceTheWinterIsOver()
    {
        var (party, hero) = Alone();
        hero.Sheet = hero.Sheet with { Money = 25 * Terms.CopperPerGold };
        Assert.IsType<GmActionRejected>(hero.Apply(GmAction.Create(HitloawGameRules.PayTax, new { })));
        party.Perceive(On(Calendar.WinterStart));
        Assert.Equal(1, hero.TaxesOwed);
        Assert.Contains("owes the tax", party.Describe()[Language.English]);
        party.Perceive(On(Calendar.DaysPerYear));
        Assert.True(hero.TaxLate);
        Assert.Contains("bound as a slave", party.Describe()[Language.English]);
        Assert.IsType<GmActionApplied>(hero.Apply(GmAction.Create(HitloawGameRules.PayTax, new { })));
        Assert.Equal(15 * Terms.CopperPerGold, hero.Sheet.Money);
        Assert.False(hero.TaxLate);
        Assert.Equal(0, hero.TaxesOwed);
    }

    [Fact]
    public void TwoYearsOfOrdinaryLife_AreWorthALevel_UpToThirtyForACivilianJob()
    {
        var (_, villager) = Alone("villager", 29);
        var result = Assert.IsType<GmActionApplied>(villager.Apply(GmAction.Create(HitloawGameRules.SpendDowntime, new { days = 3 * Calendar.DaysPerLevel - 10 })));
        Assert.Equal(30, villager.Sheet.Level);
        Assert.Equal((3 * Calendar.DaysPerLevel - 10) * GameTime.MinutesPerDay, result.Elapsed);
        var (_, warrior) = Alone("warrior", 9);
        warrior.Apply(GmAction.Create(HitloawGameRules.SpendDowntime, new { days = 400 }));
        Assert.Equal(9, warrior.Sheet.Level);
        warrior.Apply(GmAction.Create(HitloawGameRules.SpendDowntime, new { days = 360 }));
        Assert.Equal(10, warrior.Sheet.Level);
        Assert.Equal(40, warrior.Sheet.DowntimeDays);
    }

    [Fact]
    public void ADragonkin_WeakensWithoutShellMeat_AndIsSlowAtDawn()
    {
        var (party, hero) = Alone("villager", 5, "dragonkin");
        int str = hero.Stats[Stat.Str];
        party.Perceive(On(Calendar.ShellMealEvery + 1));
        Assert.Equal(str - 2, hero.Stats[Stat.Str]);
        hero.Receive(HitloawCharacter.ShellMeat, 1);
        Assert.IsType<GmRollRequired>(hero.Apply(GmAction.Create(HitloawGameRules.UseItem, new { item = HitloawCharacter.ShellMeat })));
        hero.Roll(GmAction.Create(HitloawGameRules.UseItem, new { item = HitloawCharacter.ShellMeat }), new SeededRandomSource(1));
        Assert.Equal(str, hero.Stats[Stat.Str]);

        party.Perceive(On(12, 5 * 60));
        var (roll, _) = hero.RollCheck(Stat.Str, null, 13, RollBias.Normal, new ScriptedRandomSource(9, 2, 3));
        Assert.Equal(5, roll.Natural);
        party.Perceive(On(12, 12 * 60));
        (roll, _) = hero.RollCheck(Stat.Str, null, 13, RollBias.Normal, new ScriptedRandomSource(9, 2, 3));
        Assert.Equal(11, roll.Natural);
    }
}
