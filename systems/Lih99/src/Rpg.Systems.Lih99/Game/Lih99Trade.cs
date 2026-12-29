using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Lih99.Definitions;

namespace Rpg.Systems.Lih99.Game;

/// <summary>Trade in copper (RULES.md, 8.2 to 8.5): the catalog's prices, and the services of 8.4.</summary>
internal sealed class Lih99Trade : ITradeRules
{
    /// <summary>Set on the money of a sale made through the engine (selling is a deed) and on what is sold (a bonus item is refused).</summary>
    public const string SaleMark = "sale";

    private static readonly IReadOnlyList<TradeService> Services =
    [
        new("inn-night", new("Nuit à l'auberge", "Night at an inn"), 260, PerMember: true),
        new("inn-dinner", new("Dîner à l'auberge", "Inn dinner"), 60, PerMember: true),
        new("labyrinth-entry", new("Entrée du labyrinthe", "Labyrinth entry"), 100, PerMember: true),
        new("notice-reading", new("Lecture d'une annonce", "Reading of a notice"), 10, PerMember: false),
        new("adventurer-transport", new("Transport par un Aventurier", "Transport by an Adventurer"), 200, PerMember: true),
    ];

    public TradeItem? FindItem(string nameOrId) => Catalog.Instance.FindItem(nameOrId) is { Price: > 0 } item ? new TradeItem(item.Id, item.Name, item.Price) { SalePercent = item.SalePercent } : null;

    public LocalizedText DescribeMoney(long amount) => Terms.Money(amount);

    public GmAction MoneyAction(long amount, bool gain) => gain
        ? GmAction.Create(Lih99GameRules.GiveMoney, new { amount, currency = "copper", sale = "yes" })
        : GmAction.Create(Lih99GameRules.TakeMoney, new { amount, currency = "copper" });

    public GmAction ItemAction(TradeItem item, int quantity, bool gain) =>
        gain ? GmAction.Create(Lih99GameRules.GiveItem, new { item = item.Id, quantity })
            : GmAction.Create(Lih99GameRules.TakeItem, new { item = item.Id, quantity, sale = "yes" });

    public TradeItem? ItemGained(GmAction action) => action.Type == Lih99GameRules.GiveItem && action.GetText("item") is { } item
        ? FindItem(CountedName.Resolve(item, 1, n => FindItem(n) is not null).Name) : null;

    public bool PaysMoney(GmAction action) => action.Type == Lih99GameRules.TakeMoney;

    public long? MoneyGained(GmAction action) => action.Type == Lih99GameRules.GiveMoney ? Lih99GameRules.ParseMoney(action) : null;

    /// <summary>Not a sale, which is a deed; in the largest coin that counts the amount exactly.</summary>
    public GmAction Payment(long amount)
    {
        var (value, currency) = amount % Terms.CopperPerGold == 0 ? (amount / Terms.CopperPerGold, "gold")
            : amount % Terms.CopperPerSilver == 0 ? (amount / Terms.CopperPerSilver, "silver") : (amount, "copper");
        return GmAction.Create(Lih99GameRules.GiveMoney, new { amount = value, currency });
    }

    public TradeService? FindService(string nameOrId) => Services.FirstOrDefault(s => s.Id == nameOrId || Terms.Same(nameOrId, s.Name));

    public TradeServiceEffect ServiceEffect(TradeService service, string? detail) =>
        new(service.Id == "inn-night" ? GmAction.Create(Lih99GameRules.Rest, new { kind = Lih99GameRules.RestName(RestKind.Night).English }) : null, null);
}
