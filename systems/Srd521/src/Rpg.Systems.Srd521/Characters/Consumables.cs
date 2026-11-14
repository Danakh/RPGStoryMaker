using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Consumable items (<see cref="GearDefinition.Use"/>): finding the one the player names, spending a use, the lasting
/// effects they leave on the sheet (<see cref="CharacterSheet.ItemEffects"/>) and their texts. Shared by the game outside
/// fights (<c>Srd521PlayerCharacter</c>) and by fights (<c>Fight.UseItem</c>, <c>Fight.ThrowItem</c>).
/// </summary>
public static class Consumables
{
    /// <summary>Effect id of Antitoxin on the sheet (Advantage on saves against the Poisoned condition, 1 hour).</summary>
    public const string AntitoxinEffect = "antitoxin";

    /// <summary>Effect id of a weapon coated with Basic Poison (until its hit, the end of the fight or a rest).</summary>
    public const string WeaponPoisonEffect = "basic-poison";

    /// <summary>Catalog item by id, name or alias in either language (case, accents and spacing ignored).</summary>
    public static ItemDefinition? FindInCatalog(RulesCatalog catalog, string name) =>
        catalog.Items.Values.FirstOrDefault(i => i.Id == name || Same(i.Id, name) || Same(i.Name.French, name) || Same(i.Name.English, name))
        ?? catalog.Items.Values.FirstOrDefault(i => i.Aliases.Any(a => Same(a, name)));

    /// <summary>The carried consumables, with their quantity.</summary>
    public static IReadOnlyList<(GearDefinition Item, int Quantity)> Carried(CharacterSheet sheet, RulesCatalog catalog) => sheet.Inventory
        .GroupBy(e => e.ItemId)
        .Select(g => (Item: catalog.Items.GetValueOrDefault(g.Key) as GearDefinition, Quantity: g.Sum(e => e.Quantity)))
        .Where(c => c.Item?.Use is not null)
        .Select(c => (c.Item!, c.Quantity))
        .ToList();

    /// <summary>
    /// A carried consumable by id, name, alias, or a unique start of its name ("potion"); throws a <see cref="LocalizedException"/>
    /// naming what the character carries otherwise.
    /// </summary>
    public static GearDefinition Find(CharacterSheet sheet, RulesCatalog catalog, string name)
    {
        var carried = Carried(sheet, catalog).Select(c => c.Item).ToList();
        if (FindInCatalog(catalog, name) is { } item)
        {
            if (carried.Contains(item))
                return (GearDefinition)item;
            if (item is not GearDefinition { Use: not null })
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{item.Name[l]} ne s’utilise pas ainsi (pas de consommable).", $"{item.Name[l]} cannot be used that way (not a consumable).")));
        }
        else
        {
            var key = RulesText.Normalize(name);
            var started = carried.Where(i => key.Length >= 3 && (RulesText.Normalize(i.Name.French).StartsWith(key, StringComparison.Ordinal)
                || RulesText.Normalize(i.Name.English).StartsWith(key, StringComparison.Ordinal)
                || i.Aliases.Any(a => RulesText.Normalize(a).StartsWith(key, StringComparison.Ordinal)))).ToList();
            if (started.Count == 1)
                return started[0];
            // "potion" with two kinds of potions: the weakest first (the one most often meant).
            if (started.Count > 1 && started.All(i => i.Use is HealItemUse))
                return started.MinBy(i => AttackOption.Average(DiceExpression.Parse(((HealItemUse)i.Use!).Dice)))!;
        }
        throw new LocalizedException(LocalizedText.Create(l => l.Pick(
            $"{sheet.Name} n’a pas « {name} » parmi ses consommables ({List(sheet, catalog, l)}).",
            $"{sheet.Name} has no \"{name}\" among their consumables ({List(sheet, catalog, l)}).")));
    }

    /// <summary>"Potion de guérison ×2, Acide" or "aucun".</summary>
    public static string List(CharacterSheet sheet, RulesCatalog catalog, Language l)
    {
        var items = Carried(sheet, catalog).Select(c => c.Quantity > 1 ? $"{c.Item.Name[l]} ×{c.Quantity}" : c.Item.Name[l]).ToList();
        return items.Count == 0 ? l.Pick("aucun", "none") : string.Join(", ", items);
    }

    /// <summary>Spends one use of <paramref name="item"/>: one item is removed once its last use is spent.</summary>
    public static CharacterSheet Spend(CharacterSheet sheet, GearDefinition item)
    {
        int uses = item.Use?.Uses ?? 1;
        int spent = sheet.ItemUsesSpent.GetValueOrDefault(item.Id) + 1;
        var spentUses = new Dictionary<string, int>(sheet.ItemUsesSpent);
        if (spent < uses)
        {
            spentUses[item.Id] = spent;
            return sheet with { ItemUsesSpent = spentUses };
        }
        spentUses.Remove(item.Id);
        var inventory = sheet.Inventory.ToList();
        var entry = inventory.Where(e => e.ItemId == item.Id).OrderBy(e => e.Equipped).First();
        int index = inventory.IndexOf(entry);
        if (entry.Quantity > 1)
            inventory[index] = entry with { Quantity = entry.Quantity - 1 };
        else
            inventory.RemoveAt(index);
        return sheet with { Inventory = inventory, ItemUsesSpent = spentUses };
    }

    /// <summary>Uses left on the item being used, for items with several uses (null otherwise).</summary>
    public static int? UsesLeft(CharacterSheet sheet, GearDefinition item) =>
        item.Use is { Uses: > 1 } use ? use.Uses - sheet.ItemUsesSpent.GetValueOrDefault(item.Id) : null;

    public static bool HasEffect(CharacterSheet sheet, string effect) => sheet.ItemEffects.Contains(effect);

    /// <summary>Game minutes an item's effect lasts: Antitoxin 1 hour, a coated weapon's poison 1 minute.</summary>
    public static int EffectMinutes(string effect) => effect == AntitoxinEffect || effect.StartsWith("resistance:", StringComparison.Ordinal) ? 60 : 1;

    /// <summary>The item effect of a Potion of Resistance: "resistance:fire" (read by <c>CharacterEvaluator</c>).</summary>
    public static string ResistanceEffect(DamageType type) => "resistance:" + type.ToString().ToLowerInvariant();

    /// <summary>The effect starts (again: its duration starts over).</summary>
    public static CharacterSheet WithEffect(CharacterSheet sheet, string effect) =>
        (sheet with { ItemEffects = sheet.ItemEffects.Contains(effect) ? sheet.ItemEffects : [.. sheet.ItemEffects, effect] })
            .WithEffect(new TimedEffect(TimedEffect.OfItem(effect), EffectEnd.Short, EffectMinutes(effect)));

    public static CharacterSheet WithoutEffect(CharacterSheet sheet, string effect) =>
        (sheet with { ItemEffects = sheet.ItemEffects.Where(e => e != effect).ToList() }).WithoutEffect(TimedEffect.OfItem(effect));

    /// <summary>The end of a fight: a coated weapon's poison (1 minute) is gone; Antitoxin (1 hour) lasts.</summary>
    public static CharacterSheet AfterFight(CharacterSheet sheet) => WithoutEffect(sheet, WeaponPoisonEffect);

    /// <summary>Save DC of a thrown consumable: 8 + Dexterity modifier + Proficiency Bonus.</summary>
    public static int ThrowDc(CharacterStats stats) => 8 + stats.AbilityModifier(Ability.Dexterity) + stats.ProficiencyBonus;

    /// <summary>The words of the button or command using the item: "Boire" (potions, Antitoxin), "Manger", "Enduire son arme", "Lancer", "Utiliser".</summary>
    public static LocalizedText Verb(GearDefinition item) => item.Use switch
    {
        HealItemUse when item.Id == "goodberry" => new("Manger", "Eat"),
        HealItemUse or AntitoxinItemUse or ResistanceItemUse => new("Boire", "Drink"),
        WeaponPoisonItemUse => new("Enduire son arme", "Coat weapon"),
        ThrownItemUse => new("Lancer", "Throw"),
        ScrollItemUse => new("Lire", "Read"),
        _ => new("Utiliser", "Use"),
    };

    /// <summary>What the item does, starting with what using it spends (hints of buttons, GM reports).</summary>
    public static LocalizedText Summary(GearDefinition item) => LocalizedText.Create(l => item.Use switch
    {
        HealItemUse heal => l.Pick($"Action Bonus : récupère {heal.Dice} PV", $"Bonus Action: regain {heal.Dice} HP"),
        ResistanceItemUse resist => l.Pick($"Action Bonus : Résistance aux dégâts {RulesText.Name(resist.DamageType)[l].ToLowerInvariant()} pendant 1 heure",
            $"Bonus Action: Resistance to {RulesText.Name(resist.DamageType)[l]} damage for 1 hour"),
        SpellItemUse wand => l.Pick("Une charge : lance le sort de l’objet", "One charge: casts the item’s spell"),
        AntitoxinItemUse => l.Pick("Action Bonus : Avantage aux jets de sauvegarde contre l’état Empoisonné pendant 1 heure",
            "Bonus Action: Advantage on saving throws against the Poisoned condition for 1 hour"),
        WeaponPoisonItemUse poison => l.Pick($"Action Bonus : le prochain coup perforant ou tranchant de l’arme inflige {poison.Dice} dégâts de poison de plus (1 minute)",
            $"Bonus Action: the weapon’s next Piercing or Slashing hit deals {poison.Dice} more Poison damage (1 minute)"),
        ThrownItemUse thrown => l.Pick("Remplace une attaque de l’action Attaque, ", "Replaces one attack of the Attack action, ")
            + RulesText.Distance(thrown.RangeFeet, l) + l.Pick(" : JS de Dextérité (DD 8 + Dex + maîtrise) ou ", ": Dexterity save (DC 8 + Dex + proficiency) or ")
            + ThrownEffect(thrown, l),
        StabilizeItemUse => l.Pick("Action Utilisation : stabilise une créature inconsciente à 0 point de vie", "Utilize action: stabilizes an Unconscious creature at 0 Hit Points"),
        ScrollItemUse => l.Pick("Temps d’incantation du sort : le lance sans emplacement s’il est sur la liste de sorts du lecteur, puis tombe en poussière",
            "The spell’s casting time: casts it without a spell slot if it is on the reader’s spell list, then crumbles to dust"),
        _ => "",
    });

    private static string ThrownEffect(ThrownItemUse thrown, Language l)
    {
        var parts = new List<string>();
        if (thrown.Damage is { } damage)
            parts.Add($"{damage} {RulesText.Name(thrown.DamageType!.Value)[l]}" + (thrown.CreatureTypes.Count > 0
                ? l.Pick(" (seulement ", " (only ") + string.Join(l.Pick(" ou ", " or "), thrown.CreatureTypes.Select(t => CreatureType(t)[l])) + ")"
                : ""));
        if (thrown.Burning)
            parts.Add(l.Pick("prend feu (1d4 feu à chaque tour)", "starts burning (1d4 Fire each turn)"));
        if (thrown.Oil)
            parts.Add(l.Pick("couvert d’huile (+5 dégâts de feu au prochain feu)", "covered in oil (+5 Fire damage from the next fire)"));
        return string.Join(l.Pick(" et ", " and "), parts);
    }

    public static LocalizedText CreatureType(string type) => type switch
    {
        "Undead" => new("Mort-vivant", "Undead"),
        "Fiend" => new("Fiélon", "Fiend"),
        "Humanoid" => new("Humanoïde", "Humanoid"),
        "Beast" => new("Bête", "Beast"),
        _ => LocalizedText.Invariant(type),
    };

    private static bool Same(string a, string b) => RulesText.Normalize(a) == RulesText.Normalize(b);
}
