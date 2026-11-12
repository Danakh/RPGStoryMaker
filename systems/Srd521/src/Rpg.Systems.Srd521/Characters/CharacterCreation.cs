using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Core.Dice;

namespace Rpg.Systems.Srd521.Characters;

public static class AbilityScoreGeneration
{
    public static IReadOnlyList<int> StandardArray { get; } = [15, 14, 13, 12, 10, 8];

    public const int PointBuyBudget = 27;

    /// <summary>Point cost of each score from 8 to 15.</summary>
    public static IReadOnlyDictionary<int, int> PointBuyCosts { get; } = new Dictionary<int, int>
    {
        [8] = 0, [9] = 1, [10] = 2, [11] = 3, [12] = 4, [13] = 5, [14] = 7, [15] = 9,
    };

    /// <summary>Six rolls of 4d6, keeping the three highest dice.</summary>
    public static IReadOnlyList<DiceRollResult> Roll(IRandomSource random)
    {
        var roller = new DiceRoller(random);
        var expression = DiceExpression.Parse("4d6kh3");
        return Enumerable.Range(0, 6).Select(_ => roller.Roll(expression)).ToList();
    }

    /// <summary>Checks that the six scores are exactly a permutation of <paramref name="values"/>.</summary>
    public static bool IsPermutationOf(AbilityScores scores, IEnumerable<int> values) =>
        AbilityScores.All.Select(a => scores[a]).Order().SequenceEqual(values.Order());

    /// <summary>Total point-buy cost, or null if a score is outside 8–15.</summary>
    public static int? PointBuyCost(AbilityScores scores)
    {
        int total = 0;
        foreach (var ability in AbilityScores.All)
        {
            if (!PointBuyCosts.TryGetValue(scores[ability], out int cost))
                return null;
            total += cost;
        }
        return total;
    }

    public static bool IsValidPointBuy(AbilityScores scores) => PointBuyCost(scores) is <= PointBuyBudget;
}

public static class CharacterCreation
{
    /// <summary>Prefix of an equipment item id resolved from a choice: "@choice:background.soldier.gamingSet" takes the selected option id as item id.</summary>
    public const string ChoiceItemPrefix = "@choice:";

    /// <summary>
    /// Adds the selected starting equipment options of the class and the background to the sheet:
    /// packs are unpacked, quantities merged, gold added to the purse, and the best armor and a shield
    /// the character is trained with are equipped, and the best weapon put in hand.
    /// </summary>
    public static CharacterSheet ApplyStartingEquipment(CharacterSheet sheet, RulesCatalog catalog, string classOptionId, string backgroundOptionId)
    {
        var @class = catalog.Classes[sheet.ClassId];
        var background = catalog.Backgrounds[sheet.BackgroundId];
        var classOption = @class.Equipment.FirstOrDefault(o => o.Id == classOptionId)
            ?? throw UnknownOption(@class.Name, classOptionId);
        var backgroundOption = background.Equipment.FirstOrDefault(o => o.Id == backgroundOptionId)
            ?? throw UnknownOption(background.Name, backgroundOptionId);

        var quantities = new Dictionary<string, int>();
        foreach (var item in classOption.Items.Concat(backgroundOption.Items))
            AddUnpacked(catalog, quantities, ResolveItemId(sheet, item.ItemId), item.Quantity);

        var inventory = sheet.Inventory.ToList();
        foreach (var (itemId, quantity) in quantities)
            inventory.Add(new InventoryEntry(itemId, quantity));

        var equipped = sheet with
        {
            Inventory = inventory,
            Purse = sheet.Purse + classOption.GoldAmount + backgroundOption.GoldAmount,
        };
        return Equipment.AutoEquipWeapons(AutoEquipArmor(equipped, catalog), catalog) with { SheetVersion = CharacterSheet.CurrentVersion };
    }

    private static LocalizedException UnknownOption(LocalizedText owner, string optionId) => new(LocalizedText.Create(l => l.Pick(
        $"Option d'équipement inconnue pour {owner[l]} : « {optionId} ».",
        $"Unknown equipment option for {owner[l]}: \"{optionId}\".")));

    private static string ResolveItemId(CharacterSheet sheet, string itemId)
    {
        if (!itemId.StartsWith(ChoiceItemPrefix, StringComparison.Ordinal))
            return itemId;
        var choiceId = itemId[ChoiceItemPrefix.Length..];
        return sheet.Choices.TryGetValue(choiceId, out var selection) && selection.Count == 1
            ? selection[0]
            : throw new LocalizedException(
                $"Le choix « {choiceId} » doit être fait avant de recevoir l'équipement de départ.",
                $"The choice \"{choiceId}\" must be made before receiving starting equipment.");
    }

    private static void AddUnpacked(RulesCatalog catalog, Dictionary<string, int> quantities, string itemId, int quantity)
    {
        if (!catalog.Items.TryGetValue(itemId, out var item))
            throw new LocalizedException($"Objet inconnu : « {itemId} ».", $"Unknown item: \"{itemId}\".");
        if (item is PackDefinition pack)
        {
            foreach (var content in pack.Contents)
                AddUnpacked(catalog, quantities, content.ItemId, content.Quantity * quantity);
            return;
        }
        quantities[itemId] = quantities.GetValueOrDefault(itemId) + quantity;
    }

    /// <summary>Equips the highest-AC body armor and a shield, among those the character is trained with.</summary>
    public static CharacterSheet AutoEquipArmor(CharacterSheet sheet, RulesCatalog catalog)
    {
        var stats = CharacterEvaluator.Evaluate(sheet, catalog).Stats;
        if (stats is null)
            return sheet;

        ArmorDefinition? ArmorOf(InventoryEntry e) => catalog.Items.GetValueOrDefault(e.ItemId) as ArmorDefinition;
        var trained = sheet.Inventory
            .Select(e => ArmorOf(e))
            .OfType<ArmorDefinition>()
            .Where(a => stats.ArmorTraining.Contains(a.Category))
            .ToList();
        var bestArmor = trained.Where(a => a.Category != ArmorCategory.Shield)
            .OrderByDescending(a => a.ArmorClass + (a.AddDexterity ? Math.Min(stats.AbilityModifier(Ability.Dexterity), a.MaxDexterityBonus ?? 99) : 0))
            .FirstOrDefault();
        var shield = trained.FirstOrDefault(a => a.Category == ArmorCategory.Shield);

        return sheet with
        {
            Inventory = sheet.Inventory
                .Select(e => ArmorOf(e) is { } armor
                    ? e with { Equipped = armor == bestArmor || armor == shield }
                    : e)
                .ToList(),
        };
    }

    /// <summary>Sets current hit points to the maximum (new character, long rest).</summary>
    public static CharacterSheet WithFullHitPoints(CharacterSheet sheet, RulesCatalog catalog) =>
        CharacterEvaluator.Evaluate(sheet, catalog).Stats is { } stats
            ? sheet with { CurrentHitPoints = stats.MaxHitPoints }
            : sheet;
}
