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

/// <summary>Double Chant, Bond and Shared Senses (docs/SECRETS.md), Character Reset in a fight, Party Job Setting (RULES.md, 13), Residents (9.2).</summary>
public class LateRulesTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static HitloawCharacter As(string job, int level, string name = "Hale")
    {
        var sheet = CharacterBuilder.Recruit(name, Content.FindSpecies("human"), Content.Job("warrior"), level);
        return new(sheet with { ActiveJob = job, Jobs = new Dictionary<string, JobLevel>(sheet.Jobs) { [job] = new(level) }, Money = 50 * Terms.CopperPerGold });
    }

    private static Fight Start(IReadOnlyList<HitloawCharacter> party, string foe, int count, ulong seed = 3, bool formation = false, BondedBeast? beast = null)
    {
        _ = new HitloawParty(new Party(party[0]));
        return Fight.Start([.. party.Select((c, i) => new FightMember($"c{i}", c))], [new(Content.FindCreature(foe)!, count)], new SeededRandomSource(seed), Surprised.Foes, formation: formation, beast: beast);
    }

    private static string LogOf(Fight fight) => string.Join("\n", fight.Log.Select(x => x.Text[Language.English]));

    private static GmActionResult Do(HitloawCharacter actor, string type, object arguments) => actor.Apply(GmAction.Create(type, arguments));

    private static Fight Reloaded(Fight fight, params HitloawCharacter[] party) => Fight.Resume(
        System.Text.Json.JsonSerializer.Deserialize<FightState>(System.Text.Json.JsonSerializer.Serialize(fight.State, CharacterSheet.JsonOptions), CharacterSheet.JsonOptions)!,
        [.. party.Select((c, i) => new FightMember($"c{i}", c))], new SeededRandomSource(9));

    // ───── Double Chant ─────

    [Fact]
    public void ASage_CastsTwoSpellsInATurn_BothPaid_WithoutResonance()
    {
        var sage = As("sage", 30);
        var fight = Start([sage], "horned-rabbit-1", 2);
        foreach (var enemy in fight.Enemies)
            enemy.HitPoints = 1_000;
        int mp = sage.Stats.MagicPoints, cost = Content.Skill("bolt").CostAt(sage.Stats.Rank), round = fight.Round;
        fight.Act("bolt 1 fire");
        Assert.True(fight.AwaitsHero);
        Assert.Equal(round, fight.Round);
        Assert.Throws<LocalizedException>(() => fight.Act("attack 1"));
        // Saved between the two spells.
        fight = Reloaded(fight, sage);
        fight.Act("bolt 2 raw");
        Assert.Equal(mp - 2 * cost, sage.Stats.MagicPoints);
        Assert.True(fight.Round > round);
        Assert.Contains("(Fire) strikes", LogOf(fight));
        Assert.Contains("raw spell strikes", LogOf(fight));
        Assert.DoesNotContain("Resonance", LogOf(fight));
        Assert.Null(fight.Hero.Chant);
        Assert.Empty(fight.Hero.Also);
    }

    [Fact]
    public void TheSecondSpell_MayBeDeclined_AndNobodyElseHasIt()
    {
        var fight = Start([As("sage", 30)], "horned-rabbit-1", 2);
        int round = fight.Round;
        fight.Act("storm");
        var offered = new HitloawEncounter(fight).View.Commands.SelectMany(g => g.Commands).Select(c => c.Command).ToList();
        Assert.Contains("pass", offered);
        Assert.Contains(offered, c => c.StartsWith("bolt 1", StringComparison.Ordinal));
        Assert.DoesNotContain(offered, c => c.StartsWith("attack", StringComparison.Ordinal) || c == "defend" || c == "flee");
        fight.Act("pass");
        Assert.True(fight.IsOver || fight.Round > round);

        fight = Start([As("mage", 30)], "horned-rabbit-1", 2);
        round = fight.Round;
        fight.Act("bolt 1");
        Assert.True(fight.IsOver || fight.Round > round);
    }

    [Fact]
    public void AutomaticTactics_UseBothSpells()
    {
        var sage = As("sage", 30);
        var fight = Start([sage], "horned-rabbit-1", 1);
        fight.Enemies[0].HitPoints = 1_000;
        fight.Act("auto");
        Assert.Equal(2, fight.Log.Count(x => x.Text[Language.English].Contains("begins to chant", StringComparison.Ordinal)));
    }

    // ───── Bond ─────

    [Fact]
    public void ABeastTamer_BondsAWeakMonster_WhichFightsOnTheirSide_ThenFollows()
    {
        var tamer = As("beast-tamer", 20);
        var party = new HitloawParty(new Party(tamer));
        party.Perceive(new Surroundings("town", LightLevel.Bright, Time: 600));
        var fight = Fight.Start([new FightMember("c0", tamer)], [new(Content.FindCreature("cave-ram-12")!, 2)], new SeededRandomSource(3), Surprised.Foes);
        Assert.Throws<LocalizedException>(() => fight.Act("bond 1"));
        fight.Enemies[0].HitPoints = 4;
        int mp = tamer.Stats.MagicPoints;
        fight.Act("bond 1");
        Assert.Equal(mp - 10, tamer.Stats.MagicPoints);
        var beast = fight.Members.Last();
        Assert.True(beast is { IsMonster: true, IsFoe: false });
        Assert.Single(fight.Foes, f => f.Stands);
        Assert.Equal(new BondedBeast("cave-ram", 12, 20), tamer.Sheet.Beast);
        beast.HitPoints = beast.MaxHitPoints;
        fight = Reloaded(fight, tamer);
        for (int i = 0; i < 60 && !fight.IsOver; i++)
            fight.Act("attack 1");
        Assert.Equal(FightOutcome.Victory, fight.Outcome);
        // Nobody defeated the bonded one: a single monster gives XP, shared between the two.
        Assert.Equal(Content.FindCreature("cave-ram-12") is MonsterStats ram ? ram.Experience / 2 : 0, fight.ExperienceEach);
        Assert.Empty(new HitloawEncounter(fight).FallenFollowers);

        Assert.Contains("Monster ally: Cave Ram (level 12)", tamer.Describe()[Language.English]);
        // Its level rises with the tamer's; in another job, it does not follow.
        tamer.Sheet = tamer.Sheet with { Jobs = new Dictionary<string, JobLevel>(tamer.Sheet.Jobs) { ["beast-tamer"] = new(23) } };
        Assert.Equal(15, tamer.Sheet.BeastBeside(tamer.Stats)!.LevelNow);
        var next = (HitloawEncounter)party.StartEncounter([GmAction.Create("start_combat", new { monster = "Horned Rabbit", level = 1, count = 1 })], new SeededRandomSource(1));
        Assert.Contains(next.Fight.State.Fighters, f => f is { Beast: "cave-ram", BeastLevel: 15 });
        Assert.Null(tamer.Sheet.ChangeJob(Content.Job("warrior")) is var other ? other.BeastBeside(new CharacterStats(other)) : null);
    }

    [Fact]
    public void ABond_RefusesBosses_StrongerMonsters_AndPeopleWithoutTheSkill()
    {
        Assert.NotNull(Refused(As("beast-tamer", 20), "boss-cave-ram-12"));
        Assert.NotNull(Refused(As("beast-tamer", 5), "cave-ram-12"));
        Assert.NotNull(Refused(As("warrior", 20), "cave-ram-12"));
        Assert.Null(Refused(As("beast-tamer", 20), "cave-ram-12"));

        static LocalizedText? Refused(HitloawCharacter who, string foe)
        {
            var fight = Start([who], foe, 1);
            fight.Enemies[0].HitPoints = 3;
            return fight.CannotBond(fight.Hero, fight.Enemies[0]);
        }
    }

    [Fact]
    public void ABeastThatFalls_IsLost()
    {
        var tamer = As("beast-tamer", 40);
        tamer.Sheet = tamer.Sheet with { Beast = new BondedBeast("cave-ram", 12, 40) };
        var fight = Start([tamer], "horned-rabbit-1", 1, beast: tamer.Sheet.BeastBeside(tamer.Stats));
        fight.Members.Last().HitPoints = 1;
        fight.Members.Last().Poison = 1;
        fight.Enemies[0].HitPoints = 500;
        fight.Act("defend");
        Assert.True(fight.Members.Last().Dead);
        fight.Enemies[0].HitPoints = 1;
        for (int i = 0; i < 40 && !fight.IsOver; i++)
            fight.Act("attack 1");
        Assert.Null(tamer.Sheet.Beast);
    }

    /// <summary>Every species, on the party's side then against it, with and without formation: whatever they do, the fight goes to its end.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EverySpecies_FightsBesideTheParty_ToTheEnd(bool formation)
    {
        Parallel.ForEach(Content.Monsters, (species, _) =>
        {
            foreach (var foe in Content.Monsters)
            {
                var party = new[] { As("beast-tamer", 36), As("priest", 36, "Mira"), As("cook", 36, "Tam") };
                party[0].Sheet = party[0].Sheet with { Beast = new BondedBeast(species.Id, 36, 36) };
                var fight = Start(party, $"{foe.Id}-{foe.FirstFloor}", 3, (ulong)(foe.FirstFloor * 100 + species.FirstFloor), formation, party[0].Sheet.BeastBeside(party[0].Stats));
                var encounter = new HitloawEncounter(fight);
                for (int i = 0; i < 400 && !fight.IsOver; i++)
                {
                    Assert.NotEmpty(encounter.Status[Language.English]);
                    Assert.NotNull(encounter.View);
                    encounter.Act("auto");
                }
                Assert.True(fight.IsOver, $"{species.Id} against {foe.Id}");
                Assert.NotEmpty(encounter.Report[Language.French]);
            }
        });
    }

    [Fact]
    public void SharedSenses_CostTwoMp_AndAnAllyMayBeLetGo()
    {
        var tamer = As("beast-tamer", 20);
        Assert.IsType<GmActionRejected>(Do(tamer, HitloawGameRules.MonsterAlly, new { what = "see and hear through it" }));
        tamer.Sheet = tamer.Sheet with { Beast = new BondedBeast("cave-bat", 12, 20) };
        int mp = tamer.Stats.MagicPoints;
        Assert.IsType<GmActionApplied>(Do(tamer, HitloawGameRules.MonsterAlly, new { what = "voir et entendre par lui" }));
        Assert.Equal(mp - 2, tamer.Stats.MagicPoints);
        Assert.IsType<GmActionApplied>(Do(tamer, HitloawGameRules.MonsterAlly, new { what = "let it go" }));
        Assert.Null(tamer.Sheet.Beast);
    }

    // ───── Isekai ─────

    private static HitloawCharacter FromElsewhere(string bonus, params HitloawCharacter[] companions)
    {
        var hero = As("warrior", 20, "Ren");
        hero.Sheet = hero.Sheet with { Fights = 5 };
        var group = new Party(hero, [.. companions.Select((c, i) => new PartyMember($"c{i + 1}", c))]);
        var party = new HitloawParty(group);
        party.Perceive(new Surroundings("town", LightLevel.Bright, Time: 600));
        party.Configure(new GameOptions { Isekai = true });
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.CharacterReset, new { options = bonus }));
        return hero;
    }

    private static Fight Against(HitloawCharacter hero) => Fight.Start([new FightMember("c0", hero)], [new(Content.FindCreature("cave-ram-12")!, 1)], new SeededRandomSource(3), Surprised.Foes);

    [Fact]
    public void ACharacterReset_InAFight_TakesTheAction_AndRestoresNothing()
    {
        var hero = FromElsewhere("reserve-hp 4, greater-gain 3");
        var fight = Against(hero);
        fight.Enemies[0].HitPoints = 1_000;
        int round = fight.Round;
        fight.Act("reset");
        Assert.Equal(round, fight.Round);
        Assert.Contains("Greater Gain 3", LogOf(fight));
        Assert.Throws<LocalizedException>(() => fight.Act("reset greater-gain 6"));
        Assert.Throws<LocalizedException>(() => fight.Act("reset flight 1"));
        Assert.Equal(round, fight.Round);

        fight.Hero.HitPoints = 30;
        int maximum = fight.Hero.MaxHitPoints;
        fight.Act("reset bonus-weapon 5 / shape spear");
        Assert.True(fight.Round > round || fight.IsOver);
        Assert.Equal(maximum - 20, fight.Hero.MaxHitPoints);
        Assert.True(fight.Hero.HitPoints <= 30);
        Assert.Equal("mithril-spear", hero.Sheet.Weapon?.Id);
        Assert.Throws<LocalizedException>(() => Start([As("warrior", 20)], "cave-ram-12", 1).Act("reset appraisal"));
    }

    [Fact]
    public void GrowthOptions_OnlyCount_WhenKeptFromTheStartToTheEnd()
    {
        int plain = Win("", null), kept = Win("greater-gain 3", null);
        Assert.Equal(5 * plain, kept);
        // Taken for the last blow, or dropped on the way: at the lowest level held.
        Assert.Equal(plain, Win("", "reset greater-gain 3"));
        Assert.Equal(plain, Win("greater-gain 3", "reset none"));
        Assert.Equal(2 * plain, Win("greater-gain 3", "reset greater-gain 1"));

        static int Win(string before, string? command)
        {
            var hero = FromElsewhere(before);
            var fight = Against(hero);
            fight.Enemies[0].HitPoints = 1_000;
            if (command is not null)
                fight.Act(command);
            fight.Enemies[0].HitPoints = 1;
            for (int i = 0; i < 60 && !fight.IsOver; i++)
                fight.Act("attack 1");
            Assert.Equal(FightOutcome.Victory, fight.Outcome);
            if (command == "reset greater-gain 3")
                Assert.Equal(3, hero.Sheet.Bonus[Isekai.GreaterGain]);
            return fight.ExperienceEach;
        }
    }

    [Fact]
    public void PartyJobSetting_ChangesACompanionsJob_AmongThoseTheyUnlocked()
    {
        var mira = As("priest", 20, "Mira");
        var without = FromElsewhere("party-sharing", As("priest", 20, "Mira"));
        Assert.IsType<GmActionRejected>(Do(without, HitloawGameRules.SetPartyJob, new { companion = "Mira", job = "Warrior" }));

        var hero = FromElsewhere("party-sharing, party-job-setting", mira);
        Assert.Contains("Mira, ", hero.Describe()[Language.English]);
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.SetPartyJob, new { companion = "Mira", job = "Grand Mage" }));
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.SetPartyJob, new { companion = "Ren", job = "Priest" }));
        var done = Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.SetPartyJob, new { companion = "Mira", job = "Warrior" }));
        Assert.Equal("warrior", mira.Sheet.ActiveJob);
        Assert.Contains("change_trust", done.GmReport![Language.English]);
        Assert.DoesNotContain("change_trust", done.Note[Language.English]);
    }

    // ───── Residents ─────

    [Fact]
    public void AResident_PaysThreeGold_AndFightsNoDuel()
    {
        var hero = As("warrior", 10);
        var party = new HitloawParty(new Party(hero));
        void On(long day) => party.Perceive(new Surroundings("town", LightLevel.Bright, Time: day * GameTime.MinutesPerDay + 600));
        On(0);
        Assert.Equal(Calendar.FreeTax, hero.TaxDue);
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.ChangeStanding, new { standing = "Free" }));
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.ChangeStanding, new { standing = "résident" }));
        Assert.Equal(Calendar.ResidentTax, hero.TaxDue);
        Assert.Contains("Resident", hero.Describe()[Language.English]);
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.FightPeople, new { job = "Warrior", level = 10, count = 1, cause = "duel" }));
        On(Calendar.WinterStart);
        // Not to dodge the tax, nor the other way round.
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.ChangeStanding, new { standing = "Free" }));
        long money = hero.Sheet.Money;
        Do(hero, HitloawGameRules.PayTax, new { });
        Assert.Equal(money - Calendar.ResidentTax, hero.Sheet.Money);
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.ChangeStanding, new { standing = "Free" }));
    }

    // ───── Two moves ─────

    [Fact]
    public void TheOxCard_GivesASecondMove_InFormation()
    {
        Assert.Equal(1, Moves(false));
        Assert.Equal(2, Moves(true));

        static int Moves(bool ox)
        {
            var party = new[] { As("warrior", 20), As("warrior", 20, "Mira") };
            if (ox)
                party[0].Sheet = party[0].Sheet.Receive("leather-jacket+shaggy-ox", 1) is var sheet && sheet.CountWorn("leather-jacket+shaggy-ox") > 0 ? sheet : sheet.Equip(Content.Item("leather-jacket+shaggy-ox"));
            var fight = Start(party, "cave-ram-12", 1, formation: true);
            for (int i = 0; i < 10 && fight.Actor != fight.Hero; i++)
                fight.Act("defend");
            int moves = 0;
            for (; moves < 3; moves++)
                try
                {
                    fight.Act(fight.Hero.Back ? "front" : "back");
                }
                catch (LocalizedException)
                {
                    break;
                }
            return moves;
        }
    }
}
