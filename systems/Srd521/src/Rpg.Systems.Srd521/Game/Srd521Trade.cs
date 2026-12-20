using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Trade in the SRD: an item's price is its catalog "Cost" (magic items: the rarity's value, halved for a consumable), counted
/// in copper pieces; money moves through take_money and give_money, items through give_item and take_item, so that every
/// rule of the sheet (ammunition by the piece, purse) applies to a purchase as to any other gain.
/// </summary>
internal sealed class Srd521Trade(RulesCatalog catalog) : ITradeRules
{
    public TradeItem? FindItem(string nameOrId) =>
        Consumables.FindInCatalog(catalog, nameOrId) is { } item ? new TradeItem(item.Id, item.Name, item.Price.CopperPieces) : null;

    public LocalizedText DescribeMoney(long amount) => LocalizedText.Create(new Money(amount).Format);

    /// <summary>take_money or give_money in the largest coin that counts the amount exactly (gold, silver, then copper).</summary>
    public GmAction MoneyAction(long amount, bool gain)
    {
        var (value, unit) = amount % 100 == 0 ? (amount / 100, "gp") : amount % 10 == 0 ? (amount / 10, "sp") : (amount, "cp");
        return GmAction.Create(gain ? Srd521GameRules.GiveMoney : Srd521GameRules.TakeMoney, new { amount = value, currency = unit });
    }

    public GmAction ItemAction(TradeItem item, int quantity, bool gain) =>
        GmAction.Create(gain ? Srd521GameRules.GiveItem : Srd521GameRules.TakeItem, new { item = item.Id, quantity });

    public TradeItem? ItemGained(GmAction action) =>
        action.Type == Srd521GameRules.GiveItem && action.GetText("item") is { } item ? FindItem(item) : null;

    public bool PaysMoney(GmAction action) => action.Type == Srd521GameRules.TakeMoney;
}
