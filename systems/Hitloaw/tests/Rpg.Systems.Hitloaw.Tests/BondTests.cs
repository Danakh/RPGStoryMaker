using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>Trust, slave bonds, wills, and the duels' champions and draws.</summary>
public class BondTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static (HitloawParty Party, HitloawCharacter Hero, HitloawCharacter Companion) Pair(bool slave = false)
    {
        var hero = new HitloawCharacter(CharacterBuilder.Recruit("Hale", Content.FindSpecies("human"), Content.Job("warrior"), 12) with { Money = 50 * Terms.CopperPerGold });
        var recruit = new Recruit("Brin", "Explorer", 10, "", new Dictionary<string, string> { ["bond"] = slave ? "slave" : "contract" });
        var companion = (HitloawCharacter)HitloawGameRules.Instance.CreateCompanion(recruit)!;
        var party = new HitloawParty(new Party(hero, [new PartyMember("brin", companion)]));
        party.Perceive(new Surroundings("town", LightLevel.Bright, Time: 600));
        return (party, hero, companion);
    }

    private static GmActionResult Do(HitloawCharacter actor, string type, object arguments) => actor.Apply(GmAction.Create(type, arguments));

    [Fact]
    public void Trust_StartsAtOne_AndAtZeroAContractCompanionLeaves()
    {
        var (_, hero, brin) = Pair();
        Assert.Equal(1, brin.Sheet.Trust);
        var report = Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.ChangeTrust, new { companion = "Brin", change = "fall" }));
        Assert.Equal(0, brin.Sheet.Trust);
        Assert.Contains("companion_leaves", report.GmReport![Language.English]);
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.ChangeTrust, new { companion = "Hale", change = "rise" }));
        for (int i = 0; i < 7; i++)
            Do(hero, HitloawGameRules.ChangeTrust, new { companion = "Brin", change = "rise" });
        Assert.Equal(5, brin.Sheet.Trust);
    }

    [Fact]
    public void ASlaveBought_IsOwnedByTheHero_WhoPaysTheirTax_AndMayFreeThem()
    {
        var (party, hero, brin) = Pair(slave: true);
        Assert.True(brin.IsSlave);
        Assert.Contains("Slave of Hale", party.Describe()[Language.English]);
        // The hero's tax and the first year of a slave's: 10 + 3 gold.
        Assert.Equal(13 * Terms.CopperPerGold, hero.TaxDue);
        // At 0, a slave stays.
        var report = Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.ChangeTrust, new { companion = "Brin", change = "fall" }));
        Assert.Contains("the bond remains", report.GmReport![Language.English]);
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.FreeSlave, new { person = "Brin" }));
        Assert.False(brin.IsSlave);
        Assert.Equal(50 * Terms.CopperPerGold - HitloawCharacter.FreeingFee, hero.Sheet.Money);
    }

    [Fact]
    public void AHeroBound_OwesNoTax_AndCannotBeChallenged_ButMayBeAChampion()
    {
        var (party, hero, brin) = Pair();
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.WriteBond, new { person = "Hale", owner = "Hale" }));
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.WriteBond, new { person = "Hale", owner = "Lady Corvel" }));
        Assert.True(hero.IsSlave);
        party.Perceive(new Surroundings("town", LightLevel.Bright, Time: (Calendar.DaysPerYear + 1L) * GameTime.MinutesPerDay));
        Assert.Equal(0, hero.TaxesOwed);
        Assert.False(hero.TaxLate);
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.FightPeople, new { job = "Swordsman", level = 10, count = 1, cause = "duel" }));
    }

    [Fact]
    public void AChampion_FightsTheDuelAlone_AndASparedLoser_MakesADraw()
    {
        var (party, hero, brin) = Pair();
        var duel = GmAction.Create(HitloawGameRules.FightPeople, new { job = "Villager", level = 1, count = 1, cause = "duel", champion = "Brin" });
        Assert.IsType<GmEncounterRequired>(hero.Apply(duel));
        var encounter = party.StartEncounter([duel], new SeededRandomSource(4));
        var view = string.Join("\n", ((HitloawEncounter)encounter).Fight.Members.Select(m => m.Name[Language.English]));
        Assert.Equal("Brin", view);
        while (!encounter.IsOver)
            encounter.Act("auto");
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.DecideFate, new { fate = "spare" }));
        Assert.Single(hero.Sheet.Draws);
        Assert.Contains("ended in a draw", party.Describe()[Language.English]);
    }

    [Fact]
    public void AWill_IsWrittenOnTheSoulCard()
    {
        var (party, hero, _) = Pair(slave: true);
        Assert.Contains("Will: none, their slaves would die with them", hero.Describe()[Language.English]);
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.WriteWill, new { will = "free" }));
        Assert.Equal(CharacterSheet.WillFrees, hero.Sheet.Will);
        Assert.Contains("their slaves will be freed", hero.Describe()[Language.English]);
    }
}
