using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>What the games played with a model brought up (docs/OPEN_QUESTIONS.md, "Playtest log").</summary>
public class PlaytestTests
{
    private static readonly Catalog Content = Catalog.Instance;
    private static readonly HitloawGameRules Rules = HitloawGameRules.Instance;

    private static HitloawCharacter Someone(string name, string job, int level) =>
        new(CharacterBuilder.Recruit(name, Content.FindSpecies("human"), Content.Job(job), level));

    /// <summary>Two party members in the world of Arvance, where the merchant offering <paramref name="service"/> is.</summary>
    private static (GameEngine Engine, HitloawCharacter Hero, string Merchant) At(string service, params string[] answers)
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup("arvance", null, null);
        var hero = Someone("Maren", "warrior", 10);
        hero.Sheet = hero.Sheet with { Money = 5_000 };
        var session = GameSession.Create("g", "G", Rules, hero, Language.English, 1, adventure: adventure, setting: setting, companions: [new NewCompanion(Someone("Sive", "priest", 10))]);
        var world = session.World;
        var merchant = world.Npcs.First(n => n.Shop?.Offers.Any(o => o.Service == service) == true);
        world.CurrentLocationId = merchant.LocationId;
        merchant.Met = true;
        var engine = new GameEngine(session, Rules, new ScriptedProvider([.. answers, .. Enumerable.Repeat("""{ "narration": "Nothing more.", "actions": [] }""", 4)]));
        return (engine, (HitloawCharacter)engine.Character, merchant.Name);
    }

    [Fact]
    public async Task AServicePerPerson_AskedOncePerMember_IsPaidOnce()
    {
        const string toll = """{ "type": "buy_service", "service": "Labyrinth entry", "merchant": "@", "target": "Maren", "detail": "none", "haggle_check": "no" }""";
        var merchant = At("labyrinth-entry").Merchant;
        var one = toll.Replace("@", merchant);
        var (engine, hero, _) = At("labyrinth-entry", $$"""{ "narration": "They wave you in.", "actions": [ {{one}}, {{one.Replace("Maren", "Sive")}} ] }""");

        await engine.PlayAsync("We pay for the two of us.");

        Assert.Equal(5_000 - 2 * 100, hero.Sheet.Money);
    }

    [Theory]
    [InlineData(12 * 60, 18 * 60)]
    [InlineData(18 * 60, 12 * 60)]
    [InlineData(23 * 60, 8 * 60)]
    public async Task ANightAtTheInn_EndsInTheMorning(int bedtime, int expected)
    {
        var merchant = At("inn-night").Merchant;
        var (engine, _, _) = At("inn-night",
            """{ "narration": "You sleep.", "actions": [ { "type": "buy_service", "service": "Night at an inn", "merchant": "@", "target": "Maren", "detail": "none", "haggle_check": "no" } ] }""".Replace("@", merchant));
        engine.Session.Story.Time = bedtime;

        var turn = await engine.PlayAsync("I take a room for the night.");

        Assert.Equal(bedtime + expected, engine.Session.Story.Time);
        Assert.Contains(turn.Outputs, o => o.Text.English.StartsWith("Waking: ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SomeoneGoingAlong_GetsTheFiguresOfTheirJob_AndAPorterNone()
    {
        const string follow = """{ "type": "npc_follow", "name": "@", "party": "joins the character", "fights_as": "#" }""";
        var (engine, _, _) = At("inn-night", $$"""{ "narration": "They come along.", "actions": [ {{follow.Replace("@", "Dagna").Replace("#", "Warrior")}}, {{follow.Replace("@", "Joss").Replace("#", "does not fight")}} ] }""");
        foreach (var name in new[] { "Dagna", "Joss" })
            engine.Session.World.Npcs.Add(new Npc { Id = name, Name = name, Description = "Someone.", LocationId = engine.Session.World.CurrentLocationId, Met = true });

        var turn = await engine.PlayAsync("Come along, both of you.");

        Assert.Equal("warrior-10", engine.Session.World.FindNpc("Dagna")!.Creature);
        Assert.Null(engine.Session.World.FindNpc("Joss")!.Creature);
        Assert.Contains(turn.Outputs, o => o.Text.English.Contains("Dagna will fight at their side (Warrior)", StringComparison.Ordinal));
        Assert.Equal(["Dagna"], engine.Party.Fighters.Select(f => f.Name));
    }

    /// <summary>Nobody goes down for money: whoever joins, or comes to fight, against a payment is sent back; a slave is bought.</summary>
    [Theory]
    [InlineData("""{ "type": "recruit_companion", "name": "Dagna", "class": "Warrior", "species": "Human", "bond": "free" }""", true)]
    [InlineData("""{ "type": "npc_follow", "name": "Dagna", "party": "joins the character", "fights_as": "Warrior" }""", true)]
    [InlineData("""{ "type": "npc_follow", "name": "Dagna", "party": "joins the character", "fights_as": "does not fight" }""", false)]
    [InlineData("""{ "type": "recruit_companion", "name": "Dagna", "class": "Warrior", "species": "Human", "bond": "slave" }""", false)]
    public async Task NobodyIsHired_OnlyASlaveIsBought(string joins, bool refused)
    {
        const string pay = """{ "type": "take_money", "amount": 10, "currency": "silver" }""";
        var (engine, hero, _) = At("inn-night", $$"""{ "narration": "Dagna pockets the coins.", "actions": [ {{pay}}, {{joins}} ] }""",
            """{ "narration": "Dagna laughs and pushes the coins back.", "actions": [] }""");
        // Where nothing is sold, so that no other net speaks of the payment.
        engine.Session.World.CurrentLocationId = "north-fields";
        engine.Session.World.Npcs.Add(new Npc { Id = "Dagna", Name = "Dagna", Description = "A hunter.", LocationId = "north-fields", Met = true });

        await engine.PlayAsync("I pay Dagna 10 silver to come with us.");

        Assert.Equal(refused, engine.Session.Log.OfType<GmAnswerRejected>().Any(r => r.Nets.Contains(GmAnswerRejected.PaidHire)));
        Assert.Equal(refused ? 5_000 : 4_000, hero.Sheet.Money);
        Assert.Equal(!refused, engine.Session.World.FindNpc("Dagna")!.Following);
    }

    [Fact]
    public void NoRecruitOfTheContent_HasAPrice() =>
        Assert.NotNull(((IGameRules)Rules).ValidateHire(GmAction.Create("take_money", new { amount = 10, currency = "silver" })));

    private static HitloawParty WithDagna(string creature = "warrior-10") => new(new Party(Someone("Maren", "warrior", 10), [],
        [new Follower(new Npc { Id = "dagna", Name = "Dagna", Description = "A hunter defending her village.", Creature = creature, Following = true }),
         new Follower(new Npc { Id = "joss", Name = "Joss", Description = "A porter.", Following = true })]));

    [Fact]
    public void SomeoneGoingAlong_FightsAtThePartysSide_TakesTheirShare_AndResumes()
    {
        var party = WithDagna();
        var encounter = (HitloawEncounter)party.StartEncounter([Rules.FoeAction(new("walking-bramble-8", 2), Language.English)!], new SeededRandomSource(3));
        Assert.Equal(["Maren", "Dagna"], encounter.Fight.Members.Select(m => m.Name.English));
        var again = (HitloawEncounter)party.LoadEncounter(JsonSerializer.Deserialize<JsonElement>(encounter.Save().GetRawText()), new SeededRandomSource(3));
        Assert.Equal(JsonSerializer.Serialize(encounter.Save()), JsonSerializer.Serialize(again.Save()));

        long before = ((HitloawCharacter)party.Hero).Sheet.Jobs["warrior"].Experience;
        while (!again.IsOver)
            again.Act("auto");
        Assert.Equal(FightOutcome.Victory, again.Fight.Outcome);
        Assert.Contains(again.Fight.Log, x => x.Text.English.StartsWith("Dagna", StringComparison.Ordinal));
        Assert.DoesNotContain(again.Fight.Log, x => x.Text.English.StartsWith("Dagna: +", StringComparison.Ordinal));
        int alone = Spoils.Share(10, again.Fight.Foes.Select(f => f.Monster), 1);
        if (again.Fight.Members.All(m => !m.Dead))
            Assert.Equal(alone / 2, again.Fight.ExperienceEach);
    }

    [Fact]
    public void SomeoneGoingAlongWhoDies_IsReportedToTheWorld()
    {
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var encounter = (HitloawEncounter)WithDagna("mage-5").StartEncounter([Rules.FoeAction(new("walking-bramble-8", 4), Language.English)!], new SeededRandomSource(seed));
            while (!encounter.IsOver)
                encounter.Act("auto");
            bool died = encounter.Fight.Members.Single(m => m.Ally).Dead;
            Assert.Equal(died ? ["Dagna"] : [], encounter.FallenFollowers);
            if (died)
                return;
        }
        Assert.Fail("She never dies.");
    }

    [Fact]
    public void ADuel_IsFoughtAlone()
    {
        var encounter = (HitloawEncounter)WithDagna().StartEncounter([GmAction.Create("fight_people", new { job = "Warrior", level = 10, count = 1, cause = "duel" })], new SeededRandomSource(1));
        Assert.Single(encounter.Fight.Members);
    }

    private static Fight AgainstOutlaws(ulong seed, int count = 1, int level = 7) =>
        Fight.Start([new FightMember("hero", Someone("Maren", "warrior", 20)), new FightMember("c1", Someone("Sive", "priest", 20))],
            [new((IFoe)Content.FindCreature($"outlaw-{level}")!, count)], new SeededRandomSource(seed), Surprised.Foes);

    [Fact]
    public void DemandingSurrender_EndsTheFight_NobodyHurt_OrIsRefusedOnce()
    {
        var fights = Enumerable.Range(1, 60).Select(seed => AgainstOutlaws((ulong)seed)).ToList();
        foreach (var fight in fights)
            fight.Act("demand");
        var won = fights.Where(f => f.Foes.All(x => x.Surrendered)).ToList();
        Assert.NotEmpty(won);
        Assert.All(won, f => Assert.Equal((FightOutcome.Victory, false), (f.Outcome, f.Foes.Single().Dead)));
        // Stronger ones, who outlive the round after they refuse.
        var harder = Enumerable.Range(1, 60).Select(seed => AgainstOutlaws((ulong)seed, count: 2, level: 20)).ToList();
        foreach (var fight in harder)
            fight.Act("demand");
        var refused = harder.First(f => !f.IsOver && f.AwaitsHero);
        Assert.Contains("once a fight", Assert.Throws<LocalizedException>(() => refused.Act("demand")).Text.English);
    }

    [Fact]
    public void Monsters_DoNotSurrender()
    {
        var fight = Fight.Start([new FightMember("hero", Someone("Maren", "warrior", 20))], [new((IFoe)Content.FindCreature("kobold-digger-2")!, 1)], new SeededRandomSource(1), Surprised.Foes);
        Assert.Throws<LocalizedException>(() => fight.Act("demand"));
    }

    /// <summary>A sentence is something said, which costs nothing; a mistyped command is still refused.</summary>
    [Fact]
    public void WordsInAFight_AreSaid_AndTheTurnStays()
    {
        var fight = AgainstOutlaws(1);
        fight.Act("Put the axe down, Hesk, nobody has to die here.");
        Assert.True(fight.AwaitsHero);
        Assert.Contains(fight.Log, x => x.Text.English.Contains("Put the axe down, Hesk", StringComparison.Ordinal));
        Assert.All(fight.Foes, f => Assert.True(f.Stands));
        Assert.Throws<LocalizedException>(() => fight.Act("attakc 1"));
    }

    [Fact]
    public void ABackRowAlone_IsSaidToBeExposed()
    {
        var fight = AgainstOutlaws(1);
        fight.Hero.Back = false;
        fight.Members.Last().Back = true;
        fight.Act("back");
        Assert.Contains(fight.Log, x => x.Text.English.StartsWith("Nobody holds the front", StringComparison.Ordinal));
    }

    [Fact]
    public void TheBonusPointsShown_AreTheFreeOnes()
    {
        var hero = Someone("Ren", "villager", 5);
        hero.Sheet = hero.Sheet with { OriginKind = HeroOriginKind.Transported, Isekai = true };
        Assert.Contains($"{Isekai.Points(hero.Sheet) - Isekai.ResetCost} free out of {Isekai.Points(hero.Sheet)}", hero.Describe()[Language.English]);
        // With what the options cost, and that no altar would answer yet.
        Assert.Contains(Isekai.Prices[Language.English], hero.Describe()[Language.English]);
        Assert.Contains("1, 3, 7, 15, 31, 63 points in all", Isekai.Prices[Language.English]);
        Assert.Contains("no other unlocked job", hero.Describe()[Language.English]);
    }

    [Fact]
    public void ANewJob_IsTakenOnlyByAWarnedPlayer()
    {
        var hero = Someone("Maren", "warrior", 20);
        hero.Sheet = hero.Sheet with { Money = 10_000, Deeds = [.. Deeds.All] };
        Assert.Contains("starting over", Assert.IsType<GmActionRejected>(hero.Apply(GmAction.Create("change_job", new { job = "Explorer", warned = "no" }))).Reason.English);
        var taken = Assert.IsType<GmActionApplied>(hero.Apply(GmAction.Create("change_job", new { job = "Explorer", warned = "yes" })));
        Assert.StartsWith("Maren is now an Explorer, level 1", taken.Note.English);
        // Back to a job already learned: nothing is lost, nothing to be warned of.
        Assert.IsType<GmActionApplied>(hero.Apply(GmAction.Create("change_job", new { job = "Warrior", warned = "no" })));
        Assert.Equal(20, hero.Sheet.Level);
    }

    private static (HitloawCharacter Hero, HitloawCharacter Friend, string Sword) WithABonusSword()
    {
        var hero = Someone("Ren", "villager", 5);
        var friend = Someone("Sive", "priest", 10);
        _ = new HitloawParty(new Party(hero, [new PartyMember("c1", friend)]));
        hero.Sheet = hero.Sheet with { OriginKind = Rpg.Game.Rules.HeroOriginKind.Transported, Isekai = true, Money = 100_000 };
        friend.Sheet = friend.Sheet with { Money = 100_000 };
        Assert.IsType<GmActionApplied>(hero.Apply(GmAction.Create("character_reset", new { options = "bonus-weapon 4", shape = "long-sword" })));
        return (hero, friend, Assert.Single(hero.Sheet.BonusItems));
    }

    private static LocalizedText? Shop(HitloawCharacter seller, string item) => seller.Validate(Rules.Trade!.ItemAction(Rules.Trade.FindItem(item)!, 1, gain: false));
    private static LocalizedText? Auction(HitloawCharacter seller, string item) => seller.Validate(GmAction.Create("auction_item", new { item }));

    [Fact]
    public void ABonusItem_IsNeverSold_ButTheSameItemBoughtIs()
    {
        var (hero, friend, sword) = WithABonusSword();
        Assert.Contains("cannot be sold", Shop(hero, sword)!.English);
        Assert.Contains("cannot be sold", Auction(hero, sword)!.English);
        // It may still be lent; the borrower does not sell it either.
        Assert.Null(hero.Validate(GmAction.Create("take_item", new { item = sword, quantity = 1 })));
        hero.Release(sword, 1);
        friend.Receive(sword, 1);
        Assert.Contains("cannot be sold", Auction(friend, sword)!.English);
        friend.Receive(sword, 1);
        Assert.Null(Auction(friend, sword));
        hero.Receive(sword, 2);
        Assert.Null(Shop(hero, sword));
        Assert.Contains("never sold", hero.Describe().English);
    }

    [Fact]
    public void ABonusItemFusedWithACard_StaysABonusItem_AndLeavesNoMaterials()
    {
        int fused = 0, lost = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var (hero, _, sword) = WithABonusSword();
            var fusible = Content.Cards.First(c => Catalog.Accepts(Content.Item(sword), c));
            hero.Receive(Catalog.CardPrefix + fusible.Id, 1);
            var before = hero.Sheet.Items.Keys.ToHashSet();
            var fusion = GmAction.Create("fuse_card", new { item = sword, card = Catalog.CardPrefix + fusible.Id, kobold = "no", smith = "a Blacksmith of the place, paid" });
            Assert.IsType<GmRollRequired>(hero.Apply(fusion));
            if (hero.Roll(fusion, new SeededRandomSource(seed)).Success == true)
            {
                fused++;
                var powered = Assert.Single(hero.Sheet.BonusItems);
                Assert.NotEqual(sword, powered);
                Assert.Contains("cannot be sold", Auction(hero, powered)!.English);
            }
            else
            {
                lost++;
                Assert.Subset(before, hero.Sheet.Items.Keys.ToHashSet());
            }
        }
        Assert.True(fused > 0 && lost > 0);
    }

    [Fact]
    public void TheSheet_TellsTheProgressToTheNextLevel() =>
        Assert.Contains($"XP 0/{Ranks.ExperienceToNext(5)} to level 6", Someone("Maren", "warrior", 5).Describe().English);
}
