using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Weapons and armor eaten away by a monster (an ooze's Corrosive Form, a rust monster's Antennae): a cumulative penalty per
/// item id (<see cref="CharacterSheet.Corrosion"/>) to the weapon's attack rolls or to the AC the armor offers, until Mending
/// removes it; a weapon is destroyed at -5, armor when its AC reaches 10 (a shield when it offers nothing more).
/// Simplification: the penalty is the item id's, shared by every copy of it the character owns.
/// </summary>
public static class Corrosion
{
    /// <summary>A weapon is destroyed when its penalty reaches -5.</summary>
    public const int WeaponLimit = 5;

    /// <summary>
    /// Weapons and armor made without metal (the game's rule: the SRD does not say what each item is made of): wooden,
    /// leather or cloth ones. Everything else counts as metal for a rust monster.
    /// </summary>
    private static readonly HashSet<string> NonMetal =
    [
        "club", "greatclub", "quarterstaff", "arcane-focus-staff", "druidic-focus-staff", "sling", "shortbow", "longbow", "blowgun", "whip",
        "padded-armor", "leather-armor", "studded-leather-armor", "hide-armor",
    ];

    /// <summary>The penalty of <paramref name="itemId"/> on the sheet (0: intact).</summary>
    public static int Of(CharacterSheet sheet, string itemId) => sheet.Corrosion.GetValueOrDefault(itemId);

    /// <summary>A nonmagical weapon or armor (made of metal when <paramref name="metalOnly"/>): what corrosion can eat.</summary>
    public static bool Corrodible(ItemDefinition item, bool metalOnly) =>
        item is WeaponDefinition or ArmorDefinition && item.Rarity is null && (item as WeaponDefinition)?.MagicBonus is null or 0
        && (!metalOnly || !NonMetal.Contains((item as WeaponDefinition)?.Kind ?? item.Id));

    /// <summary>"-2 (corrodé)" as the source of a modifier.</summary>
    public static LocalizedText Label(ItemDefinition item) => LocalizedText.Create(l => item.Name[l] + l.Pick(" corrodé", " corroded"));

    /// <summary>
    /// <paramref name="item"/> takes a -1 penalty more; destroyed (one copy removed from the inventory) when it reaches its
    /// limit. The text says what happened, for the log.
    /// </summary>
    public static (CharacterSheet Sheet, LocalizedText Text, bool Destroyed) Corrode(CharacterSheet sheet, ItemDefinition item)
    {
        int penalty = Of(sheet, item.Id) + 1;
        bool destroyed = item switch
        {
            ArmorDefinition { Category: ArmorCategory.Shield } shield => shield.ArmorClass - penalty <= 0,
            ArmorDefinition armor => armor.ArmorClass - penalty <= 10,
            _ => penalty >= WeaponLimit,
        };
        var corrosion = new Dictionary<string, int>(sheet.Corrosion);
        if (destroyed)
        {
            corrosion.Remove(item.Id);
            sheet = Equipment.Remove(sheet with { Corrosion = corrosion }, item.Id);
            return (sheet, LocalizedText.Create(l => l.Pick($"{item.Name[l]} est détruit.", $"{item.Name[l]} is destroyed.")), true);
        }
        corrosion[item.Id] = penalty;
        var what = item is ArmorDefinition ? new LocalizedText("à la CA", "to AC") : new LocalizedText("aux jets d’attaque", "to attack rolls");
        return (sheet with { Corrosion = corrosion },
            LocalizedText.Create(l => l.Pick($"{item.Name[l]} est rongé : −{penalty} {what[l]}.", $"{item.Name[l]} is eaten away: −{penalty} {what[l]}.")), false);
    }

    /// <summary>Mending removes the penalty of the item named <paramref name="itemId"/>; null when it had none.</summary>
    public static CharacterSheet? Mend(CharacterSheet sheet, string itemId)
    {
        if (Of(sheet, itemId) == 0)
            return null;
        var corrosion = new Dictionary<string, int>(sheet.Corrosion);
        corrosion.Remove(itemId);
        return sheet with { Corrosion = corrosion };
    }
}
