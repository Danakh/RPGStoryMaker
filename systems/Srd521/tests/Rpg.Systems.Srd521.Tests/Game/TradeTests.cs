using Rpg.AI;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>Trade: buy_item and sell_item at the catalog's prices, with the merchants of the content and their stock.</summary>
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
        Assert.Equal(1500, Rpg.Game.Rules.Trade.BuyingPrice(sword, 1, haggled: false));
        Assert.Equal(1350, Rpg.Game.Rules.Trade.BuyingPrice(sword, 1, haggled: true));
        Assert.Equal(750, Rpg.Game.Rules.Trade.SellingPrice(sword, 1, haggled: false));
        Assert.Equal(900, Rpg.Game.Rules.Trade.SellingPrice(sword, 1, haggled: true));
        Assert.Equal("take_money", Rules.Trade.MoneyAction(1350, gain: false).Type);
        Assert.Equal("sp", Rules.Trade.MoneyAction(1350, gain: false).GetString("currency"));
        Assert.Equal(135, Rules.Trade.MoneyAction(1350, gain: false).GetInt("amount"));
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
