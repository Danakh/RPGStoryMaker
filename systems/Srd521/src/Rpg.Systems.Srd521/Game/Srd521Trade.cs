using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Trade in the SRD: an item's price is its catalog "Cost" (magic items: the rarity's value, halved for a consumable), counted
/// in copper pieces; money moves through take_money and give_money, items through give_item and take_item, so that every
/// rule of the sheet (ammunition by the piece, purse) applies to a purchase as to any other gain. Services: the SRD's "Food,
/// Drink, and Lodging" (an inn stay per day = the party's Long Rest, a meal) and "Spellcasting Services" (a healing spell or a
/// spell ending a condition, cast on one member by an NPC).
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
        action.Type == Srd521GameRules.GiveItem && action.GetText("item") is { } item
            ? FindItem(CountedName.Resolve(item, 1, n => FindItem(n) is not null).Name) : null;

    public bool PaysMoney(GmAction action) => action.Type == Srd521GameRules.TakeMoney;

    public long? MoneyGained(GmAction action) => action.Type == Srd521GameRules.GiveMoney ? Srd521PlayerCharacter.ParseMoney(action)?.CopperPieces : null;

    /// <summary>The prefix of a spellcasting service's id ("spell:cure-wounds").</summary>
    public const string SpellPrefix = "spell:";

    /// <summary>
    /// The spellcasting ability modifier of an NPC who casts a healing spell for pay (the game's rule: the SRD gives none; +3 is
    /// the Priest's Wisdom 16).
    /// </summary>
    public const int NpcCasterModifier = 3;

    /// <summary>The lifestyles of the "Food, Drink, and Lodging" table, with the inn stay per day and the meal, in copper pieces.</summary>
    private static readonly (string Id, LocalizedText Name, long Inn, long Meal)[] Lifestyles =
    [
        ("squalid", new("misérable", "Squalid"), 7, 1),
        ("poor", new("pauvre", "Poor"), 10, 2),
        ("modest", new("modeste", "Modest"), 50, 10),
        ("comfortable", new("confortable", "Comfortable"), 80, 20),
        ("wealthy", new("riche", "Wealthy"), 200, 30),
        ("aristocratic", new("aristocratique", "Aristocratic"), 400, 60),
    ];

    /// <summary>The "Spellcasting Services" table: the cost by spell level (0 to 9), in gold pieces, before costly components.</summary>
    private static readonly int[] SpellcastingCostGp = [30, 50, 200, 300, 2_000, 2_000, 20_000, 20_000, 20_000, 100_000];

    /// <summary>The conditions Lesser Restoration ends.</summary>
    private static readonly Condition[] LesserRestoration = [Condition.Blinded, Condition.Deafened, Condition.Paralyzed, Condition.Poisoned];

    /// <summary>The conditions Greater Restoration ends that the engine keeps (besides a curse).</summary>
    private static readonly Condition[] GreaterRestoration = [Condition.Charmed, Condition.Petrified];

    private IReadOnlyList<TradeService>? _services;

    private static readonly LocalizedText Days = new("le nombre de jours", "the number of days"), PerDay = new("par jour", "per day");

    /// <summary>
    /// Every service the SRD prices: inn stays and meals of each lifestyle, the "Hirelings" table (a wage per day, a messenger
    /// per mile — per 1,5 km in French: a passage is a skilled hireling's days, a boatman or a coachman, the SRD pricing no
    /// fare), then the spells an NPC casts for pay.
    /// </summary>
    public IReadOnlyList<TradeService> Services => _services ??= [
        .. Lifestyles.Select(s => new TradeService($"inn-stay-{s.Id}", LocalizedText.Create(l => l.Pick($"Séjour à l’auberge ({s.Name[l]})", $"Inn Stay ({s.Name[l]})")), s.Inn, PerMember: true)),
        .. Lifestyles.Select(s => new TradeService($"meal-{s.Id}", LocalizedText.Create(l => l.Pick($"Repas ({s.Name[l]})", $"Meal ({s.Name[l]})")), s.Meal, PerMember: true)),
        new TradeService("hireling-skilled", new("Employé qualifié", "Skilled Hireling"), 200, PerMember: false, Days, PerDay),
        new TradeService("hireling-untrained", new("Employé sans formation", "Untrained Hireling"), 20, PerMember: false, Days, PerDay),
        new TradeService("messenger", new("Messager", "Messenger"), 2, PerMember: false, new("le nombre de tranches de 1,5 km", "the number of miles"), new("par 1,5 km", "per mile")),
        .. catalog.Spells.Values.Where(Castable).OrderBy(s => s.Level).ThenBy(s => s.Id, StringComparer.Ordinal).Select(SpellService),
    ];

    /// <summary>Whether an NPC casts the spell for pay: it heals one creature, or ends a condition the engine keeps.</summary>
    private static bool Castable(SpellDefinition spell) => spell.Effect is SpellHealEffect { Mass: false }
        or SpellSpecialEffect { Id: "lesser-restoration" or "greater-restoration" or "remove-curse" };

    private static TradeService SpellService(SpellDefinition spell)
    {
        LocalizedText? detail = spell.Effect switch
        {
            SpellSpecialEffect { Id: "lesser-restoration" } => Conditions(LesserRestoration, curse: false),
            SpellSpecialEffect { Id: "greater-restoration" } => Conditions(GreaterRestoration, curse: true),
            _ => null,
        };
        return new TradeService(SpellPrefix + spell.Id, LocalizedText.Create(l => l.Pick($"Sort lancé : {spell.Name[l]}", $"Spellcasting: {spell.Name[l]}")),
            SpellServiceCostGp(spell) * 100L, PerMember: false, detail);
    }

    /// <summary>What an NPC asks to cast <paramref name="spell"/>, in gold pieces: the "Spellcasting Services" cost of its level plus its costly component.</summary>
    internal static int SpellServiceCostGp(SpellDefinition spell) => SpellcastingCostGp[spell.Level] + (spell.MaterialCostGp ?? 0);

    private static LocalizedText Conditions(IEnumerable<Condition> conditions, bool curse) => LocalizedText.Create(l =>
        l.Pick("l'état qui prend fin : ", "the condition that ends: ")
        + string.Join(", ", conditions.Select(c => RulesText.Name(c)[l]).Concat(curse ? [Srd521GameRules.CurseLabel[l]] : [])));

    public TradeService? FindService(string nameOrId)
    {
        var key = RulesText.Normalize(nameOrId);
        return Services.FirstOrDefault(s => s.Id == nameOrId.Trim())
            ?? Services.FirstOrDefault(s => Languages.All.Any(l => RulesText.Normalize(s.Name[l]) == key))
            // The spell's name alone ("Cure Wounds" for "Spellcasting: Cure Wounds").
            ?? Services.FirstOrDefault(s => s.Id.StartsWith(SpellPrefix, StringComparison.Ordinal) && catalog.Spells.TryGetValue(s.Id[SpellPrefix.Length..], out var spell)
                && Languages.All.Any(l => RulesText.Normalize(spell.Name[l]) == key));
    }

    public TradeServiceEffect ServiceEffect(TradeService service, string? detail)
    {
        if (service.Id.StartsWith("inn-stay-", StringComparison.Ordinal))
            return new(GmAction.Create(Srd521GameRules.Rest, new { kind = Srd521GameRules.RestLabel(RestKind.Long, Language.English) }), null);
        if (!service.Id.StartsWith(SpellPrefix, StringComparison.Ordinal) || !catalog.Spells.TryGetValue(service.Id[SpellPrefix.Length..], out var spell))
            return new(null, null);
        switch (spell.Effect)
        {
            case SpellHealEffect heal:
                var dice = heal.AddModifier ? $"{heal.Dice}+{NpcCasterModifier}" : heal.Dice;
                return new(GmAction.Create(Srd521GameRules.Heal, new { hit_points = dice, reason = spell.Name.English }), null);
            case SpellSpecialEffect { Id: "remove-curse" }:
                return EndCondition(Srd521GameRules.CurseLabel.English, spell);
            case SpellSpecialEffect { Id: var id }:
                bool greater = id == "greater-restoration";
                if (greater && detail is not null && Curses.Names(detail))
                    return EndCondition(Srd521GameRules.CurseLabel.English, spell);
                var allowed = greater ? GreaterRestoration : LesserRestoration;
                if (!RulesText.TryParseCondition(detail, out var condition) || !allowed.Contains(condition))
                    return new(null, LocalizedText.Create(l => l.Pick($"« detail » doit nommer ", $"\"detail\" must name ") + service.Detail![l]));
                return EndCondition(RulesText.Name(condition).English, spell);
            default:
                return new(null, null);
        }
    }

    private static TradeServiceEffect EndCondition(string condition, SpellDefinition spell) =>
        new(GmAction.Create(Srd521GameRules.EndCondition, new { condition, reason = spell.Name.English }), null);
}
