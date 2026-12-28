using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// Trade: the GM's buy_item, sell_item and buy_service, offered when the rule system has prices (<see cref="IGameRules.Trade"/>)
/// and a merchant is here. The engine checks the merchant (here, alive, not hostile), the item (in the system's catalog, in
/// their stock when they keep a shop) or the service (among their offers), the price (the system's list price; half of it when
/// selling; a tenth better after a successful haggling check of the scene, up to a fifth if the GM says the hero's reputation deserves it) and the hero's purse, then applies the system's own
/// money and item actions and lowers the shop's stock.
/// </summary>
internal sealed class TradeFamily(GameEngine engine) : ActionFamily(engine)
{
    /// <summary>Whether <paramref name="type"/> is one of the trade actions.</summary>
    private static bool IsTradeAction(string type) => type is EngineActions.BuyItem or EngineActions.SellItem or EngineActions.BuyService;

    /// <summary>The value of "haggle_check" when there was no haggling.</summary>
    private static string NoHaggle(Language l) => l.Pick("non", "no");

    public override string Offer => $"{TradeOffered} {ServicesOffered}";

    public override bool Knows(string type) => IsTradeAction(type) && Rules.Trade is not null;

    public override LocalizedText? Validate(GmAction action, WorldState world) =>
        !Catalog.Offers(action.Type) ? NoMerchantHere(action.Type)
        : action.Type == EngineActions.BuyService ? ServiceDealOf(action, world).Error
        : Deal(action, world).Error;

    public override GmActionResult Apply(GmAction action) => action.Type == EngineActions.BuyService ? ApplyService(action) : ApplyTrade(action);

    /// <summary>
    /// Whether buy_item and sell_item are offered to the GM now (decided on 2026-12-16): only while a merchant keeping a shop
    /// with goods (not only services) is here (met or not: the GM may introduce them and trade in the same answer), so that
    /// the GM's catalog stays short elsewhere. Read when the catalog is built (<see cref="ActionCatalog.Refresh"/>).
    /// </summary>
    private bool TradeOffered => Rules.Trade is not null && TradersHere(Session.World).Any(n => n.Shop!.Stock.Count > 0);

    /// <summary>
    /// Whether buy_service is offered to the GM now: while a merchant who sells services (<see cref="NpcShop.Offers"/>) is here,
    /// like <see cref="TradeOffered"/>.
    /// </summary>
    private bool ServicesOffered => Rules.Trade is not null && TradersHere(Session.World).Any(n => n.Shop!.Offers.Count > 0);

    /// <summary>The NPCs keeping a shop the character can trade with now, met or not (the GM may introduce them in the same answer).</summary>
    private IEnumerable<Npc> TradersHere(WorldState world) =>
        world.Npcs.Where(n => KeepsShop(n) && (n.Following || n.LocationId == world.CurrentLocationId || Director.InCurrentScene(n)));

    private static bool KeepsShop(Npc npc) => npc.Shop is not null && npc.Status == NpcStatus.Alive && !npc.Companion && npc.Attitude != NpcAttitude.Hostile;

    public override IEnumerable<GmActionDefinition> Definitions()
    {
        if (!TradeOffered && !ServicesOffered)
            yield break;
        var haggle = new GmActionParameter("haggle_check", GmSchema.String(),
            LocalizedText.Create(l => l.Pick(
                $"le test de marchandage que tu as demandé (request_check : Persuasion, Tromperie, Intimidation…) et qui a réussi dans cette scène, nommé par sa compétence : le prix s'améliore de « haggle_percent » ; sinon « {NoHaggle(l)} »",
                $"the haggling check you asked for (request_check: Persuasion, Deception, Intimidation…) that succeeded in this scene, named by its skill: the price gets \"haggle_percent\" better; otherwise \"{NoHaggle(l)}\"")));
        var percent = new GmActionParameter("haggle_percent", GmSchema.Integer(Trade.HagglePercent, Trade.MaxHagglePercent), new(
            $"de combien le marchandage réussi améliore le prix, en % : {Trade.HagglePercent} d'ordinaire ; plus, jusqu'à {Trade.MaxHagglePercent}, seulement si la réputation du personnage auprès de ce marchand le mérite (service rendu, hauts faits connus ici, faction qui l'apprécie)",
            $"how much the successful haggling improves the price, in %: {Trade.HagglePercent} usually; more, up to {Trade.MaxHagglePercent}, only if the character's reputation with this merchant deserves it (a favor done, deeds known here, a faction that thinks well of them)"));
        if (TradeOffered)
            foreach (var definition in ItemActions(haggle, percent))
                yield return definition;
        if (!ServicesOffered)
            yield break;
        yield return new GmActionDefinition(EngineActions.BuyService,
            new("Le personnage paie un service de la liste d'un PNJ présent (nuit à l'auberge, repas, sort lancé contre paiement) : le moteur prend le prix (une seule action pour tout le groupe : un prix « par personne » est compté pour chaque membre) et applique l'effet — la nuit à l'auberge est le repos long du groupe (« rest » : aucun), le sort soigne ou met fin à l'état (n'ajoute ni take_money, ni rest, ni heal, ni end_condition).",
                "The character pays for a service of the list of an NPC who is here (a night at the inn, a meal, a spell cast for pay): the engine takes the price (one action for the whole party: a price \"per person\" is counted for every member) and applies the effect — the night at the inn is the party's long rest (\"rest\": none), the spell heals or ends the condition (add neither take_money, nor rest, nor heal, nor end_condition)."),
            [
                new("service", GmSchema.String(), new("nom exact du service", "exact name of the service")),
                new("merchant", GmSchema.String(), new("nom exact du PNJ qui le rend", "exact name of the NPC providing it")),
                new("target", GmSchema.String(), new("qui le reçoit (un sort) : nom exact d'un membre du groupe ; pour l'auberge et les repas, le personnage", "who receives it (a spell): exact name of a member of the party; for the inn and meals, the character")),
                new("detail", GmSchema.String(), new("ce que le service demande de choisir (l'état auquel le sort met fin, le nombre de jours d'un employé), sinon « aucun »", "what the service asks to choose (the condition the spell ends, the number of days of a hireling), otherwise \"none\"")),
                haggle,
                percent,
            ]);
    }

    private static IEnumerable<GmActionDefinition> ItemActions(GmActionParameter haggle, GmActionParameter percent)
    {
        yield return new GmActionDefinition(EngineActions.BuyItem,
            new("Le personnage achète un objet à un PNJ présent : le moteur prend le prix du catalogue dans sa bourse et lui donne l'objet (n'ajoute ni take_money ni give_item). Pour marchander, demande d'abord le test toi-même (avec avantage si quelqu'un aide), puis nomme-le ici.",
                "The character buys an item from an NPC who is here: the engine takes the catalog price from their purse and gives them the item (add neither take_money nor give_item). To haggle, ask for the check yourself first (with advantage if someone helps), then name it here."),
            [
                new("item", GmSchema.String(), new("nom exact de l'objet", "exact item name")),
                new("quantity", GmSchema.Integer(1, 100), new("quantité", "quantity")),
                new("merchant", GmSchema.String(), new("nom exact du PNJ qui vend", "exact name of the NPC selling")),
                haggle,
                percent,
            ]);
        yield return new GmActionDefinition(EngineActions.SellItem,
            new("Le personnage vend un objet qu'il possède à un PNJ présent : le moteur lui retire l'objet et lui donne le prix de reprise, la moitié du prix du catalogue au plus (n'ajoute ni take_item ni give_money).",
                "The character sells an item they own to an NPC who is here: the engine takes the item and gives them the resale price, half the catalog price at most (add neither take_item nor give_money)."),
            [
                new("item", GmSchema.String(), new("nom exact de l'objet possédé", "exact name of the owned item")),
                new("quantity", GmSchema.Integer(1, 100), new("quantité", "quantity")),
                new("merchant", GmSchema.String(), new("nom exact du PNJ qui achète", "exact name of the NPC buying")),
                haggle,
                percent,
            ]);
    }

    /// <summary>What a trade action asks, checked; <see cref="TradeDeal.Error"/> says why it cannot be done.</summary>
    private sealed record TradeDeal(LocalizedText? Error, Npc? Merchant = null, TradeItem? Item = null, int Quantity = 0, long Price = 0, int Haggle = 0,
        ShopStock? Stock = null);

    /// <param name="world">The world as the answer's earlier actions left it (validation), else the game's.</param>
    private TradeDeal Deal(GmAction action, WorldState? world = null)
    {
        var trade = Rules.Trade!;
        world ??= Session.World;
        bool buying = action.Type == EngineActions.BuyItem;
        if (MerchantOf(action, world, out var merchant) is { } notHere)
            return new(notHere);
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
        if (merchant.Shop is { Stock.Count: 0 })
            return new(LocalizedText.Create(l => l.Pick($"{merchant.Name} ne vend ni n'achète d'objets (services : buy_service).", $"{merchant.Name} neither sells nor buys items (services: buy_service).")));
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
        if (HaggleError(action, out int haggle) is { } badHaggle)
            return new(badHaggle);
        long price = buying ? Trade.BuyingPrice(item, quantity, haggle) : Trade.SellingPrice(item, quantity, haggle, PartyRules.SellingBonusPercent);
        var check = buying ? trade.MoneyAction(price, gain: false) : trade.ItemAction(item, quantity, gain: false);
        if (Character.Validate(check) is { } cannot)
            return new(LocalizedText.Create(l => l.Pick(
                $"{(buying ? $"{item.Name[l]} ×{quantity} coûte {trade.DescribeMoney(price)[l]}" : $"vendre {item.Name[l]} ×{quantity}")} : {cannot[l]}",
                $"{(buying ? $"{item.Name[l]} ×{quantity} costs {trade.DescribeMoney(price)[l]}" : $"selling {item.Name[l]} ×{quantity}")}: {cannot[l]}")));
        return new(null, merchant, item, quantity, price, haggle, stock);
    }

    /// <summary>The merchant an action names, checked: here (or following, or in the scene), alive, not a companion nor hostile.</summary>
    private LocalizedText? MerchantOf(GmAction action, WorldState world, out Npc merchant)
    {
        merchant = null!;
        if (action.GetText("merchant") is not { } name)
            return new("« merchant » manque", "\"merchant\" is missing");
        if (world.FindNpc(name) is not { } found)
            return LocalizedText.Create(l => l.Pick($"PNJ inconnu : « {name} ».", $"Unknown NPC: \"{name}\"."));
        merchant = found;
        if (found.Status != NpcStatus.Alive || found.Companion)
            return LocalizedText.Create(l => l.Pick($"{found.Name} ne peut pas faire de commerce.", $"{found.Name} cannot trade."));
        if (!found.Following && found.LocationId != world.CurrentLocationId && !Director.InCurrentScene(found))
            return LocalizedText.Create(l => l.Pick($"{found.Name} n'est pas avec le personnage.", $"{found.Name} is not with the character."));
        if (found.Attitude == NpcAttitude.Hostile)
            return LocalizedText.Create(l => l.Pick($"{found.Name} est hostile : pas de commerce.", $"{found.Name} is hostile: no trade."));
        return null;
    }

    /// <summary>
    /// What haggling won: nothing, or the action's "haggle_percent" (kept between a tenth and a fifth) when its "haggle_check"
    /// names a successful check of the scene; the error when it names another.
    /// </summary>
    private LocalizedText? HaggleError(GmAction action, out int haggle)
    {
        bool haggled = action.GetText("haggle_check") is { } named && !Languages.All.Any(l => WorldState.SameName(named, NoHaggle(l)));
        haggle = haggled ? Math.Clamp(action.GetInt("haggle_percent") ?? Trade.HagglePercent, Trade.HagglePercent, Trade.MaxHagglePercent) : 0;
        if (!haggled || HaggledInScene(action.GetText("haggle_check")!))
            return null;
        var rolled = SuccessfulChecksOfScene();
        return LocalizedText.Create(l => l.Pick(
            $"« haggle_check » nomme « {action.GetText("haggle_check")} », qui n'est pas un test réussi de cette scène ({(rolled.Count == 0 ? "aucun" : string.Join(", ", rolled))}) : demande d'abord le test de marchandage (request_check), ou mets « {NoHaggle(l)} ».",
            $"\"haggle_check\" names \"{action.GetText("haggle_check")}\", which is not a successful check of this scene ({(rolled.Count == 0 ? "none" : string.Join(", ", rolled))}): ask for the haggling check first (request_check), or set \"{NoHaggle(l)}\".")
            );
    }

    /// <summary>
    /// The successful rolls of the current scene, latest first, with what they rolled (the texts of the action that asked for
    /// them: a skill, an ability). Rolls logged before 2026-12-20 carry no action and are left out.
    /// </summary>
    private IEnumerable<IReadOnlyList<string>> SuccessfulRollsOfScene() => Session.Log.SinceScene().OfType<RollResolved>().Reverse()
        .Where(r => r.Success == true).Select(r => r.Action).OfType<GmAction>().Select(ActionTexts);

    private static IReadOnlyList<string> ActionTexts(GmAction action) => action.Arguments.ValueKind != JsonValueKind.Object ? []
        : [.. action.Arguments.EnumerateObject().Where(p => p.Name != GmAction.ActorParameter && p.Value.ValueKind == JsonValueKind.String)
            .Select(p => p.Value.GetString()!).Where(t => t.Length > 0)];

    /// <summary>Whether <paramref name="named"/> names a successful roll of the scene: the haggle the GM asked for and names.</summary>
    private bool HaggledInScene(string named)
    {
        var key = TextKeys.Normalize(named);
        return key.Length > 0 && SuccessfulRollsOfScene().Any(texts => texts.Any(t => TextKeys.Normalize(t) is { Length: > 0 } text && (text.Contains(key) || text.Length >= 5 && key.Contains(text))));
    }

    /// <summary>What the successful rolls of the scene rolled, for the GM's correction.</summary>
    private IReadOnlyList<string> SuccessfulChecksOfScene() =>
        [.. SuccessfulRollsOfScene().Select(texts => texts.FirstOrDefault()).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];

    private static string StockList(NpcShop shop, Language l) =>
        shop.Stock.Where(s => s.Quantity is null or > 0).Select(s => s.Label ?? s.Item).DefaultIfEmpty(l.Pick("plus rien", "nothing left")).Aggregate((a, b) => $"{a}, {b}");

    /// <summary>
    /// What a buy_service asks, checked; <see cref="ServiceDeal.Error"/> says why it cannot be done. <see cref="ServiceDeal.Effect"/>
    /// is the system's action giving the service, already naming its target (<see cref="GmAction.ActorParameter"/>).
    /// </summary>
    private sealed record ServiceDeal(LocalizedText? Error, Npc? Merchant = null, TradeService? Service = null, long Price = 0, int Haggle = 0,
        GmAction? Effect = null, PartyMember? Target = null, int Units = 1);

    private ServiceDeal ServiceDealOf(GmAction action, WorldState? world = null)
    {
        var trade = Rules.Trade!;
        world ??= Session.World;
        if (MerchantOf(action, world, out var merchant) is { } notHere)
            return new(notHere);
        if (action.GetText("service") is not { } named)
            return new(new("« service » manque", "\"service\" is missing"));
        var offers = merchant.Shop?.Offers ?? [];
        var service = trade.FindService(named);
        if (service is null || !offers.Any(o => trade.FindService(o.Service)?.Id == service.Id))
            return new(LocalizedText.Create(l => l.Pick(
                $"{merchant.Name} n'offre pas « {named} ». Services : {ServiceList(merchant.Shop, l)}.",
                $"{merchant.Name} does not offer \"{named}\". Services: {ServiceList(merchant.Shop, l)}.")));
        var living = Party.Living.ToList();
        var target = Party.Hero;
        if (!service.PerMember)
        {
            var name = action.GetText("target");
            if ((name is null || Party.IsGroup(name) ? Party.Hero : Party.Find(name)) is not { } found)
                return new(LocalizedText.Create(l => l.Pick(
                    $"« target » : « {name} » n'est pas un membre du groupe ({string.Join(", ", Party.Members.Select(m => m.Name))}).",
                    $"\"target\": \"{name}\" is not a member of the party ({string.Join(", ", Party.Members.Select(m => m.Name))}).")));
            target = found;
        }
        var detail = action.GetText("detail") is { } chosen && !Languages.All.Any(l => WorldState.SameName(chosen, NoDetail(l))) ? chosen : null;
        int units = 1;
        if (service.Per is not null && !int.TryParse(detail?.Trim(), out units) || units is < 1 or > Trade.MaxUnits)
            return new(LocalizedText.Create(l => l.Pick(
                $"{service.Name[l]} : « detail » doit être {service.Detail?[l] ?? "le nombre"}, de 1 à {Trade.MaxUnits} (pas « {detail} »).",
                $"{service.Name[l]}: \"detail\" must be {service.Detail?[l] ?? "the number"}, from 1 to {Trade.MaxUnits} (not \"{detail}\").")));
        var effect = trade.ServiceEffect(service, detail);
        if (effect.Error is { } wrong)
            return new(LocalizedText.Create(l => $"{service.Name[l]} : {wrong[l]}"));
        if (HaggleError(action, out int haggle) is { } badHaggle)
            return new(badHaggle);
        long price = Trade.ServicePrice(service, living.Count, haggle, units);
        if (Character.Validate(trade.MoneyAction(price, gain: false)) is { } cannotPay)
            return new(LocalizedText.Create(l => l.Pick(
                $"{service.Name[l]}{(service.PerMember && living.Count > 1 ? $" ×{living.Count}" : "")} coûte {trade.DescribeMoney(price)[l]} : {cannotPay[l]}",
                $"{service.Name[l]}{(service.PerMember && living.Count > 1 ? $" ×{living.Count}" : "")} costs {trade.DescribeMoney(price)[l]}: {cannotPay[l]}")));
        var given = effect.Action is { } system && !target.IsHero ? WithActor(system, target.Name) : effect.Action;
        if (given is not null && target.Character.Validate(given) is { } useless)
            return new(LocalizedText.Create(l => $"{service.Name[l]} : {useless[l]}"));
        return new(null, merchant, service, price, haggle, given, target, units);
    }

    /// <summary>The value of "detail" when the service asks for nothing.</summary>
    private static string NoDetail(Language l) => l.Pick("aucun", "none");

    /// <summary><paramref name="action"/> done by (or, for a care, on) the member <paramref name="name"/>.</summary>
    private static GmAction WithActor(GmAction action, string name)
    {
        var node = JsonNode.Parse(action.Arguments.GetRawText())!.AsObject();
        node[GmAction.ActorParameter] = name;
        return new GmAction(action.Type, JsonSerializer.SerializeToElement(node));
    }

    private static string ServiceList(NpcShop? shop, Language l) =>
        (shop?.Offers ?? []).Select(o => o.Label ?? o.Service).DefaultIfEmpty(l.Pick("aucun", "none")).Aggregate((a, b) => $"{a}, {b}");

    /// <summary>A trade action while no merchant keeping a shop is here (<see cref="TradeOffered"/>): not in the catalog.</summary>
    private static LocalizedText NoMerchantHere(string type) => LocalizedText.Create(l => l.Pick(
        $"{type} : aucun marchand tenant boutique n'est ici. Pour un échange de l'histoire, give_item ou take_item avec take_money ou give_money.",
        $"{type}: no merchant keeping a shop is here. For a story exchange, give_item or take_item with take_money or give_money."));

    /// <summary>The usual tenth goes without saying; more is told, the player sees what their reputation is worth.</summary>
    private static LocalizedText HaggleNote(int haggle) => haggle switch
    {
        0 => LocalizedText.Empty,
        Trade.HagglePercent => new(" (marchandé)", " (haggled)"),
        _ => new($" (marchandé : {haggle} %)", $" (haggled: {haggle}%)"),
    };

    private GmActionResult ApplyTrade(GmAction action)
    {
        var deal = Deal(action, Session.World);
        if (deal.Error is { } error)
            return new GmActionRejected(error);
        var trade = Rules.Trade!;
        bool buying = action.Type == EngineActions.BuyItem;
        var item = deal.Item!;
        var money = Character.Apply(trade.MoneyAction(deal.Price, gain: !buying));
        var goods = Character.Apply(trade.ItemAction(item, deal.Quantity, gain: buying));
        if (deal.Stock is { Quantity: { } left } stock)
            stock.Quantity = left - deal.Quantity;
        var paid = trade.DescribeMoney(deal.Price);
        var haggle = HaggleNote(deal.Haggle);
        var note = LocalizedText.Create(l => (buying
            ? l.Pick($"Achat à {deal.Merchant!.Name} : {item.Name[l]} ×{deal.Quantity} pour {paid[l]}", $"Bought from {deal.Merchant!.Name}: {item.Name[l]} ×{deal.Quantity} for {paid[l]}")
            : l.Pick($"Vente à {deal.Merchant!.Name} : {item.Name[l]} ×{deal.Quantity} pour {paid[l]}", $"Sold to {deal.Merchant!.Name}: {item.Name[l]} ×{deal.Quantity} for {paid[l]}"))
            + haggle[l] + (money is GmActionApplied m && m.Note != LocalizedText.Empty ? $" — {m.Note[l]}" : "") + ".");
        return new GmActionApplied(note)
        {
            ItemsGained = buying && goods is GmActionApplied { ItemsGained: { } gained } ? gained : [],
        };
    }

    private GmActionResult ApplyService(GmAction action)
    {
        var deal = ServiceDealOf(action);
        if (deal.Error is { } error)
            return new GmActionRejected(error);
        var trade = Rules.Trade!;
        var money = Character.Apply(trade.MoneyAction(deal.Price, gain: false));
        var service = deal.Service!;
        int members = Party.Living.Count();
        var paid = trade.DescribeMoney(deal.Price);
        var haggle = HaggleNote(deal.Haggle);
        var count = service.PerMember && members > 1 ? $" ×{members}" : "";
        var units = service.Per is { } per ? LocalizedText.Create(l => $" ({deal.Units} × {trade.DescribeMoney(service.Price)[l]} {per[l]})") : LocalizedText.Empty;
        var forWhom = !service.PerMember && !deal.Target!.IsHero ? deal.Target.Name : null;
        return new GmActionApplied(LocalizedText.Create(l => l.Pick(
                $"Service de {deal.Merchant!.Name} : {service.Name[l]}{count}{units[l]}{(forWhom is null ? "" : $" pour {forWhom}")}, {paid[l]}",
                $"Service from {deal.Merchant!.Name}: {service.Name[l]}{count}{units[l]}{(forWhom is null ? "" : $" for {forWhom}")}, {paid[l]}")
            + haggle[l] + (money is GmActionApplied m && m.Note != LocalizedText.Empty ? $" — {m.Note[l]}" : "") + "."));
    }

    /// <summary>
    /// A service sold per person is bought once for the whole party: the same one asked again in the same answer (one action per
    /// member, the toll of a labyrinth for each of two hunters) is the same purchase, not a second one.
    /// </summary>
    public IReadOnlyList<GmAction> PaidOnce(IReadOnlyList<GmAction> actions)
    {
        if (Rules.Trade is not { } trade)
            return actions;
        var bought = new HashSet<(string Merchant, string Service, string? Detail)>();
        return [.. actions.Where(a => a.Type != EngineActions.BuyService || a.GetText("service") is not { } named || trade.FindService(named) is not { PerMember: true } service
            || bought.Add((TextKeys.Normalize(a.GetText("merchant") ?? ""), service.Id, a.GetText("detail"))))];
    }

    /// <summary>
    /// The effects of the answer's buy_service actions, each right after its purchase, keyed by the effect (reference) with the
    /// purchase: the apply loop gives an effect only once its purchase was paid. Their types are taken by the purchase, so the
    /// system's decision fields of the same type (a night at the inn and "rest") are not applied twice.
    /// </summary>
    public (IReadOnlyList<GmAction> Actions, Dictionary<GmAction, GmAction> PaidBy) WithServiceEffects(IReadOnlyList<GmAction> actions)
    {
        var paidBy = new Dictionary<GmAction, GmAction>(ReferenceEqualityComparer.Instance);
        if (Rules.Trade is null || !actions.Any(a => a.Type == EngineActions.BuyService))
            return (actions, paidBy);
        var expanded = new List<GmAction>();
        // The effect written by the GM too, beside its purchase: the night at the inn slept twice, until 2 pm (3 of 4 bench games).
        var given = actions.Where(a => a.Type == EngineActions.BuyService).Select(a => ServiceDealOf(a))
            .Where(d => d is { Error: null, Service.PerMember: true, Effect: not null }).Select(d => d.Effect!.Type).ToHashSet(StringComparer.Ordinal);
        foreach (var action in actions.Where(a => !given.Contains(a.Type)))
        {
            expanded.Add(action);
            if (action.Type == EngineActions.BuyService && ServiceDealOf(action) is { Error: null, Effect: { } effect })
            {
                expanded.Add(effect);
                paidBy[effect] = action;
            }
        }
        return (expanded, paidBy);
    }

    /// <summary>The types of the effects the answer's services give (a rest), for the decision fields.</summary>
    public IEnumerable<string> ServiceEffectTypes(GmResponse response) =>
        Rules.Trade is null ? [] : response.Actions.Where(a => a.Type == EngineActions.BuyService).Select(a => ServiceDealOf(a).Effect?.Type).OfType<string>();

    /// <summary>
    /// One-shot net (<see cref="GmAnswerRejected.HandPurchase"/>): while a merchant is here (the trade actions offered), an
    /// answer that takes money without a trade action and either gives the character a catalog item with a price (a purchase
    /// made by hand, at the GM's price and past the merchant's stock) or does what a service offered here does (a night at the
    /// inn charged by hand: take_money + the rest). Where services are sold, money taken alone is asked about too, whether the
    /// character was there or arrives with this answer: the GM charged a room at a price of its own, without the rest, then
    /// again the next turn (seen on 2026-12-21). Sent back once; resent unchanged, it is accepted (a story deal).
    /// </summary>
    public string? HandPurchase(GmResponse response)
    {
        if (Rules.Trade is not { } trade || response.Actions.Any(a => IsTradeAction(a.Type)) || !response.Actions.Any(trade.PaysMoney))
            return null;
        var items = Catalog.Offers(EngineActions.BuyItem)
            ? response.Actions.Select(trade.ItemGained).OfType<TradeItem>().Where(i => i.Price > 0).Select(i => i.Name[Language]).Distinct().ToList()
            : [];
        var services = Catalog.Offers(EngineActions.BuyService) ? HandServices(response, trade) : [];
        if (items.Count == 0 && services.Count == 0)
            return PaidWhereServicesAreSold(response, trade);
        if (items.Count > 0)
        {
            var named = string.Join(", ", items);
            return Language.Pick(
                $"Achat fait à la main ({named}) alors qu'un marchand est ici : utilise buy_item (le moteur prend le prix du catalogue, le stock du marchand et le marchandage) au lieu de donner l'objet et de prendre l'argent. S'il ne s'agit pas d'un achat, renvoie ta réponse telle quelle.",
                $"Purchase made by hand ({named}) while a merchant is here: use buy_item (the engine takes the catalog price, the merchant's stock and the haggling) instead of giving the item and taking the money. If it is not a purchase, send your answer back unchanged.");
        }
        var offered = string.Join(", ", services);
        return Language.Pick(
            $"Service payé à la main alors qu'un marchand le propose ici ({offered}) : utilise buy_service (le moteur prend le prix, pour chaque membre s'il le faut, et donne le service) au lieu de prendre l'argent et de donner le service toi-même. S'il ne s'agit pas de ce service, renvoie ta réponse telle quelle.",
            $"Service paid by hand while a merchant offers it here ({offered}): use buy_service (the engine takes the price, for each member when it is per person, and gives the service) instead of taking the money and giving the service yourself. If it is not that service, send your answer back unchanged.");
    }

    /// <summary>
    /// Money taken by hand, with nothing given for it, where a merchant sells services: at the place the answer goes to (their
    /// purchase actions come with the next answer, so nothing is charged yet), else here (with what was already paid by hand in
    /// the scene, not to be charged again).
    /// </summary>
    private string? PaidWhereServicesAreSold(GmResponse response, ITradeRules trade)
    {
        var world = Session.World;
        // A recruit's price, handed over by the GM or taken with the hire, has its own nets (RepeatsHirePrice, HirePayments).
        if (response.Actions.Any(a => a.Type == EngineActions.RecruitCompanion)
            || response.Actions.Where(trade.PaysMoney).All(a => world.Npcs.Any(npc => npc.RecruitCost is { } cost && Likeness.SamePayment(a, cost))))
            return null;
        var arrival = response.Actions.Select(a => a.Type switch
        {
            WorldActions.ChangeLocation => WorldActions.Destination(a, world),
            WorldActions.Travel => a.GetText("to") is { } to ? world.FindLocation(to) : null,
            _ => null,
        }).OfType<Location>().LastOrDefault();
        if (arrival is not null && arrival.Id != world.CurrentLocationId)
        {
            var there = ServicesOf(world.Npcs.Where(n => KeepsShop(n) && n.LocationId == arrival.Id));
            return there.Length == 0 ? null : Language.Pick(
                $"Argent pris à la main en arrivant là où des services sont vendus ({there}) : ne prends pas l'argent dans cette réponse. Annonce ces prix-là et laisse le joueur choisir ; l'achat se fera ensuite avec buy_service. Si l'argent paie autre chose, renvoie ta réponse telle quelle.",
                $"Money taken by hand on arriving where services are sold ({there}): do not take the money in this answer. Tell these prices and let the player choose; the purchase is then made with buy_service. If the money pays for something else, send your answer back unchanged.");
        }
        var here = Catalog.Offers(EngineActions.BuyService) ? ServicesOf(TradersHere(world)) : "";
        if (here.Length == 0)
            return null;
        var paid = string.Join(", ", PaidByHandInScene(trade));
        return Language.Pick(
            $"Argent pris à la main alors que des services sont vendus ici ({here}) : pour l'un d'eux, utilise buy_service au lieu de take_money (le moteur prend le prix et donne le service, une nuit comprise)."
                + (paid.Length == 0 ? "" : $" Déjà payé dans cette scène : {paid} ; ne fais pas payer deux fois la même chose (une nuit déjà payée : « rest » seul, sans prendre d'argent).")
                + " Si l'argent paie autre chose, renvoie ta réponse telle quelle.",
            $"Money taken by hand while services are sold here ({here}): for one of them, use buy_service instead of taking the money (the engine takes the price and gives the service, a night included)."
                + (paid.Length == 0 ? "" : $" Already paid in this scene: {paid}; do not charge the same thing twice (a night already paid: \"rest\" alone, taking no money).")
                + " If the money pays for something else, send your answer back unchanged.");
    }

    /// <summary>"Bram Larron: Inn Stay (Modest) (5 SP per person), …" for each of <paramref name="merchants"/> selling services.</summary>
    private string ServicesOf(IEnumerable<Npc> merchants) =>
        string.Join(" ; ", merchants.Where(n => n.Shop!.Offers.Count > 0).Select(n => $"{n.Name}{Language.Pick(" : ", ": ")}{ServiceList(n.Shop, Language)}"));

    /// <summary>The payments made by hand since the scene began, oldest first, as the engine told them ("−2 SP (purse: …)").</summary>
    private IEnumerable<string> PaidByHandInScene(ITradeRules trade) => Session.Log.SinceScene()
        .OfType<ActionApplied>().Where(e => e.Action is { } action && trade.PaysMoney(action))
        .Select(e => e.Note[Language]);

    /// <summary>
    /// The services offered here (by id, with their merchant) whose own effect, with no detail, is an action the answer does
    /// itself (its actions and decision fields): a rest beside take_money while an innkeeper offers a stay.
    /// </summary>
    private List<string> HandServices(GmResponse response, ITradeRules trade)
    {
        var types = Reader.DecidedActions(response).Select(a => a.Type).ToHashSet(StringComparer.Ordinal);
        var found = new List<string>();
        foreach (var npc in TradersHere(Session.World))
            foreach (var offer in npc.Shop!.Offers)
                if (trade.FindService(offer.Service) is { } service && trade.ServiceEffect(service, null).Action is { } effect && types.Contains(effect.Type))
                    found.Add($"{service.Id} ({npc.Name})");
        return found;
    }

    /// <summary>The merchants the character can trade with now: alive, not hostile, here or with them, keeping a shop.</summary>
    public IReadOnlyList<Npc> MerchantsHere() =>
        [.. Session.World.Npcs.Where(n => n.Shop is not null && n.Met && n.Status == NpcStatus.Alive && !n.Companion && n.Attitude != NpcAttitude.Hostile
            && (n.Following || n.LocationId == Session.World.CurrentLocationId || Director.InCurrentScene(n)))];

    /// <summary>
    /// Fills in each merchant's stock labels (item and price in the game's language) and gives the content's shop to a world
    /// NPC of an older game that has none yet.
    /// </summary>
    public void PriceShops()
    {
        if (Rules.Trade is null)
            return;
        var setting = Session.World.Npcs.Any(n => n.Shop is null or { Offers.Count: 0 } && n.SourceId is not null) ? Session.Setting?.Resolve() : null;
        foreach (var npc in Session.World.Npcs)
        {
            if (npc.Shop is null && npc.SourceId is { } source && setting?.FindNpc(source) is { Shop: { } written })
                npc.Shop = NpcShop.From(written, Language);
            // A game saved before services were sold takes the content's.
            if (npc.Shop is { Offers.Count: 0 } older && npc.SourceId is { } id && setting?.FindNpc(id) is { Shop.Offers: { Count: > 0 } offers })
                older.Offers.AddRange(offers.Select(o => new ShopService { Service = o }));
        }
        LabelShops();
    }

    /// <summary>
    /// Fills in the labels of the merchants' stock and services not labeled yet (an adventure's merchant entering the world
    /// mid-game): item or service and price in the game's language.
    /// </summary>
    public void LabelShops()
    {
        if (Rules.Trade is not { } trade)
            return;
        foreach (var npc in Session.World.Npcs.Where(n => n.Shop is not null))
        {
            foreach (var stock in npc.Shop?.Stock ?? [])
                if (stock.Label is null && trade.FindItem(stock.Item) is { } item)
                    stock.Label = $"{item.Name[Language]} ({trade.DescribeMoney(item.Price)[Language]})";
            foreach (var offer in npc.Shop?.Offers ?? [])
                if (offer.Label is null && trade.FindService(offer.Service) is { } service)
                    offer.Label = ServiceLabel(trade, service, Language);
        }
    }

    /// <summary>A service and its price in words ("Inn Stay (Modest) (5 SP per person)").</summary>
    private static string ServiceLabel(ITradeRules trade, TradeService service, Language l) =>
        $"{service.Name[l]} ({trade.DescribeMoney(service.Price)[l]}{(service.Per is { } per ? $" {per[l]}" : "")}{(service.PerMember ? l.Pick(" par personne", " per person") : "")}"
        + (service.Detail is { } detail ? l.Pick($" ; detail : {detail[l]}", $"; detail: {detail[l]}") : "") + ")";
}
