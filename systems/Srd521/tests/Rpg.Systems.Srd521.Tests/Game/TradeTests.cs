using Rpg.AI;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Trade: buy_item and sell_item at the catalog's prices, with the merchants of the content and their stock; buy_service.</summary>
public class TradeTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    /// <summary>Answers in order, the last one repeated.</summary>
    private sealed class QueueGm(params string[] answers) : ILlmProvider
    {
        private int _calls;

        public List<LlmRequest> Requests { get; } = [];

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            var content = request.JsonSchema?.Name == GmResponse.NarrationSchema.Name ? """{ "narration": "…", "actions": [] }"""
                : answers[Math.Min(_calls++, answers.Length - 1)];
            return Task.FromResult(new LlmResponse(content, "stop", null));
        }

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>A Fighter at Highcairn's market, Master Hobb and Lune met, with <paramref name="gold"/> GP in the purse.</summary>
    private static (GameEngine Engine, QueueGm Gm) AtTheMarket(int gold, params string[] answers)
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, "highcairn-guild", null);
        var hero = Rules.CreateCharacter(Pregenerated.OfClass("fighter")!);
        var session = GameSession.Create("g", "G", Rules, hero, Language.English, 1, adventure: adventure, setting: setting);
        var world = session.World;
        world.CurrentLocationId = world.Locations.First(l => l.SourceId == "cairn-market").Id;
        foreach (var npc in world.Npcs.Where(n => n.SourceId is "master-hobb" or "lune-herbalist"))
            npc.Met = true;
        var gm = new QueueGm(answers);
        var engine = new GameEngine(session, Rules, gm);
        var character = (Srd521PlayerCharacter)engine.Character;
        character.Sheet = character.Sheet with { Purse = Money.Gp(gold) };
        return (engine, gm);
    }

    private static Srd521PlayerCharacter Hero(GameEngine engine) => (Srd521PlayerCharacter)engine.Character;

    /// <summary>
    /// A Fighter and a Cleric companion (Mira) at <paramref name="place"/> of the world (the Stone Kettle, the Harvest Temple),
    /// its NPCs met, with <paramref name="gold"/> GP in the hero's purse.
    /// </summary>
    private static (GameEngine Engine, QueueGm Gm) At(string place, int gold, params string[] answers)
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, adventure) = library.Setup(null, "highcairn-guild", null);
        var hero = Rules.CreateCharacter(Pregenerated.OfClass("fighter")!);
        var mira = Rules.CreateCharacter(Pregenerated.OfClass("cleric")!);
        var session = GameSession.Create("g", "G", Rules, hero, Language.English, 1, adventure: adventure, setting: setting, companions: [new NewCompanion(mira)]);
        var world = session.World;
        world.CurrentLocationId = world.Locations.First(l => l.SourceId == place).Id;
        foreach (var npc in world.Npcs.Where(n => n.LocationId == world.CurrentLocationId))
            npc.Met = true;
        var gm = new QueueGm(answers);
        var engine = new GameEngine(session, Rules, gm);
        Hero(engine).Sheet = Hero(engine).Sheet with { Purse = Money.Gp(gold) };
        return (engine, gm);
    }

    private static Srd521PlayerCharacter Mira(GameEngine engine) => (Srd521PlayerCharacter)engine.Party.Companions[0].Character;

    private static string Service(string service, string merchant, string target = "Thorin", string detail = "none", string extra = "") =>
        $$"""{ "narration": "Done.", "actions": [ { "type": "buy_service", "service": "{{service}}", "merchant": "{{merchant}}", "target": "{{target}}", "detail": "{{detail}}", "haggle_check": "no" } ]{{extra}} }""";

    private static string Buy(string item, int quantity, string merchant = "Master Hobb", string haggle = "no") =>
        $$"""{ "narration": "Done.", "actions": [ { "type": "buy_item", "item": "{{item}}", "quantity": {{quantity}}, "merchant": "{{merchant}}", "haggle_check": "{{haggle}}" } ] }""";

    private static string Sell(string item, int quantity, string merchant = "Master Hobb") =>
        $$"""{ "narration": "Done.", "actions": [ { "type": "sell_item", "item": "{{item}}", "quantity": {{quantity}}, "merchant": "{{merchant}}", "haggle_check": "no" } ] }""";

    private const string Nothing = """{ "narration": "Nothing more.", "actions": [] }""";

    [Fact]
    public async Task TheGm_SeesTheMerchantsStock_WithItsPrices()
    {
        var (engine, gm) = AtTheMarket(50, Nothing);

        await engine.PlayAsync("I look at the stalls.");

        var prompt = gm.Requests[0].Messages[0].Content;
        Assert.Contains("Merchant, sells: Dagger (2 GP), Handaxe (5 GP)", prompt);
        Assert.Contains("Scale Mail (50 GP) ×1", prompt);
        Assert.Contains("Potion of Healing (50 GP) ×4", prompt);
        Assert.Contains("buy_item", prompt);
    }

    [Fact]
    public async Task Buying_TakesTheCatalogPrice_AndGivesTheItem()
    {
        var (engine, _) = AtTheMarket(50, Buy("Longsword", 1), Nothing);
        int before = Hero(engine).Sheet.Inventory.Where(e => e.ItemId == "longsword").Sum(e => e.Quantity);

        var outputs = (await engine.PlayAsync("I buy a longsword.")).Outputs.Select(o => o.Text.English).ToList();

        Assert.Contains(outputs, o => o.StartsWith("Bought from Master Hobb: Longsword ×1 for 15 GP", StringComparison.Ordinal));
        Assert.Equal(Money.Gp(35), Hero(engine).Sheet.Purse);
        Assert.Equal(before + 1, Hero(engine).Sheet.Inventory.Where(e => e.ItemId == "longsword").Sum(e => e.Quantity));
    }

    [Fact]
    public async Task TheStock_IsCounted()
    {
        var (engine, gm) = AtTheMarket(200, Buy("Potion of Healing", 3, "Lune the Herbalist"), Buy("Potion of Healing", 2, "Lune the Herbalist"), Nothing);

        await engine.PlayAsync("Three potions, please.");
        await engine.PlayAsync("Two more.");

        Assert.Equal(Money.Gp(50), Hero(engine).Sheet.Purse);
        var lune = engine.Session.World.Npcs.First(n => n.SourceId == "lune-herbalist");
        Assert.Equal(1, lune.Shop!.Stock.First(s => s.Item == "potion-of-healing").Quantity);
        Assert.Contains(gm.Requests, r => r.Messages[^1].Content.Contains("Lune the Herbalist only has 1 Potion of Healing", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WhatTheMerchantDoesNotSell_OrTheHeroCannotPay_IsRefused()
    {
        var (engine, gm) = AtTheMarket(10, Buy("Plate Armor", 1), Buy("Longsword", 1), Nothing);

        await engine.PlayAsync("I want plate armor, or a longsword.");

        var corrections = string.Join("\n", gm.Requests.Skip(1).Select(r => r.Messages[^1].Content));
        Assert.Contains("Master Hobb does not sell Plate Armor", corrections);
        Assert.Contains("Longsword ×1 costs 15 GP", corrections);
        Assert.Equal(Money.Gp(10), Hero(engine).Sheet.Purse);
    }

    [Fact]
    public async Task Haggling_NeedsTheCheckItNames_SucceededInTheScene()
    {
        var (engine, gm) = AtTheMarket(50, Buy("Longsword", 1, haggle: "Persuasion"), Buy("Longsword", 1), Nothing);
        // A successful check of the scene that is not the haggle.
        engine.Session.Log.Add(new RollResolved("request_check", LocalizedText.Empty, true)
            { Action = GmAction.Create("request_check", new { test = "Perception", dc = 10, mode = "normal" }) });

        await engine.PlayAsync("I haggle for the longsword.");

        Assert.Contains(gm.Requests, r => r.Messages[^1].Content.Contains(
            "\"haggle_check\" names \"Persuasion\", which is not a successful check of this scene (Perception)", StringComparison.Ordinal));
        Assert.Equal(Money.Gp(35), Hero(engine).Sheet.Purse);
    }

    [Fact]
    public async Task ASuccessfulHaggle_NamedByItsSkill_TakesATenthOff()
    {
        var (engine, _) = AtTheMarket(50, Buy("Longsword", 1, haggle: "Persuasion check"), Nothing);
        engine.Session.Log.Add(new RollResolved("request_check", LocalizedText.Empty, true)
            { Action = GmAction.Create("request_check", new { test = "Persuasion", dc = 12, mode = "advantage" }) });

        var outputs = (await engine.PlayAsync("I haggle for the longsword.")).Outputs.Select(o => o.Text.English).ToList();

        Assert.Contains(outputs, o => o.StartsWith("Bought from Master Hobb: Longsword ×1 for 13 GP 5 SP (haggled)", StringComparison.Ordinal));
        Assert.Equal(Money.Cp(3650), Hero(engine).Sheet.Purse);
    }

    /// <summary>The GM says what the hero's reputation is worth; the engine keeps it between a tenth and a fifth, and only after a successful check.</summary>
    [Theory]
    [InlineData(15, "Persuasion", "for 12 GP 7 SP 5 CP (haggled: 15%)")]
    [InlineData(60, "Persuasion", "for 12 GP (haggled: 20%)")]
    [InlineData(1, "Persuasion", "for 13 GP 5 SP (haggled)")]
    [InlineData(20, "no", "for 15 GP")]
    public async Task AGoodReputation_ImprovesASuccessfulHaggle(int percent, string check, string expected)
    {
        var (engine, _) = AtTheMarket(50, Buy("Longsword", 1, haggle: check).Replace("\"haggle_check\"", $"\"haggle_percent\": {percent}, \"haggle_check\"", StringComparison.Ordinal), Nothing);
        engine.Session.Log.Add(new RollResolved("request_check", LocalizedText.Empty, true)
            { Action = GmAction.Create("request_check", new { test = "Persuasion", dc = 12 }) });

        var outputs = (await engine.PlayAsync("I haggle for the longsword.")).Outputs.Select(o => o.Text.English).ToList();

        Assert.Contains(outputs, o => o.StartsWith("Bought from Master Hobb: Longsword ×1 " + expected, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TradeActions_AreOfferedOnlyWhileAMerchantIsHere()
    {
        var (engine, gm) = AtTheMarket(50, Buy("Longsword", 1), Nothing);
        var world = engine.Session.World;
        world.CurrentLocationId = world.Locations.First(l => l.SourceId == "adventurers-guild").Id;

        await engine.PlayAsync("I buy a longsword.");

        Assert.DoesNotContain("buy_item", gm.Requests[0].Messages[0].Content);
        Assert.Contains(gm.Requests, r => r.Messages[^1].Content.Contains("buy_item: no merchant keeping a shop is here", StringComparison.Ordinal));
        Assert.Equal(Money.Gp(50), Hero(engine).Sheet.Purse);
    }

    [Fact]
    public async Task APurchaseMadeByHand_IsSentBackOnce()
    {
        const string byHand = """{ "narration": "Done.", "actions": [ { "type": "give_item", "item": "Longsword", "quantity": 1 }, { "type": "take_money", "amount": 15, "currency": "gp" } ] }""";
        var (engine, gm) = AtTheMarket(50, byHand, Buy("Longsword", 1), Nothing);

        await engine.PlayAsync("I buy a longsword.");

        var rejected = engine.Session.Log.OfType<GmAnswerRejected>().Single();
        Assert.Equal([GmAnswerRejected.HandPurchase], rejected.Nets);
        Assert.Contains("Purchase made by hand (Longsword)", gm.Requests[1].Messages[^1].Content);
        Assert.Equal(Money.Gp(35), Hero(engine).Sheet.Purse);
    }

    [Fact]
    public async Task Selling_PaysHalfTheCatalogPrice()
    {
        var (engine, _) = AtTheMarket(0, Sell("Dagger", 1), Nothing);
        var character = Hero(engine);
        character.Sheet = character.Sheet with { Inventory = [.. character.Sheet.Inventory, new InventoryEntry("dagger", 1)] };

        var outputs = (await engine.PlayAsync("I sell my dagger.")).Outputs.Select(o => o.Text.English).ToList();

        Assert.Contains(outputs, o => o.StartsWith("Sold to Master Hobb: Dagger ×1 for 1 GP", StringComparison.Ordinal));
        Assert.Equal(Money.Gp(1), Hero(engine).Sheet.Purse);
    }

    [Fact]
    public void Prices_FollowTheGamesRules()
    {
        var sword = Rules.Trade.FindItem("longsword")!;

        Assert.Equal(1500, sword.Price);
        Assert.Equal(1500, Rpg.Game.Rules.Trade.BuyingPrice(sword, 1));
        Assert.Equal(1350, Rpg.Game.Rules.Trade.BuyingPrice(sword, 1, haggle: Rpg.Game.Rules.Trade.HagglePercent));
        Assert.Equal(750, Rpg.Game.Rules.Trade.SellingPrice(sword, 1));
        Assert.Equal(900, Rpg.Game.Rules.Trade.SellingPrice(sword, 1, haggle: Rpg.Game.Rules.Trade.HagglePercent));
        Assert.Equal("take_money", Rules.Trade.MoneyAction(1350, gain: false).Type);
        Assert.Equal("sp", Rules.Trade.MoneyAction(1350, gain: false).GetString("currency"));
        Assert.Equal(135, Rules.Trade.MoneyAction(1350, gain: false).GetInt("amount"));
    }

    [Fact]
    public async Task ANightAtTheInn_IsPaidPerMember_AndIsThePartysLongRest()
    {
        // The GM also sets "rest": the night is the inn's, not rested twice.
        var (engine, gm) = At("stone-kettle-inn", 10, Service("Inn Stay (Modest)", "Bram Larron", extra: ", \"rest\": \"night's sleep (long rest)\""), Nothing);
        Hero(engine).Sheet = Hero(engine).Sheet with { CurrentHitPoints = 1 };
        Mira(engine).Sheet = Mira(engine).Sheet with { CurrentHitPoints = 1 };
        var before = engine.Session.Story.Time;

        await engine.PlayAsync("We take two rooms for the night.");

        Assert.Contains("Inn Stay (Modest) (5 SP per person)", gm.Requests[0].Messages[0].Content);
        Assert.Contains("buy_service", gm.Requests[0].Messages[0].Content);
        Assert.Equal(Money.Gp(9), Hero(engine).Sheet.Purse);
        Assert.Equal(Hero(engine).Stats().MaxHitPoints, Hero(engine).Sheet.CurrentHitPoints);
        Assert.Equal(Mira(engine).Stats().MaxHitPoints, Mira(engine).Sheet.CurrentHitPoints);
        Assert.True(engine.Session.Story.Time - before >= 8 * 60);
        Assert.Empty(engine.Session.Log.OfType<ActionRejected>());
    }

    [Fact]
    public async Task TheNightOfAnInn_WrittenAsARestToo_IsSleptOnce()
    {
        const string both = """
            { "narration": "Bram hands you the keys.", "actions": [ { "type": "buy_service", "service": "Inn Stay (Modest)", "merchant": "Bram Larron", "target": "Thorin", "detail": "none", "haggle_check": "no" },
              { "type": "rest", "kind": "long" } ] }
            """;
        var (engine, _) = At("stone-kettle-inn", 10, both, Nothing);

        await engine.PlayAsync("We take two rooms for the night.");

        Assert.Single(engine.Session.Log.OfType<ActionApplied>(), e => e.Type == "rest");
    }

    /// <summary>The GM counts the night it has just told in the length of the next scene: the party woke at 6 am and left at 2 pm.</summary>
    [Theory]
    [InlineData("8 hours", 60)]
    [InlineData("2 hours", 120)]
    public async Task ANightAlreadySlept_IsNotCountedInTheNextScene(string duration, int minutes)
    {
        string Ending(string length) => $$"""{ "narration": "You close the door.", "actions": [ { "type": "end_scene", "title": "The inn", "duration": "{{length}}" } ] }""";
        const string night = """
            { "narration": "Bram hands you the keys.", "actions": [ { "type": "buy_service", "service": "Inn Stay (Modest)", "merchant": "Bram Larron", "target": "Thorin", "detail": "none", "haggle_check": "no" },
              { "type": "end_scene", "title": "The night", "duration": "8 hours" } ] }
            """;
        var (engine, _) = At("stone-kettle-inn", 10, night, "Summary.", Ending(duration), "Summary.", Nothing, Nothing);

        await engine.PlayAsync("We take two rooms for the night.");
        var woken = engine.Session.Story.Time;
        await engine.PlayAsync("We go down.");

        Assert.Equal(minutes, engine.Session.Story.Time - woken);
    }

    [Fact]
    public async Task AnItemTakenAndGivenBackInOneAnswer_IsAskedAbout()
    {
        const string both = """
            { "narration": "Bram takes your flail.", "actions": [ { "type": "take_item", "by": "Thorin", "item": "Flail", "quantity": 1 }, { "type": "give_item", "by": "Thorin", "item": "Flail", "quantity": 1 } ] }
            """;
        var (engine, gm) = At("stone-kettle-inn", 10, both, Nothing);

        await engine.PlayAsync("I give Bram my flail.");

        Assert.Contains("the two cancel out", gm.Requests[1].Messages[^1].Content);
    }

    [Fact]
    public async Task ANightAtTheInnChargedByHand_IsSentBackOnce()
    {
        const string byHand = """{ "narration": "Bram hands you the keys.", "actions": [ { "type": "take_money", "amount": 1, "currency": "gp" } ], "rest": "night's sleep (long rest)" }""";
        var (engine, gm) = At("stone-kettle-inn", 10, byHand, Service("Inn Stay (Modest)", "Bram Larron"), Nothing);

        await engine.PlayAsync("We take two rooms for the night.");

        var rejected = engine.Session.Log.OfType<GmAnswerRejected>().Single();
        Assert.Equal([GmAnswerRejected.HandPurchase], rejected.Nets);
        Assert.Contains("Service paid by hand while a merchant offers it here (inn-stay-modest (Bram Larron), inn-stay-comfortable (Bram Larron))", gm.Requests[1].Messages[^1].Content);
        Assert.Equal(Money.Gp(9), Hero(engine).Sheet.Purse);
    }

    private const string TwoSilver = """{ "type": "take_money", "amount": 2, "currency": "sp" }""";

    [Fact]
    public async Task ARoomChargedOnArrival_IsSentBack_ToTellThePricesFirst()
    {
        const string arrive = """{ "type": "change_location", "location": "The Stone Kettle", "description": "An inn.", "light": "dim light", "terrain": "none", "travel": "" }""";
        var (engine, gm) = At("adventurers-guild", 10, "");
        var inn = engine.Session.World.Locations.First(l => l.SourceId == "stone-kettle-inn").Name;
        var move = arrive.Replace("The Stone Kettle", inn, StringComparison.Ordinal);
        gm = new QueueGm($$"""{ "narration": "Two silver a night.", "actions": [ {{move}}, {{TwoSilver}} ] }""", $$"""{ "narration": "Five silver a night.", "actions": [ {{move}} ] }""", Nothing);
        engine = new GameEngine(engine.Session, Rules, gm);
        Hero(engine).Sheet = Hero(engine).Sheet with { Purse = Money.Gp(10) };

        await engine.PlayAsync("I go to the inn to rest.");

        Assert.Equal([GmAnswerRejected.HandPurchase], engine.Session.Log.OfType<GmAnswerRejected>().Single().Nets);
        Assert.Contains("Money taken by hand on arriving where services are sold (Bram Larron: Inn Stay (Modest) (5 SP per person)", gm.Requests[1].Messages[^1].Content);
        Assert.Equal(Money.Gp(10), Hero(engine).Sheet.Purse);
    }

    [Fact]
    public async Task ANightChargedByHandAgain_WithoutTheRest_IsSentBack_WithWhatWasPaid()
    {
        var byHand = $$"""{ "narration": "The night passes.", "actions": [ {{TwoSilver}} ] }""";
        const string restOnly = """{ "narration": "The night passes.", "actions": [], "rest": "night's sleep (long rest)" }""";
        // The first payment is kept (sent again unchanged), the second one is not.
        var (engine, gm) = At("stone-kettle-inn", 10, byHand, byHand, byHand, restOnly, Nothing);
        var before = engine.Session.Story.Time;

        await engine.PlayAsync("I pay for the room.");
        await engine.PlayAsync("I eat a meal and go to bed.");

        Assert.All(engine.Session.Log.OfType<GmAnswerRejected>(), r => Assert.Equal([GmAnswerRejected.HandPurchase], r.Nets));
        Assert.Contains(gm.Requests, r => r.Messages[^1].Content.Contains("Already paid in this scene: −2 SP", StringComparison.Ordinal));
        Assert.Equal(Money.Cp(980), Hero(engine).Sheet.Purse);
        Assert.True(engine.Session.Story.Time - before >= 8 * 60);
    }

    [Fact]
    public async Task ANightBoughtFromTheInnkeeper_IsNotAForgottenRest()
    {
        var (engine, _) = At("stone-kettle-inn", 10, Service("Inn Stay (Modest)", "Bram Larron"), Nothing);
        Hero(engine).Sheet = Hero(engine).Sheet with { CurrentHitPoints = 1 };

        await engine.PlayAsync("I pay for a room and go to bed.");

        Assert.Empty(engine.Session.Log.OfType<GmAnswerRejected>());
    }

    [Fact]
    public async Task APassage_IsASkilledHirelingsWage_ByTheDay()
    {
        var (engine, gm) = At("drowned-lantern", 10, Service("Skilled Hireling", "Gubb Wendle", detail: "3"), Nothing);

        var outputs = (await engine.PlayAsync("We hire a poler to take us across the Fen for three days.")).Outputs.Select(o => o.Text.English).ToList();

        Assert.Contains("Skilled Hireling (2 GP per day; detail: the number of days)", gm.Requests[0].Messages[0].Content);
        Assert.Contains(outputs, o => o.StartsWith("Service from Gubb Wendle: Skilled Hireling (3 × 2 GP per day), 6 GP", StringComparison.Ordinal));
        Assert.Equal(Money.Gp(4), Hero(engine).Sheet.Purse);
    }

    [Fact]
    public async Task AServiceByTheDay_NeedsTheNumberOfDays()
    {
        var (engine, gm) = At("drowned-lantern", 10, Service("Skilled Hireling", "Gubb Wendle", detail: "none"), Nothing);

        await engine.PlayAsync("We hire a poler.");

        Assert.Contains("Skilled Hireling: \"detail\" must be the number of days, from 1 to 1000", gm.Requests[1].Messages[^1].Content);
        Assert.Equal(Money.Gp(10), Hero(engine).Sheet.Purse);
    }

    [Fact]
    public async Task APriest_EndsAMembersCondition_ForTheSpellsPrice()
    {
        var (engine, gm) = At("harvest-temple", 250, Service("Lesser Restoration", "Sister Ysolde", "Mira", "Blinded"),
            Service("Lesser Restoration", "Sister Ysolde", "Mira", "Poisoned"), Nothing);
        Mira(engine).Sheet = Mira(engine).Sheet.WithLastingCondition(Condition.Poisoned, EffectEnd.Cure);

        await engine.PlayAsync("Sister, can you cure Mira?");

        Assert.Contains(gm.Requests, r => r.Messages[^1].Content.Contains("Mira does not have the Blinded condition", StringComparison.Ordinal));
        Assert.DoesNotContain(Condition.Poisoned, Mira(engine).Sheet.ActiveConditions);
        Assert.Equal(Money.Gp(50), Hero(engine).Sheet.Purse);
        // A priest who sells nothing is not offered buy_item.
        Assert.DoesNotContain("buy_item", gm.Requests[0].Messages[0].Content);
    }

    [Fact]
    public async Task AHealingSpellBought_IsRolledLikeAnyCare()
    {
        var (engine, _) = At("harvest-temple", 60, Service("Spellcasting: Cure Wounds", "Sister Ysolde"), Nothing);
        Hero(engine).Sheet = Hero(engine).Sheet with { CurrentHitPoints = 1 };

        await engine.PlayAsync("I pay for a healing.");

        Assert.Equal(Money.Gp(10), Hero(engine).Sheet.Purse);
        var pending = Assert.Single(engine.Session.PendingRolls);
        Assert.Equal("2d8+3", pending.Action.GetString("hit_points"));
        await engine.RollAsync();
        Assert.True(Hero(engine).Sheet.CurrentHitPoints >= 1 + 5);
    }

    [Fact]
    public async Task AServiceTheHeroCannotPay_IsRefused()
    {
        var (engine, gm) = At("harvest-temple", 10, Service("Remove Curse", "Sister Ysolde"), Nothing);

        await engine.PlayAsync("Bless me.");

        var corrections = string.Join("\n", gm.Requests.Skip(1).Select(r => r.Messages[^1].Content));
        Assert.Contains("Spellcasting: Remove Curse costs 300 GP", corrections);
        Assert.Equal(Money.Gp(10), Hero(engine).Sheet.Purse);
    }

    [Fact]
    public void ServicePrices_FollowTheSrdsTables()
    {
        var trade = Rules.Trade;

        Assert.Equal(50, trade.FindService("inn-stay-modest")!.Price);
        Assert.True(trade.FindService("inn-stay-modest")!.PerMember);
        Assert.Equal(400, trade.FindService("Séjour à l’auberge (aristocratique)")!.Price);
        Assert.Equal(1, trade.FindService("meal-squalid")!.Price);
        Assert.Equal(5000, trade.FindService("spell:cure-wounds")!.Price);
        Assert.Equal(20000, trade.FindService("Restauration partielle")!.Price);
        Assert.Equal(30000, trade.FindService("spell:remove-curse")!.Price);
        Assert.Null(trade.FindService("spell:fireball"));
        Assert.Null(trade.FindService("spell:mass-cure-wounds"));
        Assert.Equal(100, Rpg.Game.Rules.Trade.ServicePrice(trade.FindService("inn-stay-modest")!, 2));
        Assert.Equal(5000, Rpg.Game.Rules.Trade.ServicePrice(trade.FindService("spell:cure-wounds")!, 3));
        Assert.Equal("rest", trade.ServiceEffect(trade.FindService("inn-stay-poor")!, null).Action!.Type);
        Assert.Null(trade.ServiceEffect(trade.FindService("meal-poor")!, null).Action);
        Assert.NotNull(trade.ServiceEffect(trade.FindService("spell:greater-restoration")!, "Blinded").Error);
        Assert.Equal("curse", trade.ServiceEffect(trade.FindService("spell:greater-restoration")!, "malédiction").Action!.GetString("condition"));
    }

    /// <summary>willowford-shrine where Old Wenna, in the first scene, sells torches and meals (a shop written by the adventure).</summary>
    private static Rpg.Game.Adventures.Adventure WennaSells(params string[] offers) =>
        Rules.Adventures.Single(a => a.Id == "willowford-shrine") is var adventure
            ? adventure with
            {
                Npcs = [.. adventure.Npcs.Select(n => n.Id == "wenna"
                    ? n with { Shop = new SettingShop([new SettingStock("torch")], new("du cidre (2 pc)", "cider (2 CP)"), offers) } : n)],
            }
            : throw new InvalidOperationException();

    [Fact]
    public async Task AnAdventuresMerchant_SellsOnceTheGmIntroducesThem()
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, _) = library.Setup(null, null, "willowford-shrine");
        var adventure = WennaSells("meal-modest");
        Assert.Empty(adventure.Validate(Rules, setting!.Resolve()!));
        setting = new GameSetting { World = setting.World, Campaign = setting.Campaign, Adventures = [adventure] };
        var hero = Rules.CreateCharacter(Pregenerated.OfClass("fighter")! with { Purse = Money.Gp(5) });
        var session = GameSession.Create("g", "G", Rules, hero, Language.English, 1, adventure: adventure, setting: setting);
        var gm = new QueueGm(
            """{ "narration": "An old huntress waves.", "actions": [ { "type": "create_npc", "name": "Old Wenna", "description": "An old huntress.", "attitude": "indifferent" } ] }""",
            Buy("Torch", 2, "Old Wenna"), Nothing);
        var engine = new GameEngine(session, Rules, gm);

        await engine.PlayAsync("Who is by the fire?");
        await engine.PlayAsync("I buy two torches from Wenna.");

        var prompt = gm.Requests[^1].Messages[0].Content;
        Assert.Contains("Torch (1 CP)", prompt);
        Assert.Contains("Meal (Modest) (1 SP per person)", prompt);
        Assert.Contains("cider (2 CP)", prompt);
        Assert.Empty(engine.Session.Log.OfType<ActionRejected>());
        Assert.Equal(new Money(498), Hero(engine).Sheet.Purse);
    }

    [Fact]
    public void AnAdventuresShop_IsValidated()
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, _) = library.Setup(null, null, "willowford-shrine");

        var errors = WennaSells("inn-stay-palatial").Validate(Rules, setting!.Resolve()!);

        Assert.Contains(errors, e => e.Contains("willowford-shrine: NPC \"wenna\": unknown service \"inn-stay-palatial\"", StringComparison.Ordinal));
    }

    [Fact]
    public void AShopWithAnUnknownService_IsRefusedAtLoad()
    {
        var shop = new SettingShop([], Offers: ["inn-stay-modest", "spell:fireball", "Meal (Modest)"]);

        var errors = shop.Errors(Rules, "w/npc").ToList();

        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.Contains("unknown service \"spell:fireball\""));
        Assert.Contains(errors, e => e.Contains("by its id \"meal-modest\""));
    }

    [Fact]
    public void AShopWithAnUnknownItem_IsRefusedAtLoad()
    {
        var shop = new SettingShop([new SettingStock("longsword"), new SettingStock("no-such-thing"), new SettingStock("dagger", 0)]);

        var errors = shop.Errors(Rules, "w/npc").ToList();

        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.Contains("unknown shop item \"no-such-thing\""));
    }
}
