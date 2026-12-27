using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>Fights against people, and what the law says of them: crime, Outlaws, duels, bounties.</summary>
public class PeopleTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static GmAction Action(string type, object arguments) => GmAction.Create(type, arguments);
    private static GmAction Against(string job, int level, int count, string cause, string? name = null) => name is null
        ? Action("fight_people", new { job, level, count, cause }) : Action("fight_people", new { job, level, count, cause, name });

    private static HitloawCharacter Someone(string name, string job, int level) =>
        new(CharacterBuilder.Recruit(name, Content.FindSpecies("human"), Content.Job(job), level));

    private static HitloawParty Group(int level = 20, bool companion = true) =>
        new(new Party(Someone("Maren", "warrior", level), companion ? [new PartyMember("c1", Someone("Odile", "priest", level))] : []));

    /// <summary>The first fight, among many seeds, that ends as wanted.</summary>
    private static (HitloawParty Party, HitloawEncounter Encounter) Played(GmAction fight, Func<HitloawParty> group, Func<HitloawEncounter, bool> wanted)
    {
        for (ulong seed = 1; seed <= 400; seed++)
        {
            var party = group();
            var encounter = (HitloawEncounter)party.StartEncounter([fight], new SeededRandomSource(seed));
            while (!encounter.IsOver)
                encounter.Act("auto");
            if (!party.Hero.IsDead && wanted(encounter))
                return (party, encounter);
        }
        throw new InvalidOperationException("No such fight in 400 seeds.");
    }

    private static bool AllSpared(HitloawEncounter e) => e.Fight.Outcome == FightOutcome.Victory && e.Fight.Foes.All(f => !f.Dead);
    private static bool SomeoneDied(HitloawEncounter e) => e.Fight.Outcome == FightOutcome.Victory && e.Fight.Foes.Any(f => f.Dead);

    /// <summary>The value says who is surprised; "the party" alone was taken for whoever attacks. The answers of older games still count.</summary>
    [Theory]
    [InlineData("opponents surprised", Surprised.Foes)]
    [InlineData("party surprised", Surprised.Character)]
    [InlineData("the monsters", Surprised.Foes)]
    [InlineData("the party", Surprised.Character)]
    [InlineData("none", null)]
    public void WhoIsSurprised_IsSaidPlainly(string value, Surprised? expected) => Assert.Equal(expected, HitloawGameRules.ParseSurprise(value));

    [Fact]
    public void EveryJob_MakesAFoeWhoFightsByTheRulesOfCharacters()
    {
        foreach (var job in Content.KnownJobs)
            foreach (int level in new[] { 1, 10, 30, 60 })
            {
                var foe = Assert.IsType<PersonFoe>(Content.FindCreature($"{job.Id}-{level}"));
                var fight = Fight.Start([new FightMember("hero", Someone("Maren", "warrior", level), Tactics.Balanced)], [new FoeGroup(foe, 2)], new SeededRandomSource((ulong)level));
                for (int turn = 0; turn < 500 && !fight.IsOver; turn++)
                    fight.Act("auto");
                Assert.True(fight.IsOver, $"{foe.Id}: the fight never ends.");
                Assert.All(fight.Foes, f => Assert.False(f.IsMonster));
            }
        Assert.Null(Content.FindCreature("warrior-100"));
        Assert.Null(Content.FindCreature("warrior-0"));
        Assert.Null(Content.FindCreature("boss-warrior-10"));
    }

    [Fact]
    public void AFightAgainstPeople_GoesOnFromASave()
    {
        var party = Group(10);
        var encounter = (HitloawEncounter)party.StartEncounter([Against("Mage", 10, 2, "self-defense")], new SeededRandomSource(3));
        var again = (HitloawEncounter)party.LoadEncounter(JsonSerializer.Deserialize<JsonElement>(encounter.Save().GetRawText()), new SeededRandomSource(5));

        Assert.Equal(JsonSerializer.Serialize(encounter.Save()), JsonSerializer.Serialize(again.Save()));
        Assert.Equal(FightCause.SelfDefense, again.Fight.State.Cause);
        while (!again.IsOver)
            again.Act("auto");
    }

    [Fact]
    public void PeopleBroughtDown_LieAtThePartysMercy_AndGiveNoXp()
    {
        var (party, encounter) = Played(Against("Warrior", 5, 2, "self-defense"), () => Group(), AllSpared);

        Assert.Equal(0, encounter.Fight.ExperienceEach);
        Assert.Empty(encounter.Fight.Loot);
        Assert.Equal(2, ((HitloawCharacter)party.Hero).Sheet.Fallen.Count);
        Assert.Contains("decide_fate", encounter.Report[Language.English]);
        Assert.Contains("is a crime", encounter.Report[Language.English]);
        Assert.Empty(encounter.Defeated);
    }

    [Theory]
    [InlineData("self-defense", "spare", false)]
    [InlineData("self-defense", "strip", true)]
    [InlineData("self-defense", "kill", true)]
    [InlineData("no lawful reason", "kill", true)]
    [InlineData("war", "kill", false)]
    [InlineData("duel", "kill", false)]
    [InlineData("duel", "strip", false)]
    [InlineData("they are Outlaws", "kill", false)]
    public void TheFateOfTheDefeated_IsJudgedByTheLaw(string cause, string fate, bool crime)
    {
        var (party, _) = Played(Against("Warrior", 5, 1, cause), () => Group(), AllSpared);
        var hero = (HitloawCharacter)party.Hero;
        int items = hero.Sheet.Items.Values.Sum() + hero.Sheet.Equipped.Count;

        Assert.Null(hero.Validate(Action("decide_fate", new { fate })));
        Assert.IsType<GmActionApplied>(hero.Apply(Action("decide_fate", new { fate })));

        Assert.Equal(crime, hero.Sheet.Outlaw);
        Assert.Equal(crime ? "outlaw" : "warrior", hero.Sheet.ActiveJob);
        Assert.Equal(fate != "spare", hero.Sheet.Items.Values.Sum() + hero.Sheet.Equipped.Count > items);
        Assert.Empty(hero.Sheet.Fallen);
        // Decided once and for all.
        Assert.NotNull(hero.Validate(Action("decide_fate", new { fate })));
    }

    [Fact]
    public void KillingWithoutLawfulReason_MakesAnOutlaw_WhoeverHoldsTheWeapon()
    {
        var (_, encounter) = Played(Against("Villager", 5, 3, "no lawful reason", "Bertin"), () => Group(companion: false), SomeoneDied);
        Assert.True(encounter.Fight.CharacterOf(encounter.Fight.Hero).Sheet.Outlaw);
        Assert.Contains("Bertin", encounter.Defeated);

        // The same blow is lawful in self-defense.
        (_, encounter) = Played(Against("Villager", 5, 3, "self-defense"), () => Group(companion: false), SomeoneDied);
        Assert.False(encounter.Fight.CharacterOf(encounter.Fight.Hero).Sheet.Outlaw);
    }

    [Fact]
    public void AnOutlaw_IsShutOutUntilThePardon_WhichGivesTheirJobBack()
    {
        var hero = Someone("Maren", "warrior", 12);
        hero.Sheet = hero.Sheet with { Money = 1_000_000 };
        Assert.NotNull(hero.Validate(Action("pardon", new { })));
        hero.Apply(Action("record_crime", new { crime = "killing" }));

        Assert.Equal(1, hero.Sheet.Level);
        Assert.Contains("Outlaw", hero.Describe()[Language.English]);
        Assert.NotNull(hero.Validate(Action("record_crime", new { crime = "killing" })));
        Assert.NotNull(hero.Validate(Action("change_job", new { job = "Thief" })));
        Assert.NotNull(hero.Validate(Against("Warrior", 5, 1, "duel")));

        Assert.Null(hero.Validate(Action("pardon", new { })));
        hero.Apply(Action("pardon", new { }));
        Assert.False(hero.Sheet.Outlaw);
        Assert.Equal(("warrior", 12), (hero.Sheet.ActiveJob, hero.Sheet.Level));
    }

    [Fact]
    public void TheCardOfADeadOutlaw_IsPaidByTheKnights_AndLeadsToTheBountyHunter()
    {
        var (party, _) = Played(Against("Outlaw", 15, 1, "they are Outlaws"), () => Group(30), AllSpared);
        var hero = (HitloawCharacter)party.Hero;
        Assert.NotNull(hero.Validate(Action("claim_bounty", new { })));
        hero.Apply(Action("decide_fate", new { fate = "kill" }));
        Assert.False(hero.Sheet.HasUnlocked(Content.Job("bounty-hunter")));

        long before = hero.Sheet.Money;
        Assert.Null(hero.Validate(Action("claim_bounty", new { })));
        hero.Apply(Action("claim_bounty", new { }));

        Assert.Equal(Ranks.Of(15) * HitloawCharacter.BountyPerRank, hero.Sheet.Money - before);
        Assert.DoesNotContain(hero.Sheet.Items.Keys, i => i.StartsWith("outlaw-card-", StringComparison.Ordinal));
        Assert.True(hero.Sheet.HasUnlocked(Content.Job("bounty-hunter")));
        Assert.NotNull(hero.Validate(Action("claim_bounty", new { })));
    }

    [Fact]
    public void ADuel_IsOneAgainstOne()
    {
        var party = Group();
        Assert.NotNull(party.Hero.Validate(Against("Swordsman", 10, 2, "duel")));
        var duel = (HitloawEncounter)party.StartEncounter([Against("Swordsman", 10, 1, "duel")], new SeededRandomSource(1));
        Assert.Single(duel.Fight.Members);
        Assert.Single(duel.Fight.Foes);
    }

    [Fact]
    public void OneYieldsToPeople_NotToMonsters()
    {
        var party = Group(5);
        HitloawEncounter Until(GmAction fight)
        {
            var encounter = (HitloawEncounter)party.StartEncounter([fight], new SeededRandomSource(2));
            Assert.False(encounter.IsOver);
            return encounter;
        }
        var duel = Until(Against("Warrior", 5, 1, "duel"));
        duel.Act("yield");
        Assert.Equal(FightOutcome.Yielded, duel.Fight.Outcome);
        Assert.False(party.Hero.IsDead);
        Assert.Contains("draw", duel.Report[Language.English]);
        Assert.Contains("match nul", duel.Report[Language.French]);

        var monster = Until(Action("start_combat", new { monster = "Walking Bramble", level = 1, count = 1 }));
        Assert.Throws<LocalizedException>(() => monster.Act("yield"));
    }

    [Fact]
    public void TheBackRow_IsOutOfReachOfABlade_NotOfABow()
    {
        Fight Fought(HitloawCharacter hero) => Fight.Start([new FightMember("hero", hero, Tactics.Balanced)],
            [new FoeGroup(Content.FindCreature("warrior-5")!, 1), new FoeGroup(Content.FindCreature("mage-5")!, 1)], new SeededRandomSource(1), Surprised.Foes);
        var fight = Fought(Someone("Maren", "warrior", 10));
        var (front, back) = (fight.Enemies[0], fight.Enemies[1]);

        Assert.True(back.Back);
        Assert.Null(fight.CannotReach(fight.Hero, front));
        Assert.NotNull(fight.CannotReach(fight.Hero, back));
        Assert.Throws<LocalizedException>(() => fight.Act("attack 2"));

        var archer = Someone("Maren", "warrior", 10);
        var bow = Content.Items.First(i => i.Ranged);
        archer.Sheet = archer.Sheet with { Equipped = new Dictionary<string, string>(), Items = new Dictionary<string, int>() };
        archer.Receive(bow.Id, 1);
        fight = Fought(archer);
        Assert.Null(fight.CannotReach(fight.Hero, fight.Enemies[1]));
    }

    [Fact]
    public void DeadOrAlive_KillsThreeTimesInAHundred()
    {
        int dead = 0;
        for (ulong seed = 1; seed <= 1000; seed++)
        {
            var fight = Fight.Start([new FightMember("hero", Someone("Maren", "bounty-hunter", 30), Tactics.Balanced)],
                [new FoeGroup(Content.FindCreature("warrior-60")!, 1)], new SeededRandomSource(seed), Surprised.Foes);
            fight.DeadOrAlive(fight.Hero, fight.Enemies[0]);
            dead += fight.Foes.Single().Dead ? 1 : 0;
        }
        Assert.InRange(dead, 10, 55);

        var boss = Fight.Start([new FightMember("hero", Someone("Maren", "bounty-hunter", 30), Tactics.Balanced)],
            [new FoeGroup(Content.FindCreature("boss-walking-bramble-1")!, 1)], new SeededRandomSource(1), Surprised.Foes);
        Assert.Throws<LocalizedException>(() => boss.DeadOrAlive(boss.Hero, boss.Enemies[0]));
    }

    [Fact]
    public void AdventuresMayPlanPeople_SixAtMost()
    {
        var rules = HitloawGameRules.Instance;
        var foe = new AdventureFoe("outlaw-8", 3);
        Assert.Null(rules.ValidateFoe(foe));
        Assert.Null(rules.ValidateEncounter([foe, foe]));
        Assert.NotNull(rules.ValidateEncounter([foe, foe, foe]));
        foreach (var language in new[] { Language.French, Language.English })
        {
            var action = rules.FoeAction(foe, language, null, Surprised.Foes)!;
            Assert.Null(HitloawGameRules.ValidateFight(action));
            Assert.Equal(("outlaw-8", 3), (HitloawGameRules.ParseFoes(action).Foe.Id, HitloawGameRules.ParseFoes(action).Count));
            Assert.Equal(FightCause.Outlaws, HitloawGameRules.ParseCause(action.GetText("cause")));
        }
        Assert.Equal("Bertin", rules.NameFoe(rules.FoeAction(foe, Language.English)!, "outlaw-8", "Bertin")![0].GetText("name"));
        // The difficulty option and several groups never go beyond six.
        var fight = (HitloawEncounter)Group().StartEncounter([Against("Outlaw", 8, 5, "they are Outlaws"), Against("Warrior", 8, 5, "they are Outlaws")], new SeededRandomSource(1));
        Assert.Equal(PersonFoe.MaximumInFight, fight.Fight.Foes.Count());
    }
}
