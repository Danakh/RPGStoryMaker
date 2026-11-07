using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// What the character wears and holds, among what they carry. Only equipped items work: the weapons in hand (the only ones
/// that can attack, besides the Unarmed Strike), the body armor and the shield worn (Armor Class), story items worn
/// (a magic amulet…, told to the GM).
/// Hands: a Two-Handed weapon takes both, any other weapon or a shield one.
/// Out of a fight everything can be equipped and removed (<see cref="Equip"/> puts away what no longer fits: two weapons
/// stay together only for two-weapon fighting, both Light). In a fight a weapon is drawn only into free hands
/// (<see cref="Draw"/>), the one in hand being put away first (<see cref="Unequip"/>); see <c>Fight.Draw</c> for the cost.
/// </summary>
public static class Equipment
{
    /// <summary>
    /// <see cref="CharacterSheet.EquipmentVersion"/> of sheets tracking the weapons in hand. Older sheets (0) could attack
    /// with any carried weapon: <see cref="Upgrade"/> puts their best weapon in hand.
    /// </summary>
    public const int CurrentVersion = 1;

    /// <summary>Hands an item takes when equipped (0 for armor and story items).</summary>
    public static int HandsOf(ItemDefinition item) => item switch
    {
        WeaponDefinition weapon => weapon.Has(WeaponProperty.TwoHanded) ? 2 : 1,
        ArmorDefinition { Category: ArmorCategory.Shield } => 1,
        _ => 0,
    };

    /// <summary>Whether the item can be equipped (weapons, armor, shields; story items too).</summary>
    public static bool IsEquippable(ItemDefinition item) => item is WeaponDefinition or ArmorDefinition;

    /// <summary>The weapons in hand, one per unit (two daggers in hand = twice the dagger).</summary>
    public static IReadOnlyList<WeaponDefinition> WeaponsInHand(CharacterSheet sheet, RulesCatalog catalog) => sheet.Inventory
        .Where(e => e.Equipped)
        .SelectMany(e => catalog.Items.GetValueOrDefault(e.ItemId) is WeaponDefinition weapon ? Enumerable.Repeat(weapon, e.Quantity) : [])
        .ToList();

    /// <summary>Hands not taken by the weapons in hand and the shield worn (0 to 2).</summary>
    public static int FreeHands(CharacterSheet sheet, RulesCatalog catalog) =>
        Math.Max(0, 2 - sheet.Inventory.Where(e => e.Equipped)
            .Sum(e => catalog.Items.GetValueOrDefault(e.ItemId) is { } item ? HandsOf(item) * e.Quantity : 0));

    /// <summary>A carried weapon (one not in hand yet) that fits in the free hands, by id or name; null otherwise.</summary>
    public static WeaponDefinition? Drawable(CharacterSheet sheet, RulesCatalog catalog, string name) =>
        FindOwned(sheet, catalog, name) is WeaponDefinition weapon
        && sheet.Inventory.Any(e => e.ItemId == weapon.Id && !e.Equipped)
        && HandsOf(weapon) <= FreeHands(sheet, catalog)
            ? weapon : null;

    /// <summary>
    /// In a fight: takes a carried weapon into the free hands, without putting anything away (no free hand → error naming
    /// what to put away first).
    /// </summary>
    public static (CharacterSheet Sheet, LocalizedText Note) Draw(CharacterSheet sheet, RulesCatalog catalog, string name)
    {
        var item = FindOwned(sheet, catalog, name) ?? throw NotOwned(sheet, name);
        if (item is not WeaponDefinition weapon)
            throw OnlyWeaponsInFight();
        if (!sheet.Inventory.Any(e => e.ItemId == weapon.Id && !e.Equipped))
            throw AlreadyEquipped(weapon.Name);
        if (HandsOf(weapon) > FreeHands(sheet, catalog))
        {
            var held = sheet.Inventory.Where(e => e.Equipped).Select(e => catalog.Items.GetValueOrDefault(e.ItemId))
                .OfType<ItemDefinition>().Where(i => HandsOf(i) > 0).ToList();
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Pas assez de mains libres pour {weapon.Name[l]}{(HandsOf(weapon) == 2 ? " (à deux mains)" : "")} : rangez d’abord {string.Join(" ou ", held.Select(i => i.Name[l]))}.",
                $"Not enough free hands for {weapon.Name[l]}{(HandsOf(weapon) == 2 ? " (two-handed)" : "")}: put away {string.Join(" or ", held.Select(i => i.Name[l]))} first.")));
        }
        sheet = sheet with { Inventory = Move(sheet.Inventory.ToList(), weapon.Id, equipped: true) };
        return (sheet, LocalizedText.Create(l => l.Pick($"{weapon.Name[l]} en main.", $"{weapon.Name[l]} in hand.")));
    }

    /// <summary>Equips one <paramref name="name"/> (catalog id or name in either language, or a story item's name), out of fights.</summary>
    /// <returns>The new sheet and what changed ("Épée longue en main (rangé : Dague).").</returns>
    public static (CharacterSheet Sheet, LocalizedText Note) Equip(CharacterSheet sheet, RulesCatalog catalog, string name)
    {
        if (FindStoryItem(sheet, name) is { } story && FindOwned(sheet, catalog, name) is null)
        {
            if (story.Equipped)
                throw AlreadyEquipped(LocalizedText.Invariant(story.Name));
            sheet = sheet with { StoryItems = sheet.StoryItems.Select(i => i == story ? i with { Equipped = true } : i).ToList() };
            return (sheet, LocalizedText.Create(l => l.Pick($"{story.Name} équipé.", $"{story.Name} equipped.")));
        }

        var item = FindOwned(sheet, catalog, name) ?? throw NotOwned(sheet, name);
        if (!IsEquippable(item))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{item.Name[l]} ne s’équipe pas : seuls les armes, armures, boucliers et objets particuliers (magiques…) s’équipent.",
                $"{item.Name[l]} cannot be equipped: only weapons, armor, shields and special (magic…) items can.")));
        if (!sheet.Inventory.Any(e => e.ItemId == item.Id && !e.Equipped))
            throw AlreadyEquipped(item.Name);

        var removed = new List<ItemDefinition>();
        var inventory = sheet.Inventory.ToList();
        switch (item)
        {
            case WeaponDefinition weapon:
            {
                bool shield = Worn(inventory, catalog).Any(a => a.Category == ArmorCategory.Shield);
                var held = WeaponsInHand(sheet, catalog);
                // Two-weapon fighting: a Light weapon drawn next to a Light weapon in hand, the other hand free.
                var kept = !shield && weapon.Has(WeaponProperty.Light) && held.FirstOrDefault(w => w.Has(WeaponProperty.Light)) is { } light
                    ? light : null;
                foreach (var other in held)
                {
                    if (other == kept)
                    {
                        kept = null; // only one of them
                        continue;
                    }
                    inventory = Move(inventory, other.Id, equipped: false);
                    removed.Add(other);
                }
                if (shield && HandsOf(weapon) == 2)
                {
                    foreach (var worn in Worn(inventory, catalog).Where(a => a.Category == ArmorCategory.Shield).ToList())
                    {
                        inventory = Move(inventory, worn.Id, equipped: false);
                        removed.Add(worn);
                    }
                }
                break;
            }
            case ArmorDefinition { Category: ArmorCategory.Shield }:
            {
                foreach (var worn in Worn(inventory, catalog).Where(a => a.Category == ArmorCategory.Shield).ToList())
                {
                    inventory = Move(inventory, worn.Id, equipped: false);
                    removed.Add(worn);
                }
                // One hand left for weapons: a Two-Handed weapon or a second weapon is put away.
                int hands = 0;
                foreach (var weapon in WeaponsInHand(sheet with { Inventory = inventory }, catalog))
                {
                    if (hands + HandsOf(weapon) <= 1)
                    {
                        hands += HandsOf(weapon);
                        continue;
                    }
                    inventory = Move(inventory, weapon.Id, equipped: false);
                    removed.Add(weapon);
                }
                break;
            }
            case ArmorDefinition:
                foreach (var worn in Worn(inventory, catalog).Where(a => a.Category != ArmorCategory.Shield).ToList())
                {
                    inventory = Move(inventory, worn.Id, equipped: false);
                    removed.Add(worn);
                }
                break;
        }
        inventory = Move(inventory, item.Id, equipped: true);
        var note = LocalizedText.Create(l =>
        {
            var text = item is WeaponDefinition
                ? l.Pick($"{item.Name[l]} en main", $"{item.Name[l]} in hand")
                : l.Pick($"{item.Name[l]} équipé", $"{item.Name[l]} equipped");
            if (removed.Count > 0)
                text += l.Pick(" (rangé : ", " (put away: ") + string.Join(", ", removed.Select(r => r.Name[l])) + ")";
            return text + ".";
        });
        return (sheet with { Inventory = inventory }, note);
    }

    /// <summary>Puts away (weapon) or removes (armor, shield, story item) one equipped <paramref name="name"/>.</summary>
    public static (CharacterSheet Sheet, LocalizedText Note) Unequip(CharacterSheet sheet, RulesCatalog catalog, string name)
    {
        if (FindStoryItem(sheet, name) is { } story && FindOwned(sheet, catalog, name) is null)
        {
            if (!story.Equipped)
                throw NotEquipped(LocalizedText.Invariant(story.Name));
            sheet = sheet with { StoryItems = sheet.StoryItems.Select(i => i == story ? i with { Equipped = false } : i).ToList() };
            return (sheet, LocalizedText.Create(l => l.Pick($"{story.Name} retiré.", $"{story.Name} removed.")));
        }
        var item = FindOwned(sheet, catalog, name) ?? throw NotOwned(sheet, name);
        if (!sheet.Inventory.Any(e => e.ItemId == item.Id && e.Equipped))
            throw NotEquipped(item.Name);
        sheet = sheet with { Inventory = Move(sheet.Inventory.ToList(), item.Id, equipped: false) };
        return (sheet, LocalizedText.Create(l => item is WeaponDefinition
            ? l.Pick($"{item.Name[l]} rangé.", $"{item.Name[l]} put away.")
            : l.Pick($"{item.Name[l]} retiré.", $"{item.Name[l]} removed.")));
    }

    /// <summary>
    /// Puts the character's best weapon in hand when none is (new character, older sheets): the best melee weapon they are
    /// proficient with (Two-Handed only without a shield), with a second Light weapon for two-weapon fighting; else a ranged one.
    /// </summary>
    public static CharacterSheet AutoEquipWeapons(CharacterSheet sheet, RulesCatalog catalog)
    {
        if (WeaponsInHand(sheet, catalog).Count > 0 || CharacterEvaluator.Evaluate(sheet, catalog).Stats is not { } stats)
            return sheet;
        bool shield = stats.EquippedShield is not null;
        var owned = sheet.Inventory
            .Select(e => catalog.Items.GetValueOrDefault(e.ItemId) as WeaponDefinition)
            .OfType<WeaponDefinition>()
            .DistinctBy(w => w.Id)
            .Where(w => !shield || HandsOf(w) == 1)
            .Where(w => w.AmmunitionId is not { } ammunition || sheet.Inventory.Any(e => e.ItemId == ammunition))
            .ToList();
        double Score(WeaponDefinition w) => (stats.IsProficientWith(w) ? 100 : 0)
            + AttackOption.Average(DiceExpression(!shield && w.VersatileDamage is { } versatile ? versatile : w.Damage));
        var best = owned.Where(w => !w.Ranged).OrderByDescending(Score).FirstOrDefault()
            ?? owned.OrderByDescending(Score).FirstOrDefault();
        if (best is null)
            return sheet;
        var (equipped, _) = Equip(sheet, catalog, best.Id);
        if (!shield && best.Has(WeaponProperty.Light))
        {
            var second = owned.Where(w => !w.Ranged && w.Has(WeaponProperty.Light))
                .Where(w => equipped.Inventory.Any(e => e.ItemId == w.Id && !e.Equipped))
                .OrderByDescending(Score).FirstOrDefault();
            if (second is not null)
                (equipped, _) = Equip(equipped, catalog, second.Id);
        }
        return equipped;
    }

    /// <summary>Brings an older sheet (any carried weapon could attack) to the current rules: its best weapon in hand.</summary>
    public static CharacterSheet Upgrade(CharacterSheet sheet, RulesCatalog catalog) =>
        sheet.EquipmentVersion >= CurrentVersion ? sheet
            : AutoEquipWeapons(sheet, catalog) with { EquipmentVersion = CurrentVersion };

    /// <summary>A catalog item the character owns, by id or by name in either language (case, accents and spacing ignored).</summary>
    public static ItemDefinition? FindOwned(CharacterSheet sheet, RulesCatalog catalog, string name)
    {
        var key = RulesText.Normalize(name);
        if (key.Length == 0)
            return null;
        var owned = sheet.Inventory
            .Select(e => catalog.Items.GetValueOrDefault(e.ItemId))
            .OfType<ItemDefinition>()
            .Distinct()
            .ToList();
        // Exact id or name, else the only item whose name starts with it ("fléau" → "Fléau d’armes").
        var prefixed = owned.Where(i => RulesText.Normalize(i.Name.French).StartsWith(key, StringComparison.Ordinal)
            || RulesText.Normalize(i.Name.English).StartsWith(key, StringComparison.Ordinal)).ToList();
        return owned.FirstOrDefault(i => i.Id == name || RulesText.Normalize(i.Id) == key
                || RulesText.Normalize(i.Name.French) == key || RulesText.Normalize(i.Name.English) == key)
            ?? (prefixed.Count == 1 ? prefixed[0] : null);
    }

    private static StoryItem? FindStoryItem(CharacterSheet sheet, string name) =>
        sheet.StoryItems.FirstOrDefault(i => RulesText.Normalize(i.Name) == RulesText.Normalize(name));

    private static IEnumerable<ArmorDefinition> Worn(IEnumerable<InventoryEntry> inventory, RulesCatalog catalog) => inventory
        .Where(e => e.Equipped)
        .Select(e => catalog.Items.GetValueOrDefault(e.ItemId))
        .OfType<ArmorDefinition>();

    /// <summary>Moves one unit of <paramref name="itemId"/> between the equipped and the carried stacks.</summary>
    private static List<InventoryEntry> Move(List<InventoryEntry> inventory, string itemId, bool equipped)
    {
        var list = inventory.ToList();
        int from = list.FindIndex(e => e.ItemId == itemId && e.Equipped != equipped);
        if (from < 0)
            return list;
        if (list[from].Quantity > 1)
            list[from] = list[from] with { Quantity = list[from].Quantity - 1 };
        else
            list.RemoveAt(from);
        int to = list.FindIndex(e => e.ItemId == itemId && e.Equipped == equipped);
        if (to >= 0)
            list[to] = list[to] with { Quantity = list[to].Quantity + 1 };
        else
            list.Insert(Math.Min(from, list.Count), new InventoryEntry(itemId, 1, equipped));
        return list;
    }

    private static Rpg.Core.Dice.DiceExpression DiceExpression(string text) => Rpg.Core.Dice.DiceExpression.Parse(text);

    private static LocalizedException OnlyWeaponsInFight() => new(
        "En combat, seules les armes se dégainent (armures, boucliers et objets s’équipent hors combat).",
        "In a fight, only weapons can be drawn (armor, shields and items are equipped out of fights).");

    private static LocalizedException AlreadyEquipped(LocalizedText name) => new(LocalizedText.Create(l => l.Pick(
        $"{name[l]} est déjà équipé.", $"{name[l]} is already equipped.")));

    private static LocalizedException NotEquipped(LocalizedText name) => new(LocalizedText.Create(l => l.Pick(
        $"{name[l]} n’est pas équipé.", $"{name[l]} is not equipped.")));

    private static LocalizedException NotOwned(CharacterSheet sheet, string name) => new(LocalizedText.Create(l => l.Pick(
        $"{sheet.Name} ne possède pas « {name} ».", $"{sheet.Name} does not own \"{name}\".")));
}
