using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>
/// Labyrinths as the content describes them: species by floor, the guild's maps, the lords' first-defeat bounties (RULES.md, 10).
/// Never balanced to the party: the player finds out where they can go.
/// </summary>
public class LabyrinthTests
{
    private static readonly HitloawGameRules Rules = HitloawGameRules.Instance;

    private static JsonElement Data(int floors, int reached, params string[] species) =>
        JsonSerializer.SerializeToElement(new { labyrinth = new { floors, reached, species } });

    /// <summary>The places of Arvance that carry a labyrinth, as the engine surveys them.</summary>
    private static IReadOnlyList<RuledPlace> Arvance() =>
        [.. Rules.Worlds.Single(w => w.Id == "arvance").Locations.Where(l => l.Rules is not null).Select(l => new RuledPlace(l.Id, l.Name[Language.English], l.Rules!.Value))];

    private static (HitloawParty Party, HitloawCharacter Hero) Group(IReadOnlyList<RuledPlace> places, string? area = null, int level = 5, int money = 10_000)
    {
        CharacterSheet At(CharacterSheet sheet) => sheet with { Jobs = new Dictionary<string, JobLevel>(sheet.Jobs) { [sheet.ActiveJob] = new(level) }, Money = money };
        var hero = new HitloawCharacter(At(Pregenerated.All[0]));
        var party = new HitloawParty(new Party(hero, [new PartyMember("c1", new HitloawCharacter(At(Pregenerated.All[1])))]));
        party.Survey(places);
        party.Perceive(area is null ? new Surroundings("town", LightLevel.Bright, Terrain: "town")
            : new Surroundings("a-room", LightLevel.Dim, Time: 600, Terrain: HitloawGameRules.LabyrinthTerrain, Area: area));
        return (party, hero);
    }

    private static GmAction Map(string labyrinth, int to) => GmAction.Create(HitloawGameRules.BuyLabyrinthMap, new { labyrinth, to_floor = to });

    [Fact]
    public void ArvancesLabyrinths_AreValid_AndAWrongOneIsRefused()
    {
        Assert.Equal(5, Arvance().Count);
        Assert.All(Arvance(), p => Assert.Null(Rules.ValidatePlace(p.Data)));
        Assert.NotNull(Rules.ValidatePlace(JsonSerializer.SerializeToElement(new { river = true })));
        Assert.NotNull(Rules.ValidatePlace(Data(3, 1, "walking-bramble", "kobold-digger")));            // a floor without species
        Assert.NotNull(Rules.ValidatePlace(Data(2, 1, "walking-bramble", "pitcher-plant")));            // a species of the second band on floor 2
        Assert.NotNull(Rules.ValidatePlace(Data(2, 1, "walking-bramble", "walking-bramble")));          // twice the same
        Assert.NotNull(Rules.ValidatePlace(Data(2, 3, "walking-bramble", "kobold-digger")));            // reached deeper than it goes
        Assert.NotNull(Rules.ValidatePlace(Data(2, 1, "walking-bramble", "dragon-of-nowhere")));
        Assert.Null(Rules.ValidatePlace(Data(2, 1, "walking-bramble", "kobold-digger")));
    }

    [Fact]
    public void AFloorsSpecies_ComeFromTheContent_AndComeBackFrom34()
    {
        var steps = Labyrinth.Read(Arvance().Single(p => p.Id == "thousand-steps").Data)!;
        Assert.Equal("kobold-digger", steps.SpeciesOf(1).Id);
        Assert.Equal("pitcher-plant", steps.SpeciesOf(12).Id);
        Assert.Equal("drake", steps.SpeciesOf(33).Id);
        Assert.Equal("kobold-digger", steps.SpeciesOf(34).Id);
        Assert.Equal(["walking-bramble", "venom-ant", "runaway-goat", "green-caterpillar"], steps.SpeciesMetOn(11).Select(s => s.Id));
        var gullet = Labyrinth.Read(Arvance().Single(p => p.Id == "old-gullet").Data)!;
        Assert.True(gullet.Boss(11).Guardian);
        Assert.False(gullet.Boss(10).Guardian);
    }

    [Fact]
    public void Maps_AreSoldDownTo90PercentOfTheDeepestFloorReached_AndTellTheSpecies()
    {
        var (_, hero) = Group(Arvance());
        // The Thousand Steps: floor 41 reached, maps down to 36.
        Assert.IsType<GmActionRejected>(hero.Apply(Map("The Thousand Steps", 37)));
        Assert.IsType<GmActionRejected>(hero.Apply(Map("Nowhere", 3)));
        var bought = Assert.IsType<GmActionApplied>(hero.Apply(Map("The Thousand Steps", 3)));
        Assert.Contains("1 Kobold Digger, 2 Oil Tree, 3 Cave Spider", bought.Note[Language.English]);
        Assert.Equal(10_000 - 60, hero.Sheet.Money);
        // Only the floors not bought yet are paid for.
        Assert.IsType<GmActionRejected>(hero.Apply(Map("thousand-steps", 2)));
        Assert.IsType<GmActionApplied>(hero.Apply(Map("thousand-steps", 4)));
        Assert.Equal(10_000 - 100, hero.Sheet.Money);
        // A young labyrinth, reached down to floor 2: only the first floor's map is sold.
        Assert.IsType<GmActionRejected>(hero.Apply(Map("The Low Maw", 2)));
        Assert.IsType<GmActionApplied>(hero.Apply(Map("The Low Maw", 1)));
        Assert.IsType<GmActionRejected>(Group([new("new", "The New Pit", Data(2, 1, "walking-bramble", "kobold-digger"))]).Hero.Apply(Map("The New Pit", 1)));
        Assert.IsType<GmActionRejected>(Group(Arvance(), money: 10).Hero.Apply(Map("The Old Gullet", 9)));
    }

    [Fact]
    public void TheGm_IsToldWhatThePartyKnows_AndExploringNamesTheSpecies()
    {
        var (party, hero) = Group(Arvance(), "thousand-steps");
        Assert.Contains("does not know which species", party.Describe()[Language.English]);
        hero.Apply(Map("The Thousand Steps", 2));
        Assert.Contains("floors 1–2: 1 Kobold Digger, 2 Oil Tree", party.Describe()[Language.English]);
        Assert.DoesNotContain("Cave Spider", party.Describe()[Language.English]);
        Assert.True(party.HasMap(2));
        Assert.False(party.HasMap(3));

        // Failure on floor 3: one monster of the floor's own species, named.
        var roll = hero.Roll(GmAction.Create(HitloawGameRules.Explore, new { floor = 3 }), new ScriptedRandomSource(1, 2, 1, 1));
        Assert.Contains("monster Cave Spider, level 3, count 1", roll.GmReport[Language.English]);
        Assert.Contains("floors 1–3", party.Describe()[Language.English]);
        // Below the last floor, there is nothing.
        Assert.IsType<GmActionRejected>(hero.Apply(GmAction.Create(HitloawGameRules.Explore, new { floor = 58 })));
        // Only the species of a floor and the three above are hunted there.
        Assert.IsType<GmActionRejected>(hero.Apply(GmAction.Create(HitloawGameRules.Hunt, new { floor = 3, monster = "Drake" })));
    }

    [Fact]
    public void AGroup_MayMixTheSpeciesOfTheFloorAndOfTheThreeAbove()
    {
        var (_, hero) = Group(Arvance(), "thousand-steps");
        // Failure on floor 4, three monsters drawn one by one: floor 4, floor 3, floor 1.
        var roll = hero.Roll(GmAction.Create(HitloawGameRules.Explore, new { floor = 4 }), new ScriptedRandomSource(1, 2, 3, 1, 7, 10));
        Assert.Contains("one action per species, monster Cave Ram, level 4, count 1 ; monster Cave Spider, level 4, count 1 ; monster Kobold Digger, level 4, count 1", roll.GmReport[Language.English]);
    }

    [Fact]
    public void TheDifficultyOption_OnlyChangesFightsOutsideLabyrinths()
    {
        int Foes(HitloawParty party, GmAction action) => ((HitloawEncounter)party.StartEncounter([action], new SeededRandomSource(1))).Fight.Foes.Count();
        var monsters = GmAction.Create("start_combat", new { monster = "Cave Ram", level = 4, count = 2 });
        var people = GmAction.Create("fight_people", new { job = "Outlaw", level = 5, count = 2, cause = "Outlaws" });
        var (party, _) = Group(Arvance(), "thousand-steps");
        party.Configure(new Rpg.Game.GameOptions { Difficulty = Rpg.Game.GameDifficulty.Harder });
        Assert.Equal(2, Foes(party, monsters));
        Assert.Equal(2, Foes(party, people));
        party.Perceive(new Surroundings("road", LightLevel.Bright, Terrain: "road"));
        Assert.Equal(3, Foes(party, people));
    }

    [Fact]
    public void TheFirstToDefeatABoss_BelowTheDeepestFloorReached_EarnsTheLordsBounty()
    {
        IReadOnlyList<RuledPlace> young = [new("young", "The Young Pit", Data(3, 1, "walking-bramble", "kobold-digger", "cave-spider"))];
        var (party, hero) = Group(young, "young", level: 30);
        Assert.IsType<GmActionRejected>(hero.Apply(GmAction.Create(HitloawGameRules.ClaimFloorReward, new { })));

        // Floor 1 had been reached, its boss never beaten; floor 2's too.
        foreach (var boss in new[] { "boss-walking-bramble-1", "boss-kobold-digger-2", "boss-kobold-digger-2" })
        {
            var fight = Fight.Start([.. party.Members.Select((m, i) => new FightMember($"m{i}", m.Member))], [new FoeGroup(Catalog.Instance.FindCreature(boss)!, 1)],
                new SeededRandomSource(3), labyrinth: true, area: "young");
            while (!fight.IsOver)
                fight.Act("auto");
            Assert.Equal(FightOutcome.Victory, fight.Outcome);
        }
        Assert.Equal([1, 2], hero.Sheet.Bosses.Select(b => b.Floor));
        Assert.Contains("Bounties owed", party.Describe()[Language.English]);

        long before = hero.Sheet.Money;
        Assert.IsType<GmActionApplied>(hero.Apply(GmAction.Create(HitloawGameRules.ClaimFloorReward, new { })));
        Assert.Equal(before + Labyrinth.Bounty(1) + Labyrinth.Bounty(2), hero.Sheet.Money);
        Assert.Equal(3 * Terms.CopperPerGold, Labyrinth.Bounty(1) + Labyrinth.Bounty(2));
        Assert.IsType<GmActionRejected>(hero.Apply(GmAction.Create(HitloawGameRules.ClaimFloorReward, new { })));
        // Having gone deeper, the party pushed the board: maps of floor 2 are now sold (90 % of 3).
        Assert.IsType<GmActionApplied>(hero.Apply(Map("The Young Pit", 2)));
    }

    [Fact]
    public void ABossAboveTheDeepestFloorReached_EarnsNothing()
    {
        IReadOnlyList<RuledPlace> old = [new("old", "The Old Pit", Data(3, 3, "walking-bramble", "kobold-digger", "cave-spider"))];
        var (party, hero) = Group(old, "old", level: 30);
        var fight = Fight.Start([.. party.Members.Select((m, i) => new FightMember($"m{i}", m.Member))], [new FoeGroup(Catalog.Instance.FindCreature("boss-walking-bramble-1")!, 1)],
            new SeededRandomSource(3), labyrinth: true, area: "old");
        while (!fight.IsOver)
            fight.Act("auto");
        Assert.Single(hero.Sheet.Bosses);
        Assert.IsType<GmActionRejected>(hero.Apply(GmAction.Create(HitloawGameRules.ClaimFloorReward, new { })));
    }
}
