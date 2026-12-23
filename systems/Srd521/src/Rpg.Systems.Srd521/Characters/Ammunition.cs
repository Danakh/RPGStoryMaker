using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// SRD 5.2.1 "Ammunition" and "Thrown" weapon properties: each attack with an Ammunition weapon expends one piece of
/// ammunition; after the fight, a minute is enough to recover half of it (rounded down), the rest is lost. A thrown weapon
/// leaves the hand and is picked up after the fight. An item of ammunition holds several pieces ("Arrows (20)":
/// <see cref="GearDefinition.Pieces"/>); those already shot from the item being used are in
/// <see cref="CharacterSheet.ItemUsesSpent"/>, like the uses of a Healer's Kit.
/// </summary>
public static partial class Ammunition
{
    /// <summary>Key of a thrown weapon in <see cref="CharacterSheet.SpentInFight"/>.</summary>
    private const string ThrownPrefix = "thrown:";

    /// <summary>Pieces of the ammunition the character still has, all items together.</summary>
    public static int Left(CharacterSheet sheet, GearDefinition ammunition) =>
        sheet.Inventory.Where(e => e.ItemId == ammunition.Id).Sum(e => e.Quantity) * ammunition.Pieces - sheet.ItemUsesSpent.GetValueOrDefault(ammunition.Id);

    /// <summary>The ammunition item <paramref name="item"/> is, or null.</summary>
    public static GearDefinition? Of(ItemDefinition? item) => item is GearDefinition { Pieces: > 0 } ammunition ? ammunition : null;

    /// <summary>
    /// The ammunition <paramref name="weapon"/> shoots with the pieces the character carries: the magic one with the highest
    /// bonus ("Ammunition, +1, +2, or +3") before the ordinary one (the game's rule: the best piece is nocked first). Null
    /// when the character carries no piece for it, which hides the weapon's ranged attack.
    /// </summary>
    public static GearDefinition? Loaded(CharacterSheet sheet, RulesCatalog catalog, WeaponDefinition weapon)
    {
        if (weapon.AmmunitionId is not { } id)
            return null;
        return sheet.Inventory.Select(e => catalog.Items.GetValueOrDefault(e.ItemId)).OfType<GearDefinition>()
            .Where(a => (a.Id == id || a.AmmunitionFor == id) && a.OnHit.Count == 0 && Left(sheet, a) > 0)
            .OrderByDescending(a => a.MagicBonus).ThenBy(a => a.Id, StringComparer.Ordinal).FirstOrDefault();
    }

    /// <summary>
    /// The pieces carried for <paramref name="weapon"/> that do more than a bonus (Ammunition of Slaying): never nocked by
    /// themselves (<see cref="Loaded"/>), each is an attack of its own that the archer chooses.
    /// </summary>
    public static IReadOnlyList<GearDefinition> Special(CharacterSheet sheet, RulesCatalog catalog, WeaponDefinition weapon) =>
        weapon.AmmunitionId is not { } id ? []
        : [.. sheet.Inventory.Select(e => catalog.Items.GetValueOrDefault(e.ItemId)).OfType<GearDefinition>().Distinct()
            .Where(a => a.AmmunitionFor == id && a.OnHit.Count > 0 && Left(sheet, a) > 0)];

    /// <summary>
    /// How many pieces a quantity named in the story means: "Flèches (20)" ×1 (the item's full name) is a bundle of 20,
    /// "flèches" ×12 (an alias: the pieces) twelve arrows.
    /// </summary>
    public static int PiecesNamed(GearDefinition ammunition, string name, int quantity) =>
        RulesText.Normalize(name) == RulesText.Normalize(ammunition.Name.French) || RulesText.Normalize(name) == RulesText.Normalize(ammunition.Name.English)
            || name == ammunition.Id
            ? quantity * ammunition.Pieces
            : quantity;

    /// <summary>The name of the pieces, without the count of the bundle: "Flèches (20)" → "Flèches".</summary>
    public static LocalizedText PieceName(GearDefinition ammunition) => LocalizedText.Create(l => BundleCount().Replace(ammunition.Name[l], ""));

    [System.Text.RegularExpressions.GeneratedRegex(@"\s*\(\d+\)\s*$")]
    private static partial System.Text.RegularExpressions.Regex BundleCount();

    /// <summary>The sheet holding <paramref name="pieces"/> more (or fewer, when negative) pieces of the ammunition, in full bundles and the one being used.</summary>
    public static CharacterSheet AddPieces(CharacterSheet sheet, GearDefinition ammunition, int pieces)
    {
        int total = Math.Max(0, Left(sheet, ammunition) + pieces);
        int bundles = (total + ammunition.Pieces - 1) / ammunition.Pieces;
        var inventory = sheet.Inventory.ToList();
        int first = inventory.FindIndex(e => e.ItemId == ammunition.Id);
        inventory.RemoveAll(e => e.ItemId == ammunition.Id);
        if (bundles > 0)
            inventory.Insert(first < 0 ? inventory.Count : Math.Min(first, inventory.Count), new InventoryEntry(ammunition.Id, bundles));
        return WithSpent(sheet with { Inventory = inventory }, ammunition.Id, bundles * ammunition.Pieces - total);
    }

    /// <summary>The sheet once <paramref name="option"/> was used for an attack: one piece of ammunition less, or the thrown weapon gone from the hand.</summary>
    public static CharacterSheet Spend(CharacterSheet sheet, RulesCatalog catalog, AttackOption option)
    {
        if (option.AmmunitionId is { } id && catalog.Items.GetValueOrDefault(id) is GearDefinition { Pieces: > 0 } ammunition
            && sheet.Inventory.Any(e => e.ItemId == id))
        {
            int spent = sheet.ItemUsesSpent.GetValueOrDefault(id) + 1;
            if (spent >= ammunition.Pieces)
            {
                sheet = Equipment.Remove(sheet, id);
                spent = 0;
            }
            return WithSpent(sheet, id, spent) with { SpentInFight = Counted(sheet.SpentInFight, id, 1) };
        }
        if (option.ThrownWeaponId is { } weapon && sheet.Inventory.Any(e => e.ItemId == weapon && e.Equipped))
            return Equipment.Remove(sheet, weapon) with { SpentInFight = Counted(sheet.SpentInFight, ThrownPrefix + weapon, 1) };
        return sheet;
    }

    /// <summary>A piece of ammunition shot in this fight is destroyed (an ooze's Corrosive Form): it can't be recovered.</summary>
    public static CharacterSheet Destroy(CharacterSheet sheet, string ammunitionId)
    {
        int shot = sheet.SpentInFight.GetValueOrDefault(ammunitionId);
        if (shot == 0)
            return sheet;
        var spent = new Dictionary<string, int>(sheet.SpentInFight);
        if (shot == 1)
            spent.Remove(ammunitionId);
        else
            spent[ammunitionId] = shot - 1;
        return sheet with { SpentInFight = spent };
    }

    /// <summary>
    /// The fight is over: when the character can search the place (<paramref name="heldTheField"/>), half the ammunition shot
    /// (rounded down) and every weapon thrown come back — a weapon in hand again when the hands are empty —; otherwise all of
    /// it is lost. Returns the sheet and what to tell the player and the GM (null when nothing was shot or thrown).
    /// </summary>
    public static (CharacterSheet Sheet, LocalizedText? Note) Recover(CharacterSheet sheet, RulesCatalog catalog, bool heldTheField)
    {
        if (sheet.SpentInFight.Count == 0)
            return (sheet, null);
        var spent = sheet.SpentInFight;
        sheet = sheet with { SpentInFight = new Dictionary<string, int>() };
        var parts = new List<LocalizedText>();
        foreach (var (key, count) in spent.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            bool thrown = key.StartsWith(ThrownPrefix, StringComparison.Ordinal);
            var id = thrown ? key[ThrownPrefix.Length..] : key;
            if (catalog.Items.GetValueOrDefault(id) is not { } item)
                continue;
            int back = !heldTheField ? 0 : thrown ? count : count / 2;
            if (thrown)
            {
                for (int i = 0; i < back; i++)
                    sheet = sheet with { Inventory = [.. Stack(sheet.Inventory, id)] };
            }
            else if (back > 0 && item is GearDefinition { Pieces: > 0 } ammunition)
            {
                int left = sheet.ItemUsesSpent.GetValueOrDefault(id) - back;
                // More pieces than the item being used lacks: a full item more.
                while (left < 0)
                {
                    sheet = sheet with { Inventory = [.. Stack(sheet.Inventory, id)] };
                    left += ammunition.Pieces;
                }
                // Nothing left to hold them (the last arrow was shot): they make a new, partly empty item.
                if (!sheet.Inventory.Any(e => e.ItemId == id))
                {
                    sheet = sheet with { Inventory = [.. Stack(sheet.Inventory, id)] };
                    left = ammunition.Pieces - back;
                }
                sheet = WithSpent(sheet, id, left);
            }
            int lost = count - back;
            parts.Add(LocalizedText.Create(l => item.Name[l] + l.Pick(" : ", ": ") + (thrown
                ? back > 0 ? l.Pick($"{back} ramassée(s)", $"{back} picked up") : l.Pick($"{lost} perdue(s)", $"{lost} lost")
                : l.Pick($"{count} tirée(s), {back} récupérée(s)", $"{count} shot, {back} recovered"))));
        }
        if (heldTheField && Equipment.WeaponsInHand(sheet, catalog).Count == 0)
            sheet = Equipment.AutoEquipWeapons(sheet, catalog);
        if (parts.Count == 0)
            return (sheet, null);
        var name = sheet.Name;
        return (sheet, LocalizedText.Create(l => l.Pick($"Munitions et armes lancées de {name} — ", $"{name}’s ammunition and thrown weapons — ")
            + string.Join(l.Pick(" ; ", "; "), parts.Select(p => p[l])) + "."));
    }

    private static CharacterSheet WithSpent(CharacterSheet sheet, string id, int spent)
    {
        var uses = new Dictionary<string, int>(sheet.ItemUsesSpent);
        if (spent > 0)
            uses[id] = spent;
        else
            uses.Remove(id);
        return sheet with { ItemUsesSpent = uses };
    }

    private static Dictionary<string, int> Counted(IReadOnlyDictionary<string, int> counts, string key, int more) =>
        new(counts) { [key] = counts.GetValueOrDefault(key) + more };

    /// <summary>The inventory with one more <paramref name="itemId"/> in the pack.</summary>
    private static IEnumerable<InventoryEntry> Stack(IReadOnlyList<InventoryEntry> inventory, string itemId)
    {
        bool added = false;
        foreach (var entry in inventory)
        {
            if (!added && entry.ItemId == itemId && !entry.Equipped)
            {
                added = true;
                yield return entry with { Quantity = entry.Quantity + 1 };
            }
            else
                yield return entry;
        }
        if (!added)
            yield return new InventoryEntry(itemId);
    }
}
