using System.Text.Json;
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

/// <summary>The powers of the advanced jobs (RULES.md, 4.6) and the Labyrinth Lord's Domain (docs/SECRETS.md).</summary>
public class AdvancedJobTests
{
    private static readonly Catalog Content = Catalog.Instance;

    private static HitloawCharacter As(string job, int level, string name = "Hale")
    {
        var sheet = CharacterBuilder.Recruit(name, Content.FindSpecies("human"), Content.Job("warrior"), level);
        return new(sheet with { ActiveJob = job, Jobs = new Dictionary<string, JobLevel>(sheet.Jobs) { [job] = new(level) }, Money = 50 * Terms.CopperPerGold });
    }

    private static Fight Start(IReadOnlyList<HitloawCharacter> party, string foe, int count = 1, ulong seed = 3, bool formation = false)
    {
        _ = Together(party);
        return Fight.Start([.. party.Select((c, i) => new FightMember($"c{i}", c))], [new(Content.FindCreature(foe)!, count)], new SeededRandomSource(seed), Surprised.Foes, formation: formation);
    }

    private static HitloawParty Together(IReadOnlyList<HitloawCharacter> party) => new(new Party(party[0], [.. party.Skip(1).Select((c, i) => new PartyMember($"c{i + 1}", c))]));

    private static string LogOf(Fight fight) => string.Join("\n", fight.Log.Select(x => x.Text[Language.English]));

    private static GmActionResult Do(HitloawCharacter actor, string type, object arguments) => actor.Apply(GmAction.Create(type, arguments));

    private static List<string> Offered(Fight fight) => [.. new HitloawEncounter(fight).View.Commands.SelectMany(g => g.Commands).Select(c => c.Command)];

    // ───── Paladin ─────

    [Fact]
    public void ASacredBulwark_AlsoHoldsBackMagic()
    {
        int Taken(string command)
        {
            var paladin = As("paladin", 30);
            var fight = Start([paladin], "horned-rabbit-1");
            fight.Act(command);
            fight.Hero.MaxHitPoints = fight.Hero.HitPoints = 500;
            var foe = fight.Foes.First();
            (foe.HitPoints, foe.Chant) = (1_000, new Chant(ChantKind.Bolt, fight.Hero.Id, Element.Fire));
            int before = fight.Log.Count;
            fight.Act("pass");
            Assert.Contains(fight.Log.Skip(before), x => x.Text[Language.English].Contains("circle bursts", StringComparison.Ordinal));
            return fight.Log.Skip(before).Count(x => x.Text[Language.English].Contains("sacred bulwark holds back", StringComparison.Ordinal));
        }
        Assert.Equal(1, Taken("bulwark sacred"));
        Assert.Equal(0, Taken("bulwark"));
    }

    [Fact]
    public void APaladin_TakesTheBlowMeantForAnAlly_OnceARound()
    {
        int seen = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var (paladin, mage) = (As("paladin", 30), As("mage", 30, "Mira"));
            var fight = Start([paladin, mage], "minotaur-30", 4, seed);
            foreach (var foe in fight.Foes)
                foe.HitPoints = foe.MaxHitPoints = 1_000;
            var weak = fight.Members.Last();
            (weak.Back, weak.HitPoints) = (false, weak.MaxHitPoints / 2);
            // Taken by surprise, the monsters only attack from the second round on.
            fight.Act("defend");
            fight.Act("defend");
            int steps = fight.Log.Count(x => x.Text[Language.English].Contains("steps in and takes the blow meant for Mira", StringComparison.Ordinal));
            Assert.InRange(steps, 0, 1);
            seen += steps;
        }
        Assert.True(seen > 5, $"{seen} interpositions");
    }

    // ───── Beast King ─────

    [Fact]
    public void ARoyalStrike_RollsThreeTimesTheDice()
    {
        var king = As("beast-king", 30);
        Assert.Equal(3 * king.Stats.CombatRank, king.Stats.WeaponDice(4, null));
        var fight = Start([king], "horned-rabbit-1");
        fight.Foes.First().HitPoints = 1_000;
        int mp = king.Stats.MagicPoints;
        Assert.Contains("royal 1", Offered(fight));
        fight.Act("royale 1");
        Assert.Equal(mp - Content.Skill("royal-strike").CostAt(king.Stats.Rank), king.Stats.MagicPoints);
        Assert.Contains("(Royal Strike)", LogOf(fight));
    }

    // ───── Master Blacksmith ─────

    [Theory]
    [InlineData("master-blacksmith", 1)]
    [InlineData("blacksmith", 0)]
    public void ASureHand_SavesTheCardOfAFailedFusion_WithoutSayingWhy(string job, int left)
    {
        var smith = As(job, 60);
        smith.Receive("copper-short-sword", 1);
        smith.Receive("card-cave-bat", 1);
        // A Bat card has no power for a weapon: it always fails.
        var fusion = Assert.IsType<GmRollRequired>(Do(smith, HitloawGameRules.FuseCard, new { item = "copper-short-sword", card = "card-cave-bat", kobold = "no", smith = "a party member" }));
        Assert.NotNull(fusion);
        var result = smith.Roll(GmAction.Create(HitloawGameRules.FuseCard, new { item = "copper-short-sword", card = "card-cave-bat", kobold = "no", smith = "a party member" }), new SeededRandomSource(1));
        Assert.False(result.Success);
        Assert.Equal(left, smith.Sheet.Count("card-cave-bat"));
        Assert.DoesNotContain("slot", result.Detail[Language.English]);
    }

    [Fact]
    public void TheItemBoxOfAMasterBlacksmith_FollowsTheLevel_NeverBelowABlacksmiths()
    {
        Assert.Equal((10, 10), As("master-blacksmith", 1).Stats.ItemBox);
        Assert.Equal((35, 35), As("master-blacksmith", 35).Stats.ItemBox);
        Assert.Equal((10, 10), As("blacksmith", 35).Stats.ItemBox);
    }

    // ───── High Priest ─────

    [Fact]
    public void AHighPriest_HealsMore_ForHalfAsManyMpAgain()
    {
        var priest = As("high-priest", 30);
        var fight = Start([priest], "horned-rabbit-1");
        fight.Foes.First().HitPoints = 1_000;
        fight.Hero.HitPoints = 5;
        int mp = priest.Stats.MagicPoints, cost = Content.Skill("group-heal").CostAt(priest.Stats.Rank);
        Assert.Contains("group heal greater", Offered(fight));
        fight.Act("group heal greater");
        Assert.Equal(mp - (cost * 3 + 1) / 2, priest.Stats.MagicPoints);
        Assert.True(fight.Hero.HitPoints > 5);

        fight = Start([As("priest", 30)], "horned-rabbit-1");
        Assert.DoesNotContain("group heal greater", Offered(fight));
        Assert.Throws<LocalizedException>(() => fight.Act("group heal greater"));
    }

    [Fact]
    public void Purification_EndsEveryCondition_StoneIncluded_InAFightAndOutside()
    {
        var (priest, friend) = (As("high-priest", 30), As("warrior", 30, "Bran"));
        var fight = Start([priest, friend], "horned-rabbit-1");
        fight.Foes.First().HitPoints = 1_000;
        var stone = fight.Members.Last();
        (stone.Down, stone.Stone, stone.Successes, stone.Poison) = (true, true, 2, 1);
        Assert.Contains("purify Bran", Offered(fight));
        fight.Act("purify Bran");
        Assert.True(stone is { Stands: true, Stone: false, Poison: 0 });

        // A healing spell does nothing to stone.
        (stone.Down, stone.Stone, stone.Successes) = (true, true, 2);
        fight.Act("group heal");
        Assert.True(stone is { Down: true, Stone: true });

        priest.Sheet = priest.Sheet with { MissingMagicPoints = 0 };
        Assert.Throws<LocalizedException>(() => priest.Command("purify"));
        friend.Sheet = friend.Sheet with { Poison = 2 };
        priest.Command("purifier");
        Assert.Equal(0, friend.Sheet.Poison);
    }

    // ───── Hermit ─────

    [Fact]
    public void AHermit_FightsBareHanded_AndNeverDespairs()
    {
        var hermit = As("hermit", 50);
        hermit.Sheet = hermit.Sheet with { Equipped = new Dictionary<string, string>() };
        int rank = hermit.Stats.Rank;
        Assert.Equal(8, hermit.Stats.WeaponDie);
        Assert.Equal(hermit.Stats[Stat.Str] + 2 * ((rank + 1) / 2), hermit.Stats.DamageBonus);
        hermit.Sheet = hermit.Sheet with { MissingMagicPoints = hermit.Stats.MaxMagicPoints };
        Assert.Equal(0, hermit.Stats.MagicPoints);
        Assert.False(hermit.Stats.Despairs);

        var monk = As("monk", 50);
        monk.Sheet = monk.Sheet with { Equipped = new Dictionary<string, string>(), MissingMagicPoints = monk.Stats.MaxMagicPoints };
        Assert.Equal(4, monk.Stats.WeaponDie);
        Assert.True(monk.Stats.Despairs);
    }

    // ───── Wealthy Merchant ─────

    [Fact]
    public void Renown_SellsAFifthDearer_AndPaysNoBroker()
    {
        var (seller, merchant) = (As("warrior", 10), As("wealthy-merchant", 10, "Oda"));
        Assert.Equal(0, ((IPartyRules)Together([seller])).SellingBonusPercent);
        IPartyRules party = Together([seller, merchant]);
        Assert.Equal(20, party.SellingBonusPercent);
        var sword = HitloawGameRules.Instance.Trade!.FindItem("iron-long-sword")!;
        Assert.Equal(Trade.SellingPrice(sword, 1) * 6 / 5, Trade.SellingPrice(sword, 1, 0, party.SellingBonusPercent));
        // Never dearer than it was bought.
        foreach (int haggle in (int[])[Trade.HagglePercent, 15, Trade.MaxHagglePercent])
            Assert.True(Trade.SellingPrice(sword, 1, haggle, 20) < Trade.BuyingPrice(sword, 1, haggle));

        seller.Receive("iron-long-sword", 1);
        seller.Sheet = seller.Sheet with { Money = 0 };
        var action = GmAction.Create(HitloawGameRules.AuctionItem, new { item = "iron-long-sword" });
        Assert.IsType<GmRollRequired>(seller.Apply(action));
        var sold = seller.Roll(action, new SeededRandomSource(1));
        Assert.Contains("no broker dares take a fee", sold.Detail[Language.English]);
        Assert.True(seller.Sheet.Money > 0);
    }

    // ───── Everybody ─────

    [Theory]
    [InlineData("paladin")]
    [InlineData("beast-king")]
    [InlineData("high-priest")]
    [InlineData("hermit")]
    public void EveryButton_IsAccepted_AndTheAutomaticTurnToo(string job)
    {
        foreach (bool formation in new[] { false, true })
        {
            Fight Fresh()
            {
                var fight = Start([As(job, 40), As("warrior", 40, "Bran")], "cave-ram-12", 2, formation: formation);
                foreach (var foe in fight.Foes)
                    foe.HitPoints = foe.MaxHitPoints = 1_000;
                var friend = fight.Members.Last();
                (friend.HitPoints, friend.Poison) = (10, 1);
                return fight;
            }
            foreach (var command in Offered(Fresh()))
                Fresh().Act(command);
            var auto = Fresh();
            for (int i = 0; i < 6 && !auto.IsOver; i++)
                auto.Act("auto");
        }
    }

    // ───── Domain ─────

    private const string Maw = "maw";

    private static Surroundings In(string place, long day = 0) =>
        new(place, LightLevel.Dim, Terrain: place == Maw ? HitloawGameRules.LabyrinthTerrain : null, Time: day * GameTime.MinutesPerDay + 600);

    private static (HitloawCharacter Lord, HitloawParty Party) Lord(int level = 20, int floors = 12)
    {
        var lord = As("labyrinth-lord", level);
        lord.Sheet = lord.Sheet with { Domain = new Domain(Maw, floors), ManaStone = 0 };
        var party = Together([lord]);
        party.Perceive(In(Maw));
        return (lord, party);
    }

    [Fact]
    public void TheSparedHeart_NamesItsLabyrinth_WhichStaysUntoldUntilTheJobIsHeld()
    {
        var hero = As("warrior", 20);
        hero.Sheet = hero.Sheet with { Deeds = [Deeds.GuardianAlone], Bosses = [new BossRecord("elsewhere", 3), new BossRecord(Maw, 12)] };
        var party = Together([hero]);
        party.Perceive(In(Maw));
        Assert.IsType<GmActionApplied>(Do(hero, HitloawGameRules.RecordDeed, new { deed = "sparing the heart of a labyrinth" }));
        Assert.Equal(new Domain(Maw, 12), hero.Sheet.Domain);
        party.Perceive(In(Maw, 400));
        Assert.Null(hero.Sheet.Domain!.SeasonEnd);
        Assert.DoesNotContain("labyrinth of", hero.Describe()[Language.English]);
        Assert.IsType<GmActionRejected>(Do(hero, HitloawGameRules.OwnLabyrinth, new { what = "feed the heart" }));

        hero.Sheet = hero.Sheet.ChangeJob(Content.Job("labyrinth-lord"));
        party.Perceive(In(Maw, 400));
        Assert.Equal(490, hero.Sheet.Domain!.SeasonEnd);
        Assert.Contains("A labyrinth of Hale's own", hero.Describe()[Language.English]);
        // Saved and loaded with the sheet.
        var loaded = (HitloawCharacter)HitloawGameRules.Instance.LoadCharacter(JsonSerializer.Deserialize<JsonElement>(hero.Save().GetRawText()));
        Assert.Equal(hero.Sheet.Domain, loaded.Sheet.Domain);
    }

    [Fact]
    public void InTheirDomain_NoMonsterAttacks_AndHuntingIsRefused()
    {
        var (lord, _) = Lord();
        for (ulong seed = 1; seed <= 60; seed++)
        {
            lord.Sheet = lord.Sheet with { Floors = [] };
            var action = GmAction.Create(HitloawGameRules.Explore, new { floor = 5 });
            var told = lord.Roll(action, new SeededRandomSource(seed)).GmReport[Language.English];
            // People still come and go there.
            Assert.DoesNotContain("start_combat", told);
        }
        lord.Sheet = lord.Sheet with { Floors = [new FloorTrack(Maw, 1, FloorTrack.Complete)] };
        Assert.IsType<GmActionRejected>(Do(lord, HitloawGameRules.Hunt, new { floor = 1, monster = "Horned Rabbit" }));
    }

    [Fact]
    public void MonstersOfTheDomain_LeaveNothing_AndOneAnswersTheCall_OnceADay()
    {
        var (lord, party) = Lord();
        HitloawEncounter Attack() => (HitloawEncounter)party.StartEncounter([GmAction.Create("start_combat", new { monster = "Horned Rabbit", level = 2, count = 1, surprise = "the monsters" })], new SeededRandomSource(4));
        var encounter = Attack();
        Assert.Contains("call", Offered(encounter.Fight));
        encounter.Act("call");
        var called = encounter.Fight.Members.Last();
        Assert.True(called is { IsMonster: true, Called: true, BeastLevel: 12 });
        int xp = lord.Sheet.Jobs["labyrinth-lord"].Experience, items = lord.Sheet.Items.Values.Sum();
        for (int i = 0; i < 60 && !encounter.IsOver; i++)
            encounter.Act("auto");
        Assert.Equal(FightOutcome.Victory, encounter.Fight.Outcome);
        Assert.Equal((xp, items, 0), (lord.Sheet.Jobs["labyrinth-lord"].Experience, lord.Sheet.Items.Values.Sum(), lord.Sheet.ManaStone));
        Assert.NotNull(lord.Validate(GmAction.Create(HitloawGameRules.AwardXp, new { amount = ((MonsterStats)Content.FindCreature("horned-rabbit-2")!).Experience })));

        Assert.DoesNotContain("call", Offered(Attack().Fight));
        party.Perceive(In(Maw, 1));
        Assert.Contains("call", Offered(Attack().Fight));
        // Elsewhere, or in another job, nothing answers.
        party.Perceive(In("town", 2));
        Assert.DoesNotContain("call", Offered(Attack().Fight));
        lord.Sheet = lord.Sheet.ChangeJob(Content.Job("warrior"));
        party.Perceive(In(Maw, 3));
        Assert.False(Attack().Fight.State.Domain);
    }

    [Fact]
    public void TheHeart_IsHungryEverySeason_AndHelpsItself_ThenOverflows()
    {
        var (lord, party) = Lord();
        Assert.IsType<GmActionRejected>(Do(lord, HitloawGameRules.OwnLabyrinth, new { what = "feed the heart" }));
        // 12 floors: 2400 charges, in as many times as it takes.
        lord.Sheet = lord.Sheet with { ManaStone = 1_000 };
        Assert.IsType<GmActionApplied>(Do(lord, HitloawGameRules.OwnLabyrinth, new { what = "feed the heart" }));
        Assert.Equal((0, 1_400), (lord.Sheet.ManaStone, lord.Sheet.Domain!.Owed));
        lord.Sheet = lord.Sheet with { ManaStone = 2_000 };
        Do(lord, HitloawGameRules.OwnLabyrinth, new { what = "nourrir le cœur" });
        Assert.Equal((600, 0), (lord.Sheet.ManaStone, lord.Sheet.Domain!.Owed));
        party.Perceive(In(Maw, 90));
        Assert.Equal((0, 2_400), (lord.Sheet.Domain!.Hunger, lord.Sheet.Domain.Owed));
        Assert.Equal(LocalizedText.Empty, party.TakeNews());

        party.Perceive(In("town", 180));
        Assert.Contains("not fed this season", party.TakeNews()[Language.English]);
        Assert.Equal(LocalizedText.Empty, party.TakeNews());
        Assert.Contains("people disappear nearby", lord.Describe()[Language.English]);
        Assert.IsType<GmActionRejected>(Do(lord, HitloawGameRules.OwnLabyrinth, new { what = "feed the heart" }));
        // Another job does not stop the hunger.
        lord.Sheet = lord.Sheet.ChangeJob(Content.Job("warrior"));
        party.Perceive(In(Maw, 270));
        Assert.Contains("overflows", party.TakeNews()[Language.English]);
        lord.Sheet = lord.Sheet with { ManaStone = 5_000 };
        Do(lord, HitloawGameRules.OwnLabyrinth, new { what = "feed the heart" });
        Assert.Equal(0, lord.Sheet.Domain!.Hunger);
    }

    [Fact]
    public void WhenTheHeartDies_TheDomainIsLost_AndItsLordFallsTo1Hp()
    {
        var (lord, _) = Lord();
        Assert.IsType<GmActionApplied>(Do(lord, HitloawGameRules.OwnLabyrinth, new { what = "the heart is destroyed" }));
        Assert.Null(lord.Sheet.Domain);
        Assert.Equal(1, lord.Stats.HitPoints);

        // Their own guardian brought down by the party.
        (lord, var party) = Lord(60, 1);
        var encounter = (HitloawEncounter)party.StartEncounter([GmAction.Create("start_combat", new { monster = "Horned Rabbit", level = 1, count = 1, kind = "heart guardian" })], new SeededRandomSource(4));
        for (int i = 0; i < 80 && !encounter.IsOver; i++)
            encounter.Act("attack 1");
        Assert.Equal(FightOutcome.Victory, encounter.Fight.Outcome);
        Assert.Null(lord.Sheet.Domain);
        Assert.Equal(1, lord.Stats.HitPoints);
    }
}
