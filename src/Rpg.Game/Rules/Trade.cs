using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// What a rule system says of trade (<see cref="IGameRules.Trade"/>): the price of an item of its catalog and the actions by
/// which a member pays, is paid, gets or gives up items. Prices belong to the system, shops to the world
/// (<see cref="World.NpcShop"/>); the engine's buy_item and sell_item actions (<see cref="Engine.TradeFamily"/>) put them together.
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
    /// lets the engine spot a purchase made by hand (<see cref="Engine.TradeFamily.HandPurchase"/>).
    /// </summary>
    TradeItem? ItemGained(GmAction action) => null;

    /// <summary>Whether one of the system's actions takes money from a member (its money action without a gain).</summary>
    bool PaysMoney(GmAction action) => false;

    /// <summary>What one of the system's actions gives a member in money, in the smallest coin; null for any other action.</summary>
    long? MoneyGained(GmAction action) => null;

    /// <summary>The system action by which a member is paid <paramref name="amount"/> for something else than a sale (a quest's reward).</summary>
    GmAction Payment(long amount) => MoneyAction(amount, gain: true);

    /// <summary>
    /// The service named (its id, or its name in either language) among those the system prices (an inn's night, a meal, a
    /// spell cast for pay); null when it has no such service. Content lists a merchant's services by id (<see cref="Settings.SettingShop.Offers"/>).
    /// </summary>
    TradeService? FindService(string nameOrId) => null;

    /// <summary>
    /// What <paramref name="service"/> does, as the system's own action (a long rest, healing, a condition ended), with
    /// <paramref name="detail"/> the GM's choice when the service asks for one (<see cref="TradeService.Detail"/>: the condition
    /// a spell ends); null action and null error: the service changes nothing the rules keep (a meal). The engine applies it
    /// to the target member (<see cref="TradeService.PerMember"/> false) or to the hero, for the whole party.
    /// </summary>
    TradeServiceEffect ServiceEffect(TradeService service, string? detail) => new(null, null);
}

/// <param name="Id">The service's id in the rule system ("inn-stay-modest", "spell:cure-wounds").</param>
/// <param name="Price">Its price in the system's smallest coin: per living member when <paramref name="PerMember"/>, else once.</param>
/// <param name="PerMember">
/// Bought for the whole party, each living member paying their share (a night at the inn, a meal): its effect goes to the hero,
/// whose rules take the party along. False: bought for one member, who gets the effect (a spell cast on them).
/// </param>
/// <param name="Detail">What the GM must choose for it (the condition a spell ends), for the action's "detail"; null: nothing.</param>
/// <param name="Per">
/// The unit <paramref name="Price"/> is counted in ("per day", "per mile": a hireling's wage, a messenger): the action's
/// "detail" is then the number of units bought (1 to <see cref="Trade.MaxUnits"/>), which <paramref name="Detail"/> names.
/// Null: bought once.
/// </param>
public sealed record TradeService(string Id, LocalizedText Name, long Price, bool PerMember, LocalizedText? Detail = null, LocalizedText? Per = null);

/// <param name="Action">The system action that gives the service's effect; null: none.</param>
/// <param name="Error">Why the service cannot be given that way (a detail the service does not take); null: it can.</param>
public sealed record TradeServiceEffect(GmAction? Action, LocalizedText? Error);

/// <param name="Id">The item's id in the system's catalog.</param>
/// <param name="Price">The list price of one, in the system's smallest coin (0: priceless, never sold).</param>
public sealed record TradeItem(string Id, LocalizedText Name, long Price)
{
    /// <summary>What a merchant pays for it, in hundredths of its price, when the system's rules set another share than the usual one.</summary>
    public int SalePercent { get; init; } = Trade.SalePercent;
}

/// <summary>The game's rules of trade, the same in every system (prices are the system's).</summary>
public static class Trade
{
    /// <summary>What a merchant pays for an item, in hundredths of its price: the SRD's "half the cost" of selling equipment.</summary>
    public const int SalePercent = 50;

    /// <summary>
    /// How many hundredths a successful haggle moves the price (the game's rule: the SRD gives none): a tenth off when
    /// buying, a tenth more when selling; up to <see cref="MaxHagglePercent"/> when the GM finds that the character's
    /// reputation with the merchant deserves it. A quest's reward is raised by that much at most.
    /// </summary>
    public const int HagglePercent = 10, MaxHagglePercent = 20;

    /// <summary>Haggling never has a merchant pay more than this share of the price: what was bought haggled is not resold at a profit.</summary>
    private const int MostHaggledSale = 75;

    /// <summary>The price of <paramref name="quantity"/> items bought.</summary>
    /// <param name="haggle">What haggling won, in hundredths of the price (0: nothing).</param>
    public static long BuyingPrice(TradeItem item, int quantity, int haggle = 0) => Percent(item.Price * quantity, 100 - haggle);

    /// <summary>The most units of a service counted by the unit (<see cref="TradeService.Per"/>) bought at once.</summary>
    public const int MaxUnits = 1000;

    /// <summary>
    /// The price of a service bought for <paramref name="members"/> (once when it is not per member), <paramref name="units"/>
    /// times when it is counted by the unit, less what haggling won.
    /// </summary>
    public static long ServicePrice(TradeService service, int members, int haggle = 0, int units = 1) =>
        Percent(service.Price * (service.PerMember ? Math.Max(1, members) : 1) * Math.Max(1, units), 100 - haggle);

    /// <summary>What a merchant pays for <paramref name="quantity"/> items sold.</summary>
    /// <param name="haggle">What haggling won, in hundredths of the list price (0: nothing).</param>
    /// <param name="bonus">What they pay more, in percent of that price (<see cref="IPartyRules.SellingBonusPercent"/>).</param>
    public static long SellingPrice(TradeItem item, int quantity, int haggle = 0, int bonus = 0)
    {
        long list = item.Price * quantity, plain = WithBonus(Percent(list, item.SalePercent), bonus);
        return haggle <= 0 ? plain : Math.Max(plain, Math.Min(WithBonus(Percent(list, item.SalePercent + haggle), bonus), Percent(list, MostHaggledSale)));
    }

    /// <summary>A price raised by <paramref name="bonus"/> percent.</summary>
    public static long WithBonus(long price, int bonus) => bonus == 0 ? price : Percent(price, 100 + bonus);

    /// <summary>Rounded to the nearest coin, never below one coin for something that has a price.</summary>
    private static long Percent(long amount, int percent) => amount <= 0 ? 0 : Math.Max(1, (amount * percent + 50) / 100);
}
