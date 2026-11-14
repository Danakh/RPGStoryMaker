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
    /// <see cref="CharacterSheet.SheetVersion"/> of sheets tracking the weapons in hand. Older sheets (0) could attack
    /// with any carried weapon: <see cref="Upgrade"/> puts their best weapon in hand.
    /// </summary>
    public const int WeaponsInHandVersion = 1;

    /// <summary>Hands an item takes when equipped (0 for armor and story items).</summary>
    public static int HandsOf(ItemDefinition item) => item switch
    {
        WeaponDefinition weapon => weapon.Has(WeaponProperty.TwoHanded) ? 2 : 1,
        ArmorDefinition { Category: ArmorCategory.Shield } => 1,
        GearDefinition gear => gear.Hands,
        _ => 0,
    };

    /// <summary>Gear held in hand when equipped: light sources (torch, lamp, lantern, candle), lit while held.</summary>
    public static bool IsHeldGear(ItemDefinition? item) => item is GearDefinition { Hands: > 0 };

    /// <summary>
    /// Whether the item can be equipped (weapons, armor, shields, held gear such as a torch, worn items; story items too), or
    /// attuned: equipping attunes (Wand of Web, Staff of the Python).
    /// </summary>
    public static bool IsEquippable(ItemDefinition item) => item is WeaponDefinition or ArmorDefinition || IsHeldGear(item) || item.Worn || item.Attunement;

    /// <summary>The weapons in hand, one per unit (two daggers in hand = twice the dagger).</summary>
    public static IReadOnlyList<WeaponDefinition> WeaponsInHand(CharacterSheet sheet, RulesCatalog catalog) => sheet.Inventory
        .Where(e => e.Equipped)
        .SelectMany(e => catalog.Items.GetValueOrDefault(e.ItemId) is WeaponDefinition weapon ? Enumerable.Repeat(weapon, e.Quantity) : [])
        .ToList();

    /// <summary>Hands not taken by the weapons in hand, the shield worn and the gear held (0 to 2).</summary>
    public static int FreeHands(CharacterSheet sheet, RulesCatalog catalog) => FreeHands(sheet.Inventory, catalog);

    private static int FreeHands(IEnumerable<InventoryEntry> inventory, RulesCatalog catalog) =>
        Math.Max(0, 2 - inventory.Where(e => e.Equipped)
            .Sum(e => catalog.Items.GetValueOrDefault(e.ItemId) is { } item ? HandsOf(item) * e.Quantity : 0));

    /// <summary>The held gear (torch, lantern…), one per unit.</summary>
    private static IEnumerable<ItemDefinition> HeldGear(IEnumerable<InventoryEntry> inventory, RulesCatalog catalog) => inventory
        .Where(e => e.Equipped)
        .SelectMany(e => catalog.Items.GetValueOrDefault(e.ItemId) is { } item && IsHeldGear(item) ? Enumerable.Repeat(item, e.Quantity) : []);

    /// <summary>A carried weapon (one not in hand yet) that fits in the free hands, by id or name; null otherwise.</summary>
    public static WeaponDefinition? Drawable(CharacterSheet sheet, RulesCatalog catalog, string name) =>
        FindOwned(sheet, catalog, name) is WeaponDefinition weapon
        && sheet.Inventory.Any(e => e.ItemId == weapon.Id && !e.Equipped)
        && HandsOf(weapon) <= FreeHands(sheet, catalog)
            ? weapon : null;

    /// <summary>Whether <paramref name="item"/> (held gear, in the pack or on the ground) fits in the free hands now.</summary>
    public static bool FitsInFreeHands(CharacterSheet sheet, RulesCatalog catalog, ItemDefinition item) =>
        HandsOf(item) <= FreeHands(sheet, catalog);

    /// <summary>
    /// In a fight: takes a carried weapon or light source into the free hands, without putting anything away (no free hand →
    /// error naming what to put away first).
    /// </summary>
    public static (CharacterSheet Sheet, LocalizedText Note) Draw(CharacterSheet sheet, RulesCatalog catalog, string name)
    {
        var item = FindOwned(sheet, catalog, name) ?? throw NotOwned(sheet, name);
        if (item is not WeaponDefinition && !IsHeldGear(item))
            throw OnlyWeaponsInFight();
        if (!sheet.Inventory.Any(e => e.ItemId == item.Id && !e.Equipped))
            throw AlreadyEquipped(item.Name);
        EnsureFreeHands(sheet, catalog, item);
        sheet = sheet with { Inventory = Move(sheet.Inventory.ToList(), item.Id, equipped: true) };
        return (sheet, InHand(item));
    }

    private static void EnsureFreeHands(CharacterSheet sheet, RulesCatalog catalog, ItemDefinition item)
    {
        if (HandsOf(item) <= FreeHands(sheet, catalog))
            return;
        var held = sheet.Inventory.Where(e => e.Equipped).Select(e => catalog.Items.GetValueOrDefault(e.ItemId))
            .OfType<ItemDefinition>().Where(i => HandsOf(i) > 0).ToList();
        throw new LocalizedException(LocalizedText.Create(l => l.Pick(
            $"Pas assez de mains libres pour {item.Name[l]}{(HandsOf(item) == 2 ? " (à deux mains)" : "")} : rangez d’abord {string.Join(" ou ", held.Select(i => i.Name[l]))}.",
            $"Not enough free hands for {item.Name[l]}{(HandsOf(item) == 2 ? " (two-handed)" : "")}: put away {string.Join(" or ", held.Select(i => i.Name[l]))} first.")));
    }

    /// <summary>"Épée longue en main.", "Torche en main, allumée."</summary>
    private static LocalizedText InHand(ItemDefinition item) => LocalizedText.Create(l => Vision.IsLightSource(item)
        ? l.Pick($"{item.Name[l]} en main, allumée.", $"{item.Name[l]} in hand, lit.")
        : l.Pick($"{item.Name[l]} en main.", $"{item.Name[l]} in hand."));

    /// <summary>
    /// Equips one <paramref name="name"/> (catalog id or name in either language, or a story item's name), out of fights.
    /// A light source lying lit at the character's feet is picked up rather than another one lit.
    /// </summary>
    /// <returns>The new sheet and what changed ("Épée longue en main (rangé : Dague).").</returns>
    public static (CharacterSheet Sheet, LocalizedText Note) Equip(CharacterSheet sheet, RulesCatalog catalog, string name)
    {
        if (FindStoryItem(sheet, name) is { } story && FindOwned(sheet, catalog, name) is null && FindOnGround(sheet, catalog, name) is null)
        {
            if (story.Equipped)
                throw AlreadyEquipped(LocalizedText.Invariant(story.Name));
            sheet = sheet with { StoryItems = sheet.StoryItems.Select(i => i == story ? i with { Equipped = true } : i).ToList() };
            return (sheet, LocalizedText.Create(l => l.Pick($"{story.Name} équipé.", $"{story.Name} equipped.")));
        }

        if (FindOnGround(sheet, catalog, name) is { } lying && IsHeldGear(lying) && FindOwned(sheet, catalog, name) is var owned
            && (owned is null || owned == lying))
            return PickUp(sheet, catalog, lying.Id, inHand: true);

        var item = FindOwned(sheet, catalog, name) ?? throw NotOwned(sheet, name);
        if (!IsEquippable(item))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{item.Name[l]} ne s’équipe pas : seuls les armes, armures, boucliers, sources de lumière et objets particuliers (magiques…) s’équipent.",
                $"{item.Name[l]} cannot be equipped: only weapons, armor, shields, light sources and special (magic…) items can.")));
        if (!sheet.Inventory.Any(e => e.ItemId == item.Id && !e.Equipped))
            throw AlreadyEquipped(item.Name);
        // Attunement: equipping the item attunes the character to it, 3 items at most.
        if (item.Attunement && sheet.Inventory.Where(e => e.Equipped).Sum(e => catalog.Items.GetValueOrDefault(e.ItemId)?.Attunement == true ? e.Quantity : 0) >= CharacterStats.MaxAttuned)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{item.Name[l]} demande une harmonisation : le personnage est déjà harmonisé avec {CharacterStats.MaxAttuned} objets (en retirer un d’abord).",
                $"{item.Name[l]} requires attunement: the character is already attuned to {CharacterStats.MaxAttuned} items (take one off first).")));
        return EquipOwned(sheet, catalog, item);
    }

    /// <summary>Equips a unit of <paramref name="item"/> from the pack, out of fights, making room in the hands.</summary>
    private static (CharacterSheet Sheet, LocalizedText Note) EquipOwned(CharacterSheet sheet, RulesCatalog catalog, ItemDefinition item)
    {
        var removed = new List<ItemDefinition>();
        var dropped = new List<ItemDefinition>();
        var inventory = sheet.Inventory.ToList();
        var ground = sheet.Ground.ToList();
        switch (item)
        {
            case WeaponDefinition weapon:
            {
                bool shield = Worn(inventory, catalog).Any(a => a.Category == ArmorCategory.Shield);
                var held = WeaponsInHand(sheet, catalog);
                // Two-weapon fighting: a Light weapon drawn next to a Light weapon in hand, the other hand free.
                var kept = !shield && !HeldGear(inventory, catalog).Any() && weapon.Has(WeaponProperty.Light)
                    && held.FirstOrDefault(w => w.Has(WeaponProperty.Light)) is { } light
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
            default:
                // Held gear: weapons are put away, the last drawn first, until it fits; the shield stays.
                foreach (var weapon in WeaponsInHand(sheet with { Inventory = inventory }, catalog).Reverse())
                {
                    if (HandsOf(item) <= FreeHands(inventory, catalog))
                        break;
                    inventory = Move(inventory, weapon.Id, equipped: false);
                    removed.Add(weapon);
                }
                break;
        }
        // Still short of hands: the gear held goes, a light source set down lit on the ground.
        foreach (var other in HeldGear(inventory, catalog).ToList())
        {
            if (HandsOf(item) <= FreeHands(inventory, catalog))
                break;
            if (Vision.IsLightSource(other))
            {
                (inventory, ground) = (Take(inventory, other.Id, equipped: true), Put(ground, other.Id));
                dropped.Add(other);
            }
            else
            {
                inventory = Move(inventory, other.Id, equipped: false);
                removed.Add(other);
            }
        }
        inventory = Move(inventory, item.Id, equipped: true);
        var note = LocalizedText.Create(l =>
        {
            var text = item is WeaponDefinition || IsHeldGear(item)
                ? InHand(item)[l].TrimEnd('.')
                : l.Pick($"{item.Name[l]} équipé", $"{item.Name[l]} equipped");
            if (removed.Count > 0)
                text += l.Pick(" (rangé : ", " (put away: ") + string.Join(", ", removed.Select(r => r.Name[l])) + ")";
            if (dropped.Count > 0)
                text += l.Pick(" (posé au sol, allumé : ", " (set down on the ground, lit: ") + string.Join(", ", dropped.Select(r => r.Name[l])) + ")";
            return text + ".";
        });
        return (sheet with { Inventory = inventory, Ground = ground, GroundPlace = ground.Count == 0 ? null : sheet.GroundPlace }, note);
    }

    /// <summary>
    /// Puts away (weapon) or removes (armor, shield, story item) one equipped <paramref name="name"/>; a light source held is
    /// set down on the ground, still lit (<see cref="Drop"/>).
    /// </summary>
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
        if (Vision.IsLightSource(item))
            return Drop(sheet, catalog, item.Id);
        sheet = sheet with { Inventory = Move(sheet.Inventory.ToList(), item.Id, equipped: false) };
        return (sheet, LocalizedText.Create(l => item is WeaponDefinition || IsHeldGear(item)
            ? l.Pick($"{item.Name[l]} rangé.", $"{item.Name[l]} put away.")
            : l.Pick($"{item.Name[l]} retiré.", $"{item.Name[l]} removed.")));
    }

    /// <summary>
    /// Sets down on the ground one held item (a torch, a lantern): a light source stays lit there and keeps lighting around
    /// the character until they pick it up (<see cref="PickUp"/>) or leave the place. Costs nothing in a fight.
    /// </summary>
    public static (CharacterSheet Sheet, LocalizedText Note) Drop(CharacterSheet sheet, RulesCatalog catalog, string name)
    {
        var item = FindOwned(sheet, catalog, name) ?? throw NotOwned(sheet, name);
        if (!IsHeldGear(item) || !sheet.Inventory.Any(e => e.ItemId == item.Id && e.Equipped))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"On ne pose au sol que ce que l’on tient en main (torche, lanterne…) : {item.Name[l]} n’en est pas.",
                $"Only what is held in hand (a torch, a lantern…) is set down: {item.Name[l]} is not.")));
        sheet = sheet with { Inventory = Take(sheet.Inventory.ToList(), item.Id, equipped: true), Ground = Put(sheet.Ground.ToList(), item.Id) };
        return (sheet, LocalizedText.Create(l => Vision.IsLightSource(item)
            ? l.Pick($"{item.Name[l]} posée au sol, allumée : elle éclaire toujours les alentours.", $"{item.Name[l]} set down on the ground, lit: it still lights the surroundings.")
            : l.Pick($"{item.Name[l]} posé au sol.", $"{item.Name[l]} set down on the ground.")));
    }

    /// <summary>
    /// Picks up an item lying at the character's feet: in hand (<paramref name="inHand"/>; out of fights making room, in a fight
    /// <paramref name="freeHandsOnly"/>), else into the pack — a light source put out.
    /// </summary>
    public static (CharacterSheet Sheet, LocalizedText Note) PickUp(CharacterSheet sheet, RulesCatalog catalog, string name, bool inHand, bool freeHandsOnly = false)
    {
        var item = FindOnGround(sheet, catalog, name) ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick(
            $"Rien de tel au sol : « {name} »." + GroundList(sheet, catalog, l), $"Nothing like that on the ground: \"{name}\"." + GroundList(sheet, catalog, l))));
        if (inHand && freeHandsOnly)
            EnsureFreeHands(sheet, catalog, item);
        var ground = Take(sheet.Ground.ToList(), item.Id, equipped: false);
        sheet = sheet with { Ground = ground, GroundPlace = ground.Count == 0 ? null : sheet.GroundPlace, Inventory = Put(sheet.Inventory.ToList(), item.Id) };
        if (!inHand || !IsEquippable(item))
            return (sheet, LocalizedText.Create(l => Vision.IsLightSource(item)
                ? l.Pick($"{item.Name[l]} éteinte et rangée dans le sac.", $"{item.Name[l]} put out and stowed in the pack.")
                : l.Pick($"{item.Name[l]} ramassé et rangé dans le sac.", $"{item.Name[l]} picked up and stowed in the pack.")));
        if (freeHandsOnly)
        {
            sheet = sheet with { Inventory = Move(sheet.Inventory.ToList(), item.Id, equipped: true) };
            return (sheet, LocalizedText.Create(l => l.Pick("Ramassée : ", "Picked up: ") + InHand(item)[l]));
        }
        var (equipped, note) = EquipOwned(sheet, catalog, item);
        return (equipped, LocalizedText.Create(l => l.Pick("Ramassée : ", "Picked up: ") + note[l]));
    }

    /// <summary>" Au sol : Torche." or "".</summary>
    private static string GroundList(CharacterSheet sheet, RulesCatalog catalog, Language l) => sheet.Ground.Count == 0 ? ""
        : l.Pick(" Au sol : ", " On the ground: ") + string.Join(", ", sheet.Ground.Select(e => catalog.Items.GetValueOrDefault(e.ItemId)?.Name[l] ?? e.ItemId)) + ".";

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

    /// <summary>
    /// Brings an older sheet to the current one (<see cref="CharacterSheet.CurrentVersion"/>): its best weapon in hand (any
    /// carried weapon could attack before version 1), its timers and lasting conditions on the single clock (version 2).
    /// </summary>
    public static CharacterSheet Upgrade(CharacterSheet sheet, RulesCatalog catalog)
    {
        sheet = sheet.Upgraded();
        if (sheet.SheetVersion >= CharacterSheet.CurrentVersion)
            return sheet;
        if (sheet.SheetVersion < WeaponsInHandVersion)
            sheet = AutoEquipWeapons(sheet, catalog);
        return sheet with { SheetVersion = CharacterSheet.CurrentVersion };
    }

    /// <summary>A catalog item the character owns, by id or by name in either language (case, accents and spacing ignored).</summary>
    public static ItemDefinition? FindOwned(CharacterSheet sheet, RulesCatalog catalog, string name) => Find(sheet.Inventory, catalog, name);

    /// <summary>A catalog item lying on the ground where the character is (<see cref="CharacterSheet.Ground"/>), by id or name.</summary>
    public static ItemDefinition? FindOnGround(CharacterSheet sheet, RulesCatalog catalog, string name) => Find(sheet.Ground, catalog, name);

    private static ItemDefinition? Find(IEnumerable<InventoryEntry> entries, RulesCatalog catalog, string name)
    {
        var key = RulesText.Normalize(name);
        if (key.Length == 0)
            return null;
        var owned = entries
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

    /// <summary>One <paramref name="itemId"/> less: the one in hand, else the one on the ground, else one from the pack.</summary>
    internal static CharacterSheet Remove(CharacterSheet sheet, string itemId)
    {
        if (sheet.Inventory.Any(e => e.ItemId == itemId && e.Equipped))
            return sheet with { Inventory = Take(sheet.Inventory.ToList(), itemId, equipped: true) };
        if (sheet.Ground.Any(e => e.ItemId == itemId))
        {
            var ground = Take(sheet.Ground.ToList(), itemId, equipped: false);
            return sheet with { Ground = ground, GroundPlace = ground.Count == 0 ? null : sheet.GroundPlace };
        }
        return sheet with { Inventory = Take(sheet.Inventory.ToList(), itemId, equipped: false) };
    }

    /// <summary>The item in hand or on the ground, back into the pack (a light source put out); unchanged when it is neither.</summary>
    internal static CharacterSheet Stow(CharacterSheet sheet, string itemId)
    {
        if (sheet.Inventory.Any(e => e.ItemId == itemId && e.Equipped))
            return sheet with { Inventory = Move(sheet.Inventory.ToList(), itemId, equipped: false) };
        if (!sheet.Ground.Any(e => e.ItemId == itemId))
            return sheet;
        var ground = Take(sheet.Ground.ToList(), itemId, equipped: false);
        return sheet with { Ground = ground, GroundPlace = ground.Count == 0 ? null : sheet.GroundPlace, Inventory = Put(sheet.Inventory.ToList(), itemId) };
    }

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

    /// <summary>Removes one unit of <paramref name="itemId"/> from the equipped (or carried) stack.</summary>
    private static List<InventoryEntry> Take(List<InventoryEntry> entries, string itemId, bool equipped)
    {
        var list = entries.ToList();
        int index = list.FindIndex(e => e.ItemId == itemId && e.Equipped == equipped);
        if (index < 0)
            return list;
        if (list[index].Quantity > 1)
            list[index] = list[index] with { Quantity = list[index].Quantity - 1 };
        else
            list.RemoveAt(index);
        return list;
    }

    /// <summary>Adds one unit of <paramref name="itemId"/> to the carried (not equipped) stack.</summary>
    private static List<InventoryEntry> Put(List<InventoryEntry> entries, string itemId)
    {
        var list = entries.ToList();
        int index = list.FindIndex(e => e.ItemId == itemId && !e.Equipped);
        if (index >= 0)
            list[index] = list[index] with { Quantity = list[index].Quantity + 1 };
        else
            list.Add(new InventoryEntry(itemId));
        return list;
    }

    private static Rpg.Core.Dice.DiceExpression DiceExpression(string text) => Rpg.Core.Dice.DiceExpression.Parse(text);

    private static LocalizedException OnlyWeaponsInFight() => new(
        "En combat, seules les armes et les sources de lumière se prennent en main (armures, boucliers et objets s’équipent hors combat).",
        "In a fight, only weapons and light sources can be taken in hand (armor, shields and items are equipped out of fights).");

    private static LocalizedException AlreadyEquipped(LocalizedText name) => new(LocalizedText.Create(l => l.Pick(
        $"{name[l]} est déjà équipé.", $"{name[l]} is already equipped.")));

    private static LocalizedException NotEquipped(LocalizedText name) => new(LocalizedText.Create(l => l.Pick(
        $"{name[l]} n’est pas équipé.", $"{name[l]} is not equipped.")));

    private static LocalizedException NotOwned(CharacterSheet sheet, string name) => new(LocalizedText.Create(l => l.Pick(
        $"{sheet.Name} ne possède pas « {name} ».", $"{sheet.Name} does not own \"{name}\".")));
}
