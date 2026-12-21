using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Cli;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>Floors 23 and more: area attacks, strange bodies, evolved monsters, boss rooms and heart guardians.</summary>
public class DeepFloorTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static MonsterStats Monster(string id) => (MonsterStats)Content.FindCreature(id)!;

    private static HitloawCharacter As(string job, int level = 30) =>
        new(CharacterBuilder.Recruit(job, Content.FindSpecies(Content.Job(job).Unlock.Species ?? "human"), Content.Job(job), level));

    private static Fight Start(IReadOnlyList<HitloawCharacter> party, string foe, IRandomSource random, Surprised? surprise = Surprised.Foes) =>
        Fight.Start([.. party.Select((c, i) => new FightMember($"c{i}", c, Tactics.Thrifty))], [new(Content.FindCreature(foe)!, 1)], random, surprise);

    private static string LogOf(Fight fight) => string.Join("\n", fight.Log.Select(x => x.Text[Language.English]));

    [Fact]
    public void EveryFloor_HasElevenSpeciesOfItsOwn_AndThoseAboveWalkThreeFloorsDeeper()
    {
        for (int floor = 1; floor <= MonsterStats.DeepestFloor; floor++)
            Assert.Equal(11, Content.Monsters.Count(m => MonsterStats.IsHome(m, floor)));
        Assert.NotNull(Content.FindCreature("moss-slime-36"));
        Assert.Null(Content.FindCreature("moss-slime-37"));
        Assert.Null(Content.FindCreature("walking-bramble-20"));
        Assert.NotNull(Content.FindCreature("walking-bramble-34"));
    }

    [Fact]
    public void FromFloor34_OrdinaryMonstersHaveTheFormOfTheBosses_WithoutTheirHitPoints()
    {
        var (young, elder, boss) = (Monster("runaway-goat-7"), Monster("runaway-goat-40"), Monster("boss-runaway-goat-7"));
        Assert.True(young.Flees);
        Assert.False(young.Elder);
        Assert.True(elder.Elder);
        Assert.False(elder.Flees);
        Assert.Equal(boss.Drop, elder.Drop);
        Assert.Equal(24 + 80, elder.HitPoints);
        Assert.Equal(1, elder.Attacks);
        // Those of the third band are not evolved in the three floors they still walk.
        Assert.False(Monster("drake-36").Elder);
        Assert.True(Monster("drake-36").Flies);
        Assert.False(Monster("drake-66").Flies);
    }

    [Fact]
    public void ABossRoom_HoldsTwoBossesFromFloor34()
    {
        GmAction Room(int level, int count, string kind = "boss") => GmAction.Create("start_combat", new { monster = "Walking Bramble", level, count, kind });
        Assert.NotNull(HitloawGameRules.ValidateFight(Room(3, 2)));
        Assert.Null(HitloawGameRules.ValidateFight(Room(34, 2)));
        Assert.NotNull(HitloawGameRules.ValidateFight(Room(34, 3)));
        Assert.NotNull(HitloawGameRules.ValidateFight(Room(34, 2, "heart guardian")));
        Assert.NotNull(HitloawGameRules.Instance.ValidateFoe(new AdventureFoe("guardian-walking-bramble-34", 2)));
        Assert.Null(HitloawGameRules.Instance.ValidateFoe(new AdventureFoe("boss-walking-bramble-34", 2)));
        // What the engine writes for a planned fight is read back as the same creature.
        var action = HitloawGameRules.Instance.FoeAction(new AdventureFoe("guardian-walking-bramble-34"), Language.French)!;
        Assert.Equal("guardian-walking-bramble-34", HitloawGameRules.ParseFoes(action).Foe.Id);
    }

    [Fact]
    public void AnAreaAttack_StrikesTheWholeParty_AtTheEndOfTheRound()
    {
        var party = new[] { As("warrior"), As("priest") };
        // Whatever the dice, over enough fights every kind of monster of floor 23 and more draws its wide circle.
        foreach (var id in new[] { "walking-herb-30", "shear-lizard-27" })
        {
            var fight = Enumerable.Range(1, 60).Select(seed =>
            {
                var played = Start([.. party.Select(p => new HitloawCharacter(p.Sheet))], id, new SeededRandomSource((ulong)seed));
                for (int turn = 0; turn < 6 && !played.IsOver; turn++)
                    played.Act("defend");
                return played;
            }).First(f => LogOf(f).Contains("wide circle bursts", StringComparison.Ordinal));
            Assert.Contains("aimed at the whole party", LogOf(fight));
        }
    }

    [Fact]
    public void ASoftBody_HalvesWeapons_AndAFlyingMonsterIsHardToReachInMelee()
    {
        var hero = As("warrior");
        hero.Sheet = hero.Sheet with { Equipped = new Dictionary<string, string>(), Items = new Dictionary<string, int>() };
        // 9 + 8: a hit; three d4 at 4.
        var slime = Start([hero], "moss-slime-23", new ScriptedRandomSource([9, 8, .. Enumerable.Repeat(4, 60)]));
        int before = slime.Enemies[0].MaxHitPoints;
        slime.Strike(slime.Hero, slime.Enemies[0]);
        int full = 4 * hero.Stats.WeaponDice(0, null) + hero.Stats.DamageBonus - Monster("moss-slime-23").Defense;
        Assert.Equal(before - full / 2, slime.Enemies[0].HitPoints);

        // Unfavorable: 9, 8, 2 keep 8 + 2 … a bow does not mind.
        var bird = Start([hero], "stone-bird-24", new ScriptedRandomSource([9, 8, 2, .. Enumerable.Repeat(4, 60)]));
        bird.Strike(bird.Hero, bird.Enemies[0]);
        Assert.Contains("3d10 (9, 8, 2) → 10 ", LogOf(bird));
    }

    [Fact]
    public void AGuardiansCriticalHit_BreaksWhatItsTargetWears_AndItsDeathMayLeaveAnOrb()
    {
        var guardian = Monster("guardian-kobold-digger-3");
        Assert.Equal(Monster("boss-kobold-digger-3").HitPoints * 3 / 2, guardian.HitPoints);
        bool broke = false, orb = false;
        for (ulong seed = 1; seed <= 120 && !(broke && orb); seed++)
        {
            var party = new[] { As("warrior", 20), As("priest", 20), As("warrior", 20) };
            var fight = Simulation.Play(party, [new(guardian, 1)], new SeededRandomSource(seed));
            broke |= LogOf(fight).Contains("destroys an item", StringComparison.Ordinal);
            orb |= party.Any(p => p.Sheet.Count("altar-orb") == 1);
            if (fight.Outcome == FightOutcome.Victory)
                Assert.Contains("heart of the labyrinth stops beating", LogOf(fight));
        }
        Assert.True(broke);
        Assert.True(orb);
    }

    [Fact]
    public void TheCardsOfTheThirdBand_HaveTheirPowers()
    {
        var hero = As("warrior", 30);
        int bonus = hero.Stats.DamageBonus;
        hero.Sheet = hero.Sheet.Receive("copper-axe+cyclops!", 1);
        Assert.Equal(bonus + 8, hero.Stats.DamageBonus);
        hero.Sheet = hero.Sheet.Receive("hard-leather-jacket+moss-slime+shear-lizard", 1);
        Assert.Equal(2, hero.Stats.Cushion);
        Assert.Equal(8, hero.Stats.Shelter(Element.Fire));
    }

    [Fact]
    public void TheGmIsOffered_WhatThePartyMayMeet_AndWhatTheContentNames()
    {
        string[] Monsters(GmContext context) => [.. HitloawGameRules.Instance.Actions(Language.English, context).Single(a => a.Type == "start_combat")
            .Parameters.Single(p => p.Name == "monster").Schema["enum"]!.AsArray().Select(v => v!.GetValue<string>())];
        Assert.Equal(33, Monsters(GmContext.None).Length);
        var beginner = Monsters(new GmContext([1], new HashSet<string>()));
        Assert.Equal(11, beginner.Length);
        Assert.Contains("Drake", Monsters(new GmContext([1], new HashSet<string> { "boss-drake-33" })));
        Assert.Equal(22, Monsters(new GmContext([5], new HashSet<string>())).Length);
    }
}
