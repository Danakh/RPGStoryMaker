using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// The Warlock's Pact of the Blade ("Pact of the Blade"): a bond with one melee weapon (<see cref="CharacterSheet.PactWeapon"/>)
/// — one the character owns, or one conjured into their hand (<see cref="CharacterSheet.PactWeaponConjured"/>, gone when the
/// bond ends). Only the bonded weapon gives proficiency and Charisma for its attacks, and Thirsting Blade's second attack.
/// A new bond ends the previous one (a conjured weapon vanishes).
/// </summary>
public static class PactWeapon
{
    /// <summary>Whether <paramref name="weaponId"/> is the bonded weapon of a Warlock with Pact of the Blade.</summary>
    public static bool IsPactWeapon(CharacterStats stats, string? weaponId) =>
        stats.PactOfTheBladeSource is not null && weaponId is not null && stats.Sheet.PactWeapon == weaponId;

    /// <summary>
    /// Bonds with <paramref name="name"/>: a Simple or Martial melee weapon the character owns, else conjured (put in the pack;
    /// in hand when <paramref name="inHand"/>).
    /// </summary>
    public static (CharacterSheet Sheet, LocalizedText Note) Bond(CharacterStats stats, RulesCatalog catalog, string name, bool inHand)
    {
        var sheet = stats.Sheet;
        if (stats.PactOfTheBladeSource is null)
            throw new LocalizedException($"{sheet.Name} n’a pas le Pacte de la lame.", $"{sheet.Name} does not have the Pact of the Blade.");
        if (Consumables.FindInCatalog(catalog, name) is not WeaponDefinition { Ranged: false } weapon)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"« {name} » n’est pas une arme de corps à corps : l’arme de pacte est une arme de corps à corps courante ou de guerre.",
                $"\"{name}\" is not a melee weapon: the pact weapon is a Simple or Martial Melee weapon.")));
        if (sheet.PactWeapon == weapon.Id)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{weapon.Name[l]} est déjà l’arme de pacte.", $"{weapon.Name[l]} is already the pact weapon.")));
        var (unbound, ended) = EndBond(sheet, catalog);
        sheet = unbound;
        bool owned = sheet.Inventory.Any(e => e.ItemId == weapon.Id);
        if (!owned)
        {
            sheet = sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry(weapon.Id)] };
            if (inHand)
                sheet = Equipment.Equip(sheet, catalog, weapon.Id).Sheet;
        }
        sheet = sheet with { PactWeapon = weapon.Id, PactWeaponConjured = !owned };
        return (sheet, LocalizedText.Create(l => (ended is null ? "" : ended[l] + " ")
            + (owned ? l.Pick($"{sheet.Name} se lie à {weapon.Name[l]} : c’est son arme de pacte (maîtrise, Charisme aux jets d’attaque et de dégâts).",
                    $"{sheet.Name} bonds with {weapon.Name[l]}: it is their pact weapon (proficiency, Charisma for attack and damage rolls).")
                : l.Pick($"{sheet.Name} fait apparaître {weapon.Name[l]} dans sa main : son arme de pacte (maîtrise, Charisme aux jets d’attaque et de dégâts).",
                    $"{sheet.Name} conjures {weapon.Name[l]} in their hand: their pact weapon (proficiency, Charisma for attack and damage rolls)."))));
    }

    /// <summary>The bond ends: a conjured weapon disappears. Returns the sheet and what happened (null without a bond).</summary>
    public static (CharacterSheet Sheet, LocalizedText? Note) EndBond(CharacterSheet sheet, RulesCatalog catalog)
    {
        if (sheet.PactWeapon is not { } id)
            return (sheet, null);
        var name = catalog.Items.TryGetValue(id, out var item) ? item.Name : LocalizedText.Invariant(id);
        bool conjured = sheet.PactWeaponConjured;
        sheet = sheet with { PactWeapon = null, PactWeaponConjured = false };
        if (conjured)
            sheet = Equipment.Remove(sheet, id);
        return (sheet, LocalizedText.Create(l => conjured
            ? l.Pick($"{name[l]} (arme de pacte invoquée) disparaît.", $"{name[l]} (conjured pact weapon) disappears.")
            : l.Pick($"Le lien avec {name[l]} prend fin.", $"The bond with {name[l]} ends.")));
    }

    /// <summary>" (arme de pacte)" after the bonded weapon's name; empty otherwise.</summary>
    public static LocalizedText Tag(CharacterSheet sheet, string itemId) =>
        sheet.PactWeapon == itemId ? new LocalizedText(" (arme de pacte)", " (pact weapon)") : LocalizedText.Empty;

    /// <summary>"pacte" / "pact": the words of the command.</summary>
    public static bool IsCommand(string word) => RulesText.Normalize(word) is "pacte" or "pact" or "lier" or "bond";
}
