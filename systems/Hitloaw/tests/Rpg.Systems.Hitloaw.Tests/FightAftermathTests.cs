using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>What a fight leaves to the game: XP given once, monsters that come back, and who receives what.</summary>
public class FightAftermathTests
{
    private static GmAction Fight(string monster, int count) => GmAction.Create("start_combat", new { monster, level = 1, count });

    private static GmAction Award(int amount) => GmAction.Create("award_xp", new { amount, reason = "x" });

    private static (HitloawParty Party, HitloawCharacter Hero) Group(int missing = 0)
    {
        var hero = new HitloawCharacter(Pregenerated.All[0] with { MissingHitPoints = missing });
        return (new HitloawParty(new Party(hero, [new PartyMember("c1", new HitloawCharacter(Pregenerated.All[1]))])), hero);
    }

    private static HitloawEncounter Played(GmAction fight, FightOutcome outcome)
    {
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var (again, _) = Group(outcome == FightOutcome.Defeat ? 40 : 0);
            var encounter = (HitloawEncounter)again.StartEncounter([fight], new SeededRandomSource(seed));
            while (!encounter.IsOver)
                encounter.Act("auto");
            if (encounter.Fight.Outcome == outcome && !again.Hero.IsDead)
                return encounter;
        }
        throw new InvalidOperationException($"No {outcome} in 200 fights.");
    }

    [Fact]
    public void XpOfAWonFight_IsNotGivenAgain()
    {
        var encounter = Played(Fight("Walking Bramble", 1), FightOutcome.Victory);
        var hero = encounter.Fight.CharacterOf(encounter.Fight.Hero);
        int each = encounter.Fight.ExperienceEach;

        Assert.Contains($"{each} PX par membre déjà attribués", encounter.Report[Language.French]);
        Assert.NotNull(hero.Validate(Award(each)));
        // Refused once: if the GM insists, the award is deliberate.
        Assert.Null(hero.Validate(Award(each)));
    }

    [Fact]
    public void MonstersThatWon_GiveNoXp_AndComeBackOnlyAsThemselves()
    {
        var encounter = Played(Fight("Walking Bramble", 6), FightOutcome.Defeat);
        var hero = encounter.Fight.CharacterOf(encounter.Fight.Hero);
        var left = encounter.Fight.Enemies.ToList();
        Assert.NotNull(hero.Validate(Award(left.Sum(m => m.Monster.Experience))));

        var (party, _) = Group();
        IReadOnlyList<Fighter> Monsters(params GmAction[] fights) =>
            [.. ((HitloawEncounter)party.StartEncounter(fights, new SeededRandomSource(1), encounter.Survivors)).Fight.State.Fighters.Where(f => f.IsMonster)];

        // The same monsters: with their wounds, as many as were left.
        Assert.Equal(left.Count, Monsters(Fight("Walking Bramble", 1)).Count);
        // Other ones: a new fight.
        Assert.All(Monsters(Fight("Kobold Digger", 1)), m => Assert.StartsWith("kobold-digger", m.Creature));
        // Both: the others join them, each with an id of its own.
        var both = Monsters(Fight("Walking Bramble", 1), Fight("Kobold Digger", 2));
        Assert.Equal(left.Count + 2, both.Count);
        Assert.Equal(both.Count, both.Select(m => m.Id).Distinct().Count());
    }

    [Fact]
    public void CareForSomeoneElse_NeverGoesToTheHero()
    {
        var (party, hero) = Group(missing: 10);
        GmAction Heal(string target) => GmAction.Create("heal", new { hp = 5, target });
        Assert.NotNull(hero.Validate(Heal("Odile")));
        Assert.Null(hero.Validate(Heal("Sive")));
        var companion = party.Living.Last();
        companion.Sheet = companion.Sheet with { Dead = true };
        Assert.NotNull(hero.Validate(Heal("Sive")));
        Assert.Equal(10, hero.Sheet.MissingHitPoints);
    }

    /// <summary>A labyrinth of a world written by a player counts as one, not only those shipped.</summary>
    [Fact]
    public void SettingFootInAnyLabyrinth_IsADeed()
    {
        var (party, hero) = Group();
        hero.Sheet = hero.Sheet with { Deeds = [] };
        party.Perceive(new Surroundings("my-own-place", LightLevel.Dim, Terrain: "forest"));
        Assert.DoesNotContain(Deeds.Labyrinth, hero.Sheet.Deeds);
        party.Perceive(new Surroundings("my-own-place", LightLevel.Dim, Terrain: HitloawGameRules.LabyrinthTerrain));
        Assert.Contains(Deeds.Labyrinth, hero.Sheet.Deeds);
    }
}
