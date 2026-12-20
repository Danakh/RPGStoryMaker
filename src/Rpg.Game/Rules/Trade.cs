using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// What a rule system says of trade (<see cref="IGameRules.Trade"/>): the price of an item of its catalog and the actions by
/// which a member pays, is paid, gets or gives up items. Prices belong to the system, shops to the world
/// (<see cref="World.NpcShop"/>); the engine's buy_item and sell_item actions (<c>GameEngine.Trade.cs</c>) put them together.
/// </summary>
public interface ITradeRules
{
    /// <summary>The catalog item named (its id, or its name in either language); null when the catalog has no such item.</summary>
    TradeItem? FindItem(string nameOrId);

    /// <summary>An amount in the system's smallest coin, in words ("15 GP", « 15 po »).</summary>
    LocalizedText DescribeMoney(long amount);

    /// <summary>The system action by which a member pays <paramref name="amount"/> (<paramref name="gain"/> false) or receives it.</summary>
    GmAction MoneyAction(long amount, bool gain);

    /// <summary>The system action by which a member gets <paramref name="quantity"/> of <paramref name="item"/> (<paramref name="gain"/>) or gives them up.</summary>
    GmAction ItemAction(TradeItem item, int quantity, bool gain);

    /// <summary>
    /// The catalog item one of the system's actions gives a member (its item action with a gain), null for any other action:
    /// lets the engine spot a purchase made by hand (<c>GameEngine.HandPurchase</c>).
    /// </summary>
    TradeItem? ItemGained(GmAction action) => null;

    /// <summary>Whether one of the system's actions takes money from a member (its money action without a gain).</summary>
    bool PaysMoney(GmAction action) => false;
}

/// <param name="Id">The item's id in the system's catalog.</param>
/// <param name="Price">The list price of one, in the system's smallest coin (0: priceless, never sold).</param>
public sealed record TradeItem(string Id, LocalizedText Name, long Price);

/// <summary>The game's rules of trade, the same in every system (prices are the system's).</summary>
public static class Trade
{
    /// <summary>What a merchant pays for an item, in hundredths of its price: the SRD's "half the cost" of selling equipment.</summary>
    public const int SalePercent = 50;

    /// <summary>
    /// How many hundredths a successful haggle moves the price (the game's rule: the SRD gives none): a tenth off when
    /// buying, a tenth more when selling.
    /// </summary>
    public const int HagglePercent = 10;

    /// <summary>The price of <paramref name="quantity"/> items bought, haggled or not.</summary>
    public static long BuyingPrice(TradeItem item, int quantity, bool haggled) =>
        Percent(item.Price * quantity, haggled ? 100 - HagglePercent : 100);

    /// <summary>What a merchant pays for <paramref name="quantity"/> items sold, haggled or not.</summary>
    public static long SellingPrice(TradeItem item, int quantity, bool haggled) =>
        Percent(item.Price * quantity, haggled ? SalePercent + HagglePercent : SalePercent);

    /// <summary>Rounded to the nearest coin, never below one coin for something that has a price.</summary>
    private static long Percent(long amount, int percent) => amount <= 0 ? 0 : Math.Max(1, (amount * percent + 50) / 100);
}
