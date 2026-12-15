using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// Trade: the GM's buy_item and sell_item, offered when the rule system has prices (<see cref="IGameRules.Trade"/>). The
/// engine checks the merchant (here, alive, not hostile), the item (in the system's catalog, in their stock when they keep a
/// shop), the price (the system's list price; half of it when selling; a tenth better after a successful haggling check of
/// the scene) and the hero's purse, then applies the system's own money and item actions and lowers the shop's stock.
/// </summary>
public sealed partial class GameEngine
{
    public const string BuyItemAction = "buy_item";
    public const string SellItemAction = "sell_item";

    /// <summary>Whether <paramref name="type"/> is one of the trade actions.</summary>
    private static bool IsTradeAction(string type) => type is BuyItemAction or SellItemAction;

    private static string HaggledYes(Language l) => l.Pick("oui (test de marchandage réussi)", "yes (haggling check succeeded)");

    private static string HaggledNo(Language l) => l.Pick("non", "no");

    private IEnumerable<GmActionDefinition> TradeActions()
    {
        if (_rules.Trade is null)
            yield break;
        var haggled = new GmActionParameter("haggled", GmSchema.Enum([HaggledNo(Language), HaggledYes(Language)]),
            new("« oui » seulement après un test de marchandage réussi dans la scène (Persuasion, Tromperie, Intimidation…) : un dixième de mieux sur le prix",
                "\"yes\" only after a successful haggling check in the scene (Persuasion, Deception, Intimidation…): a tenth better on the price"));
        yield return new GmActionDefinition(BuyItemAction,
            new("Le personnage achète un objet à un PNJ présent : le moteur prend le prix du catalogue dans sa bourse et lui donne l'objet (n'ajoute ni take_money ni give_item).",
                "The character buys an item from an NPC who is here: the engine takes the catalog price from their purse and gives them the item (add neither take_money nor give_item)."),
            [
                new("item", GmSchema.String(), new("nom exact de l'objet", "exact item name")),
                new("quantity", GmSchema.Integer(1, 100), new("quantité", "quantity")),
                new("merchant", GmSchema.String(), new("nom exact du PNJ qui vend", "exact name of the NPC selling")),
                haggled,
            ]);
        yield return new GmActionDefinition(SellItemAction,
            new("Le personnage vend un objet qu'il possède à un PNJ présent : le moteur lui retire l'objet et lui donne la moitié du prix du catalogue (n'ajoute ni take_item ni give_money).",
                "The character sells an item they own to an NPC who is here: the engine takes the item and gives them half the catalog price (add neither take_item nor give_money)."),
            [
                new("item", GmSchema.String(), new("nom exact de l'objet possédé", "exact name of the owned item")),
                new("quantity", GmSchema.Integer(1, 100), new("quantité", "quantity")),
                new("merchant", GmSchema.String(), new("nom exact du PNJ qui achète", "exact name of the NPC buying")),
                haggled,
            ]);
    }

    /// <summary>What a trade action asks, checked; <see cref="TradeDeal.Error"/> says why it cannot be done.</summary>
    private sealed record TradeDeal(LocalizedText? Error, Npc? Merchant = null, TradeItem? Item = null, int Quantity = 0, long Price = 0, bool Haggled = false,
        ShopStock? Stock = null);

    /// <param name="world">The world as the answer's earlier actions left it (validation), else the game's.</param>
    private TradeDeal Deal(GmAction action, WorldState? world = null)
    {
        var trade = _rules.Trade!;
        world ??= Session.World;
        bool buying = action.Type == BuyItemAction;
        if (action.GetText("merchant") is not { } name)
            return new(new("« merchant » manque", "\"merchant\" is missing"));
        if (world.FindNpc(name) is not { } merchant)
            return new(LocalizedText.Create(l => l.Pick($"PNJ inconnu : « {name} ».", $"Unknown NPC: \"{name}\".")));
        if (merchant.Status != NpcStatus.Alive || merchant.Companion)
            return new(LocalizedText.Create(l => l.Pick($"{merchant.Name} ne peut pas faire de commerce.", $"{merchant.Name} cannot trade.")));
        if (!merchant.Following && merchant.LocationId != world.CurrentLocationId && !InCurrentScene(merchant))
            return new(LocalizedText.Create(l => l.Pick($"{merchant.Name} n'est pas avec le personnage.", $"{merchant.Name} is not with the character.")));
        if (merchant.Attitude == NpcAttitude.Hostile)
            return new(LocalizedText.Create(l => l.Pick($"{merchant.Name} est hostile : pas de commerce.", $"{merchant.Name} is hostile: no trade.")));
        if (action.GetText("item") is not { } itemName)
            return new(new("« item » manque", "\"item\" is missing"));
        if (action.GetInt("quantity") is not (>= 1 and var quantity))
            return new(new("« quantity » doit valoir 1 ou plus.", "\"quantity\" must be 1 or more."));
        if (trade.FindItem(itemName) is not { } item)
            return new(LocalizedText.Create(l => l.Pick(
                $"« {itemName} » n'est pas un objet du catalogue : pour un objet de l'histoire, give_item ou take_item avec take_money ou give_money.",
                $"\"{itemName}\" is not an item of the catalog: for a story item, give_item or take_item with take_money or give_money.")));
        if (item.Price <= 0)
            return new(LocalizedText.Create(l => l.Pick($"{item.Name[l]} n'a pas de prix : il ne se vend ni ne s'achète.", $"{item.Name[l]} has no price: it is neither sold nor bought.")));
        ShopStock? stock = null;
        if (buying && merchant.Shop is { } shop)
        {
            stock = shop.Stock.FirstOrDefault(s => trade.FindItem(s.Item)?.Id == item.Id);
            if (stock is null || stock.Quantity is 0)
                return new(LocalizedText.Create(l => l.Pick(
                    $"{merchant.Name} ne vend pas {item.Name[l]}. Il vend : {StockList(shop, l)}.",
                    $"{merchant.Name} does not sell {item.Name[l]}. They sell: {StockList(shop, l)}.")));
            if (stock.Quantity < quantity)
                return new(LocalizedText.Create(l => l.Pick($"{merchant.Name} n'a que {stock.Quantity} {item.Name[l]}.", $"{merchant.Name} only has {stock.Quantity} {item.Name[l]}.")));
        }
        bool haggled = action.GetText("haggled") is { } said && WorldState.SameName(said, HaggledYes(Language));
        if (haggled && !HaggledInScene())
            return new(LocalizedText.Create(l => l.Pick(
                "« haggled » vaut « oui » sans test de marchandage réussi dans la scène : demande d'abord le test (request_check), ou mets « non ».",
                "\"haggled\" is \"yes\" with no successful haggling check in the scene: ask for the check first (request_check), or set \"no\".")));
        long price = buying ? Rpg.Game.Rules.Trade.BuyingPrice(item, quantity, haggled) : Rpg.Game.Rules.Trade.SellingPrice(item, quantity, haggled);
        var check = buying ? trade.MoneyAction(price, gain: false) : trade.ItemAction(item, quantity, gain: false);
        if (Character.Validate(check) is { } cannot)
            return new(LocalizedText.Create(l => l.Pick(
                $"{(buying ? $"{item.Name[l]} ×{quantity} coûte {trade.DescribeMoney(price)[l]}" : $"vendre {item.Name[l]} ×{quantity}")} : {cannot[l]}",
                $"{(buying ? $"{item.Name[l]} ×{quantity} costs {trade.DescribeMoney(price)[l]}" : $"selling {item.Name[l]} ×{quantity}")}: {cannot[l]}")));
        return new(null, merchant, item, quantity, price, haggled, stock);
    }

    /// <summary>Whether a check rolled in the current scene succeeded (a haggle the GM asked for).</summary>
    private bool HaggledInScene()
    {
        for (int i = Session.Log.Count - 1; i >= 0; i--)
            switch (Session.Log[i])
            {
                case SceneEnded or ChapterEnded or AdventureSceneStarted:
                    return false;
                case RollResolved { Success: true }:
                    return true;
            }
        return false;
    }

    private static string StockList(NpcShop shop, Language l) =>
        shop.Stock.Where(s => s.Quantity is null or > 0).Select(s => s.Label ?? s.Item).DefaultIfEmpty(l.Pick("plus rien", "nothing left")).Aggregate((a, b) => $"{a}, {b}");

    private LocalizedText? ValidateTrade(GmAction action, WorldState world) => Deal(action, world).Error;

    private GmActionResult ApplyTrade(GmAction action)
    {
        var deal = Deal(action);
        if (deal.Error is { } error)
            return new GmActionRejected(error);
        var trade = _rules.Trade!;
        bool buying = action.Type == BuyItemAction;
        var item = deal.Item!;
        var money = Character.Apply(trade.MoneyAction(deal.Price, gain: !buying));
        var goods = Character.Apply(trade.ItemAction(item, deal.Quantity, gain: buying));
        if (deal.Stock is { Quantity: { } left } stock)
            stock.Quantity = left - deal.Quantity;
        var paid = trade.DescribeMoney(deal.Price);
        var haggle = deal.Haggled ? new LocalizedText(" (marchandé)", " (haggled)") : LocalizedText.Empty;
        var note = LocalizedText.Create(l => (buying
            ? l.Pick($"Achat à {deal.Merchant!.Name} : {item.Name[l]} ×{deal.Quantity} pour {paid[l]}", $"Bought from {deal.Merchant!.Name}: {item.Name[l]} ×{deal.Quantity} for {paid[l]}")
            : l.Pick($"Vente à {deal.Merchant!.Name} : {item.Name[l]} ×{deal.Quantity} pour {paid[l]}", $"Sold to {deal.Merchant!.Name}: {item.Name[l]} ×{deal.Quantity} for {paid[l]}"))
            + haggle[l] + (money is GmActionApplied m && m.Note != LocalizedText.Empty ? $" — {m.Note[l]}" : "") + ".");
        return new GmActionApplied(note)
        {
            ItemsGained = buying && goods is GmActionApplied { ItemsGained: { } gained } ? gained : [],
        };
    }

    /// <summary>
    /// Fills in each merchant's stock labels (item and price in the game's language) and gives the content's shop to a world
    /// NPC of an older game that has none yet.
    /// </summary>
    private void PriceShops()
    {
        if (_rules.Trade is not { } trade)
            return;
        var setting = Session.World.Npcs.Any(n => n.Shop is null && n.SourceId is not null) ? Session.Setting?.Resolve() : null;
        foreach (var npc in Session.World.Npcs)
        {
            if (npc.Shop is null && npc.SourceId is { } source && setting?.FindNpc(source) is { Shop: { } written })
                npc.Shop = NpcShop.From(written, Language);
            foreach (var stock in npc.Shop?.Stock ?? [])
                if (stock.Label is null && trade.FindItem(stock.Item) is { } item)
                    stock.Label = $"{item.Name[Language]} ({trade.DescribeMoney(item.Price)[Language]})";
        }
    }

    /// <summary>The merchants the character can trade with now: alive, not hostile, here or with them, keeping a shop.</summary>
    public IReadOnlyList<Npc> MerchantsHere() =>
        [.. Session.World.Npcs.Where(n => n.Shop is not null && n.Met && n.Status == NpcStatus.Alive && !n.Companion && n.Attitude != NpcAttitude.Hostile
            && (n.Following || n.LocationId == Session.World.CurrentLocationId || InCurrentScene(n)))];
}
