using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>Floors explored by stretches and hunted (RULES.md, 10.2 and 10.4).</summary>
public class ExplorationTests
{
    private static Surroundings Labyrinth(string area = "maw-1", long time = 600) => new("a-room", LightLevel.Dim, Time: time, Terrain: HitloawGameRules.LabyrinthTerrain, Area: area);

    private static (HitloawParty Party, HitloawCharacter Hero) Group(int level = 5)
    {
        CharacterSheet At(CharacterSheet sheet) => sheet with { Jobs = new Dictionary<string, JobLevel>(sheet.Jobs) { [sheet.ActiveJob] = new(level) } };
        var hero = new HitloawCharacter(At(Pregenerated.All[0]));
        var party = new HitloawParty(new Party(hero, [new PartyMember("c1", new HitloawCharacter(At(Pregenerated.All[1])))]));
        party.Perceive(Labyrinth());
        return (party, hero);
    }

    private static GmAction Explore(int floor = 1) => GmAction.Create("explore_labyrinth", new { floor });
    private static GmAction Hunt(int floor = 1, string monster = "Walking Bramble") => GmAction.Create("hunt", new { floor, monster });

    private static int Boxes(HitloawCharacter hero, int floor = 1) => hero.Sheet.Floors.SingleOrDefault(f => f.Floor == floor)?.Boxes ?? 0;

    [Fact]
    public void Exploring_IsOnlyDoneInALabyrinth()
    {
        var (party, hero) = Group();
        Assert.IsType<GmRollRequired>(hero.Apply(Explore()));
        party.Perceive(new Surroundings("woods", LightLevel.Bright, Terrain: "forest"));
        Assert.IsType<GmActionRejected>(hero.Apply(Explore()));
        Assert.IsType<GmActionRejected>(new HitloawCharacter(Pregenerated.All[0]).Apply(Explore()));
    }

    [Fact]
    public void AStretch_FillsTheTrack_AndTellsWhatHappens()
    {
        var (party, hero) = Group();
        // Critical success: 3 boxes, a chest (not a monster), the calm room.
        var roll = hero.Roll(Explore(), new ScriptedRandomSource(10, 10, 5));
        Assert.Equal(3, Boxes(hero));
        Assert.Equal(30, roll.Elapsed);
        Assert.Contains("calm room", roll.Detail[Language.English]);
        Assert.Contains("give_item", roll.GmReport[Language.English]);
        Assert.DoesNotContain("give_item", roll.Detail[Language.English]);
        Assert.Contains("3/6", party.Describe()[Language.English]);

        // Failure: no box, an encounter of one monster (floor 1) of the floor's own species.
        roll = hero.Roll(Explore(), new ScriptedRandomSource(1, 2, 1, 1));
        Assert.False(roll.Success);
        Assert.Equal(3, Boxes(hero));
        Assert.Contains("start_combat now: count 1, level 1, the species living on floor 1", roll.GmReport[Language.English]);

        roll = hero.Roll(Explore(), new ScriptedRandomSource(10, 10, 5));
        Assert.Contains("boss", roll.Detail[Language.English]);
        Assert.IsType<GmActionRejected>(hero.Apply(Explore()));
        // Another labyrinth, another track.
        party.Perceive(Labyrinth("other-1"));
        Assert.IsType<GmRollRequired>(hero.Apply(Explore()));
        Assert.Equal("", string.Concat(party.Describe()[Language.English].Split('\n').Where(x => x.StartsWith("Explored", StringComparison.Ordinal))));
    }

    /// <summary>The engine never asks for more monsters than the floor allows, nor for a floor that does not exist.</summary>
    [Fact]
    public void WhatAStretchAsksFor_IsAccepted()
    {
        var (_, hero) = Group(20);
        for (ulong seed = 1; seed <= 300; seed++)
        {
            int floor = 1 + (int)(seed % MonsterStats.DeepestFloor);
            hero.Sheet = hero.Sheet with { Floors = [] };
            var report = hero.Roll(Explore(floor), new SeededRandomSource(seed)).GmReport[Language.English];
            var match = System.Text.RegularExpressions.Regex.Match(report, @"count (\d+), level (\d+), the species living on floor (\d+)");
            if (!match.Success)
                continue;
            int home = int.Parse(match.Groups[3].Value);
            var species = Catalog.Instance.Monsters.First(m => home >= m.FirstFloor && home < m.FirstFloor + MonsterStats.FloorsPerBand);
            Assert.Null(HitloawGameRules.ValidateFight(GmAction.Create("start_combat", new { monster = species.Name.English, level = floor, count = int.Parse(match.Groups[1].Value) })));
        }
    }

    [Fact]
    public void Hunting_TakesAMappedFloor_FarBelow_AndIsCounted()
    {
        var (party, hero) = Group(level: 6);
        Assert.IsType<GmActionRejected>(hero.Apply(Hunt()));
        hero.Sheet = hero.Sheet with { Floors = [new FloorTrack("maw-1", 1, 6), new FloorTrack("maw-1", 2, 6)] };
        Assert.IsType<GmActionRejected>(hero.Apply(Hunt(2)));
        Assert.IsType<GmActionRejected>(hero.Apply(Hunt(1, "Giant Clam")));
        Assert.IsType<GmRollRequired>(hero.Apply(Hunt()));

        // 8 + 7 + the bonus: fifteen monsters, a quarter of the HP, 10 × 5 XP each for two.
        var roll = hero.Roll(Hunt(), new ScriptedRandomSource([8, 7, .. Enumerable.Repeat(50, 15)]));
        Assert.Equal(240, roll.Elapsed);
        int before = Ranks.ExperienceToNext(6);
        Assert.Equal(375, hero.Sheet.Jobs["villager"].Experience + (hero.Sheet.Level > 6 ? before : 0));
        Assert.Equal(15, hero.Sheet.Count("firewood"));
        Assert.Equal(15, hero.Sheet.ManaStone);
        Assert.True(hero.Sheet.MissingHitPoints > 0);

        hero.Sheet = hero.Sheet with { MissingHitPoints = 0 };
        hero.Roll(Hunt(), new SeededRandomSource(1));
        foreach (var member in party.Living)
            member.Sheet = member.Sheet with { MissingHitPoints = 0 };
        Assert.Contains("Two hunts", Assert.IsType<GmActionRejected>(hero.Apply(Hunt())).Reason[Language.English]);
        party.Perceive(Labyrinth(time: GameTime.MinutesPerDay + 600));
        Assert.IsType<GmRollRequired>(hero.Apply(Hunt()));
    }

    [Fact]
    public void TheRoomsOfAFloor_AreOneArea()
    {
        var world = new WorldState();
        world.Locations.Add(new Location { Id = "gate", Name = "Gate", Description = "", Terrain = "forest" });
        world.Locations.Add(new Location { Id = "floor", Name = "Floor", Description = "", Terrain = "labyrinth", ParentId = "gate" });
        world.Locations.Add(new Location { Id = "room", Name = "Room", Description = "", ParentId = "floor" });
        Assert.Equal("floor", world.AreaOf(world.LocationById("room"))?.Id);
        Assert.Equal("floor", world.AreaOf(world.LocationById("floor"))?.Id);
        Assert.Equal("gate", world.AreaOf(world.LocationById("gate"))?.Id);
        Assert.Null(world.AreaOf(null));
    }
}
