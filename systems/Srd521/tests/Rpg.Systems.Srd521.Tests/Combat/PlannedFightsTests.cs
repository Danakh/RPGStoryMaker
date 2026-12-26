using Rpg.Game.Adventures;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The balance of a campaign's planned fights (<see cref="FightSimulation"/>): written for a character with one companion, such a
/// pair wins most of each. One class per campaign, so that the long simulations run at the same time.
/// </summary>
public abstract class PlannedFightsTests(string campaign)
{
    private protected static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private protected static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    [Theory]
    [InlineData("fighter")]
    [InlineData("wizard")]
    public void WithACompanion_AreMostlyWon(string classId)
    {
        var adventures = Rules.Campaigns.Single(c => c.Id == campaign).AllAdventures().Select(id => Rules.Adventures.Single(a => a.Id == id));
        foreach (var adventure in adventures)
        {
            var hero = Builds.AtLevel(Pregenerated.OfClass(classId)!, adventure.Level, Catalog);
            var companion = new FightCompanion("c", Builds.AtLevel(Pregenerated.CompanionFor(hero), adventure.Level, Catalog), CompanionTactics.Default);
            foreach (var fight in FightSimulation.Run(Catalog, hero, [companion], adventure, runs: 30))
                Assert.True(fight.WinRate >= 0.6, $"{adventure.Id}/{fight.SceneId} « {fight.Label.French} », {classId}: {fight.WinRate:P0}");
        }
    }
}

public sealed class WillowValeFightsTests() : PlannedFightsTests("willow-vale-chronicles");

public sealed class SlateReachFightsTests() : PlannedFightsTests("slate-reach-chronicles");

public sealed class DrownedMarchesFightsTests() : PlannedFightsTests("drowned-marches-chronicles");

public sealed class RivenVeilFightsTests() : PlannedFightsTests("riven-veil-chronicles");

public sealed class HighcairnFightsTests() : PlannedFightsTests("highcairn-guild");

/// <summary>
/// The siege of harvest-requiem, too hard alone: Aldric and Berthe, kept with the character, fight at the gate and give
/// a lone character a fair chance against both waves.
/// </summary>
public sealed class SiegeFightsTests
{
    [Theory]
    [InlineData("rogue")]
    [InlineData("wizard")]
    public void TheGuards_FightAtTheSideOfALoneCharacter(string classId)
    {
        var catalog = ContentLoader.LoadSrd();
        var adventure = Srd521GameRules.Instance.Adventures.Single(a => a.Id == "harvest-requiem");
        var siege = adventure.FindScene("siege")!;
        Assert.Equal(["Aldric", "Berthe"], FightSimulation.Allies(adventure, siege, siege.Encounters[0]).Select(a => a.Name));
        var hero = Builds.AtLevel(Pregenerated.OfClass(classId)!, adventure.Level, catalog);
        foreach (var wave in siege.Encounters)
        {
            var alone = FightSimulation.Run(catalog, hero, [], adventure, siege, wave, runs: 60);
            var guarded = FightSimulation.Run(catalog, hero, [], adventure, siege, wave, runs: 60, withAllies: true);
            Assert.Equal("Aldric, Berthe", guarded.Allies);
            Assert.True(guarded.WinRate > alone.WinRate, $"{classId}, {wave.Label.English}: {guarded.WinRate:P0} with the guards, {alone.WinRate:P0} alone");
            Assert.True(guarded.WinRate >= 0.6, $"{classId}, {wave.Label.English}: {guarded.WinRate:P0} with the guards");
        }
    }
}
