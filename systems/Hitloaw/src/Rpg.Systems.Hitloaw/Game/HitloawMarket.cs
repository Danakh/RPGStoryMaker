using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Game;

/// <summary>Auctions through a broker (RULES.md, 8.3): the GM's action.</summary>
public sealed partial class HitloawGameRules
{
    public const string AuctionItem = "auction_item";

    private static GmActionDefinition AuctionAction(Language l) => new(AuctionItem,
        new("Vente aux enchères, par un courtier (5 d'argent par ordre) : surtout les cartes de monstre, les amulettes, ce qu'aucune boutique ne prend. Le moteur tire le prix, de 60 % à 150 % de la valeur.",
            "Sale at auction, through a broker (5 silver per order): monster cards above all, charms, what no shop takes. The engine draws the price, from 60% to 150% of the value."),
        [
            new("item", GmSchema.String(), new("L'objet mis en vente", "The item put up for sale")),
            new("quantity", GmSchema.Integer(1, 99), new("Combien, en un seul lot", "How many, in a single lot"), true),
        ], CompanionsMayAct: true);
}

public sealed partial class HitloawCharacter
{
    /// <summary>What a broker asks per order, in copper.</summary>
    public const int BrokerFee = 5 * Terms.CopperPerSilver;

    /// <summary>No fee, and a fifth more, for a party with a Wealthy Merchant (Renown).</summary>
    private bool Renowned => Group?.Renowned ?? Stats.Has("renown");

    private int AuctionFee => Renowned ? 0 : BrokerFee;

    private LocalizedText? CannotAuction(GmAction action)
    {
        if (Sheet.Find(action.GetText("item")) is not { } item)
            return new($"Objet inconnu : « {action.GetText("item")} ».", $"Unknown item: \"{action.GetText("item")}\".");
        int quantity = action.GetInt("quantity") ?? 1;
        if (Sheet.Count(item.Id) < quantity)
            return Lacks(item, quantity);
        if (CannotSell(item.Id, quantity) is { } bonus)
            return bonus;
        if (item.Price <= 0)
            return LocalizedText.Create(l => l.Pick($"Aucun courtier ne sait estimer {item.Name[l]} : seul un grand acheteur, que le récit amène, en donnerait un prix.", $"No broker knows how to value {item.Name[l]}: only a great buyer, whom the story brings, would put a price on it."));
        return CannotPay(AuctionFee);
    }

    /// <summary>The lot goes for (1d10 + 5) tenths of its value, the broker's fee taken first; selling is a deed.</summary>
    private GmRollResolution Auction(GmAction action, IRandomSource random)
    {
        var item = Sheet.Find(action.GetText("item"))!;
        int quantity = action.GetInt("quantity") ?? 1, die = random.NextInt(1, 10);
        long price = Trade.WithBonus(item.Price * quantity * (die + 5) / 10, Renowned ? HitloawParty.RenownPercent : 0), fee = AuctionFee;
        Sheet = (Sheet.Remove(item.Id, quantity) with { Money = Sheet.Money - fee + price }).With(Deeds.Sale);
        var text = LocalizedText.Create(l => l.Pick(
            $"Aux enchères, {item.Name[l]} × {quantity} part pour {Terms.Money(price)[l]} (d10 {die} : {(die + 5) * 10} % de la valeur{(Renowned ? ", un cinquième de plus pour le Renom" : "")}) ; {(fee == 0 ? "aucun courtier n'ose prendre de frais" : $"le courtier a pris {Terms.Money(fee)[l]}")}.",
            $"At auction, {item.Name[l]} × {quantity} goes for {Terms.Money(price)[l]} (d10 {die}: {(die + 5) * 10}% of the value{(Renowned ? ", a fifth more for Renown" : "")}); {(fee == 0 ? "no broker dares take a fee" : $"the broker took {Terms.Money(fee)[l]}")}."));
        return new GmRollResolution(text, text, null);
    }
}
