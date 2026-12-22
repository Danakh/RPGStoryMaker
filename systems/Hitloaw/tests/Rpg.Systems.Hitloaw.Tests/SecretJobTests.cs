using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>The secret jobs (docs/SECRETS.md): kept secret, counted silently, dreamt, given by the Oracle; their skills in a fight.</summary>
public class SecretJobTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static HitloawCharacter As(string job, int level = 30, long gold = 50) =>
        new(CharacterBuilder.Recruit("Hale", Content.FindSpecies("human"), Content.Job(job), level) with { Money = gold * Terms.CopperPerGold });

    private static GmActionResult Do(HitloawCharacter actor, string type, object arguments) => actor.Apply(GmAction.Create(type, arguments));

    private static Fight Start(HitloawCharacter hero, string foe, int count, IRandomSource random) =>
        Fight.Start([new FightMember("c0", hero, Tactics.Thrifty)], [new(Content.FindCreature(foe)!, count)], random, Surprised.Foes);

    private static string LogOf(Fight fight) => string.Join("\n", fight.Log.Select(x => x.Text[Language.English]));

    private static readonly string[] SecretNames = [.. Content.Jobs.Where(j => j.Secret).SelectMany(j => new[] { j.Name[Language.French], j.Name[Language.English] })
        .Where(n => n is not ("Hero" or "Héros" or "Sage" or "Joueur"))];

    [Fact]
    public void SecretJobs_AreInNoListOrPrompt_AndCannotBeNamed()
    {
        Assert.Equal(8, Content.Jobs.Count(j => j.Secret));
        var rules = HitloawGameRules.Instance;
        foreach (var l in new[] { Language.French, Language.English })
        {
            var told = string.Join("\n", rules.Actions(l).Select(a => a.Description[l] + JsonSerializer.Serialize(a.Parameters.Select(p => p.Schema.ToJsonString())))) + rules.AuthoringGuide[l];
            Assert.All(SecretNames, name => Assert.DoesNotContain(name, told));
            Assert.DoesNotContain("great-hero", told);
        }
        Assert.Null(Content.FindJob("gambler"));
        Assert.Null(Content.FindCreature("sage-10"));
        Assert.DoesNotContain(rules.Creatures, c => c.StartsWith("survivor-", StringComparison.Ordinal));
        Assert.IsType<GmActionRejected>(Do(As("warrior"), HitloawGameRules.ChangeJob, new { job = "Survivor" }));
    }

    [Fact]
    public void AnUnlockedSecret_IsDreamtOnce_AtNight()
    {
        var hero = As("warrior");
        var party = new HitloawParty(new Party(hero));
        party.Perceive(new Surroundings("town", LightLevel.Bright, Time: 600));
        Assert.DoesNotContain("dream", party.Rest(RestKind.Night)[Language.English]);
        hero.Sheet = hero.Sheet with { Jobs = new Dictionary<string, JobLevel>(hero.Sheet.Jobs) { ["mage"] = new(30), ["priest"] = new(30) } };
        Assert.DoesNotContain("dream", party.Rest(RestKind.Pause)[Language.English]);
        var night = party.Rest(RestKind.Night)[Language.English];
        Assert.Contains(Content.Job("sage").Dream![Language.English], night);
        Assert.DoesNotContain("Sage", night);
        Assert.DoesNotContain("dream", party.Rest(RestKind.Night)[Language.English]);
    }

    [Fact]
    public void TheOracle_GivesASecretJobFirst_ThenTheGmsSuggestion_AndNeverAChoice()
    {
        var hero = As("warrior");
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.ConsultOracle, new { job = "Mage" }));
        Assert.Equal("warrior", hero.Sheet.ActiveJob);
        Assert.Equal(45L * Terms.CopperPerGold, hero.Sheet.Money);

        hero.Sheet = hero.Sheet with { Jobs = new Dictionary<string, JobLevel>(hero.Sheet.Jobs) { ["explorer"] = new(5) } };
        Do(hero, HitloawGameRules.ConsultOracle, new { job = "Explorer" });
        Assert.Equal("explorer", hero.Sheet.ActiveJob);

        hero.Sheet = hero.Sheet.With(Deeds.ThreeNarrowWins);
        var given = Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.ConsultOracle, new { job = "Warrior" }));
        Assert.Equal("survivor", hero.Sheet.ActiveJob);
        Assert.Contains("nobody has ever seen", given.GmReport![Language.English]);
        Assert.IsType<GmActionRejected>(Do(As("warrior", gold: 1), HitloawGameRules.ConsultOracle, new { }));
    }

    [Fact]
    public void Heroism_InTheFirstFight_UnlocksTheHero_WhoLevelsAtHalfSpeed()
    {
        var first = As("villager", 5);
        Do(first, HitloawGameRules.RecordDeed, new { deed = Deeds.HeroicRescue });
        Assert.True(first.Sheet.HasUnlocked(Content.Job("hero")));
        var veteran = As("villager", 5) is var v ? v : null!;
        veteran.Sheet = veteran.Sheet with { Fights = 4 };
        Do(veteran, HitloawGameRules.RecordDeed, new { deed = Deeds.HeroicRescue });
        Assert.False(veteran.Sheet.HasUnlocked(Content.Job("hero")));

        var hero = first.Sheet.ChangeJob(Content.Job("hero"));
        var warrior = first.Sheet.ChangeJob(Content.Job("warrior"));
        int xp = Ranks.ExperienceToNext(hero.Level);
        Assert.Equal(hero.Level, hero.Earn(xp).Level);
        Assert.Equal(warrior.Level + 1, warrior.Earn(Ranks.ExperienceToNext(warrior.Level)).Level);
    }

    [Fact]
    public void SparingAHeart_NeedsItsGuardianDefeatedAlone()
    {
        var hero = As("warrior");
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.RecordDeed, new { deed = Deeds.SparedHeart }));
        hero.Sheet = hero.Sheet.With(Deeds.GuardianAlone);
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.RecordDeed, new { deed = Deeds.SparedHeart }));
        Assert.True(hero.Sheet.HasUnlocked(Content.Job("labyrinth-lord")));
    }

    [Fact]
    public void Fights_CountKillsBySpecies_AndATamerSparesAWeakMonster()
    {
        var hero = As("warrior", 60);
        var fight = Start(hero, "horned-rabbit-1", 1, new SeededRandomSource(3));
        for (int i = 0; i < 20 && !fight.IsOver; i++)
            fight.Act("attack 1");
        Assert.Equal(1, hero.Sheet.Fights);
        Assert.Equal(1, hero.Sheet.Kills["horned-rabbit"]);

        hero.Sheet = hero.Sheet with { Kills = new Dictionary<string, int> { ["horned-rabbit"] = 100 } };
        fight = Start(hero, "horned-rabbit-1", 1, new SeededRandomSource(3));
        Assert.Throws<LocalizedException>(() => fight.Act("spare 1"));
        fight.Enemies[0].HitPoints = 3;
        fight.Act("spare 1");
        Assert.True(fight.IsOver);
        Assert.True(hero.Sheet.HasUnlocked(Content.Job("beast-tamer")));
    }

    [Fact]
    public void Refusal_LeavesTheSurvivorAtOneHp_OncePerFight()
    {
        var hero = new HitloawCharacter(As("warrior", 5).Sheet.ChangeJob(Content.Job("survivor")));
        var fight = Start(hero, "horned-rabbit-1", 1, new SeededRandomSource(1));
        fight.Members.First().HitPoints = 1;
        fight.Enemies[0].HitPoints = 1_000;
        for (int i = 0; i < 40 && !fight.IsOver && !fight.Members.First().Refused; i++)
            fight.Act("defend");
        Assert.True(fight.Members.First().Refused);
        Assert.Contains("refuses to fall", LogOf(fight));
    }

    [Fact]
    public void RawMagic_IsResistedByNothing_AndOnlyTheSageHasIt()
    {
        var sage = new HitloawCharacter(As("warrior", 30).Sheet.ChangeJob(Content.Job("sage")));
        // The Drake resists all four elements.
        var fight = Start(sage, "drake-33", 1, new SeededRandomSource(4));
        fight.Enemies[0].HitPoints = 1_000;
        fight.Act("bolt 1 raw");
        // Double Chant: no second spell.
        fight.Act("pass");
        for (int i = 0; i < 5 && !LogOf(fight).Contains("raw spell", StringComparison.Ordinal); i++)
            fight.Act("defend");
        Assert.Contains("raw spell strikes", LogOf(fight));
        var mage = Start(As("mage", 30), "drake-33", 1, new SeededRandomSource(4));
        Assert.Throws<LocalizedException>(() => mage.Act("bolt 1 raw"));
    }

    [Fact]
    public void SlowWorld_GivesTwoActions_ThenNausea()
    {
        var hero = new HitloawCharacter(As("warrior", 30).Sheet.ChangeJob(Content.Job("hero")));
        var fight = Start(hero, "horned-rabbit-1", 2, new SeededRandomSource(2));
        foreach (var enemy in fight.Enemies)
            enemy.HitPoints = 1_000;
        int round = fight.Round;
        fight.Act("slow");
        Assert.True(fight.AwaitsHero);
        fight.Act("attack 1");
        Assert.True(fight.AwaitsHero);
        Assert.Equal(round, fight.Round);
        fight.Act("attack 1");
        Assert.True(fight.Round > round);
        if (fight.AwaitsHero)
            Assert.Equal(1, fight.Members.First().Nausea);
    }
}
