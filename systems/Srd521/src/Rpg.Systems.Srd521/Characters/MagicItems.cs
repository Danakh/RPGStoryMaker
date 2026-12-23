using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Magic items (SRD 5.2.1, "Magic Items"): the +1, +2 and +3 weapons, armor and shields generated from the equipment,
/// charges spent and regained at dawn, wands. The items written by hand are in <c>Content/Data/magic-items/</c>; what an
/// item gives while equipped is its <see cref="ItemDefinition.Grants"/> (<c>CharacterEvaluator</c>).
/// </summary>
public static class MagicItems
{
    /// <summary>"Magic Item Rarities and Values", in GP.</summary>
    public static long Value(Rarity rarity) => rarity switch
    {
        Rarity.Common => 100,
        Rarity.Uncommon => 400,
        Rarity.Rare => 4_000,
        Rarity.VeryRare => 40_000,
        Rarity.Legendary => 200_000,
        _ => 0,
    };

    /// <summary>The id of the +<paramref name="bonus"/> version of a weapon, armor or shield ("longsword-plus-1").</summary>
    public static string PlusId(string baseId, int bonus) => $"{baseId}-plus-{bonus}";

    /// <summary>Whether <paramref name="item"/> is one of the generated +1/+2/+3 versions.</summary>
    public static bool IsGenerated(ItemDefinition item) => item.Id.Contains("-plus-", StringComparison.Ordinal);

    private static readonly LocalizedText WeaponDescription = new(
        "Vous bénéficiez d’un bonus aux jets d’attaque et de dégâts effectués avec cette arme magique. Ce bonus dépend de la rareté de l’arme.",
        "You have a bonus to attack rolls and damage rolls made with this magic weapon. The bonus is determined by the weapon’s rarity.");

    private static readonly LocalizedText ArmorDescription = new(
        "Vous bénéficiez d’un bonus à la classe d’armure tant que vous portez cette armure. Ce bonus dépend de la rareté de l’armure.",
        "You have a bonus to Armor Class while wearing this armor. The bonus is determined by the armor’s rarity.");

    private static readonly LocalizedText ShieldDescription = new(
        "Tant que vous tenez ce bouclier, vous bénéficiez d’un bonus à la classe d’armure qui s’ajoute à celui qu’il confère normalement. Ce bonus dépend de la rareté du bouclier.",
        "While holding this Shield, you have a bonus to Armor Class in addition to the Shield’s normal bonus to AC. The bonus is determined by the Shield’s rarity.");

    private static readonly LocalizedText AmmunitionDescription = new(
        "Vous recevez un bonus aux jets d’attaque et de dégâts effectués avec ces munitions magiques. Ce bonus est déterminé par la rareté du projectile. Dès qu’il touche une cible, le projectile perd ses propriétés magiques. Ces munitions sont généralement trouvées ou vendues par quantités de dix ou vingt. Dix projectiles équivalent en valeur à une potion de même rareté.",
        "You have a bonus to attack rolls and damage rolls made with this piece of magic ammunition. The bonus is determined by the rarity of the ammunition. Once it hits a target, the ammunition is no longer magical. This ammunition is typically found or sold in quantities of ten or twenty pieces. Ten pieces of this ammunition are equivalent in value to a potion of the same rarity.");

    /// <summary>
    /// "Weapon, +1, +2, or +3" (Uncommon, Rare, Very Rare), "Armor, +1, +2, or +3" (Rare, Very Rare, Legendary), "Shield, +1,
    /// +2, or +3" (Uncommon, Rare, Very Rare), "Ammunition, +1, +2, or +3" (Uncommon, Rare, Very Rare): one item per base
    /// weapon, armor, shield and ammunition and per bonus, valued at the rarity's value plus the base item's cost (a bundle of
    /// 20 pieces is worth twice the SRD's ten, so the rarity's value).
    /// </summary>
    public static IEnumerable<ItemDefinition> Variants(IEnumerable<ItemDefinition> items)
    {
        foreach (var item in items)
        {
            if (item is WeaponDefinition { WeaponKind: null } weapon)
                for (int bonus = 1; bonus <= 3; bonus++)
                    yield return weapon with
                    {
                        Id = PlusId(weapon.Id, bonus), Name = Plus(weapon.Name, bonus), MagicBonus = bonus,
                        Rarity = (Rarity)bonus, Cost = Cost(weapon, (Rarity)bonus), Description = WeaponDescription, WeaponKind = weapon.Id, Aliases = [],
                    };
            else if (item is ArmorDefinition { Category: ArmorCategory.Shield } shield)
                for (int bonus = 1; bonus <= 3; bonus++)
                    yield return shield with
                    {
                        Id = PlusId(shield.Id, bonus), Name = Plus(shield.Name, bonus), ArmorClass = shield.ArmorClass + bonus,
                        Rarity = (Rarity)bonus, Cost = Cost(shield, (Rarity)bonus), Description = ShieldDescription, Aliases = [],
                    };
            else if (item is GearDefinition { Pieces: > 0, AmmunitionFor: null } ammunition)
                for (int bonus = 1; bonus <= 3; bonus++)
                    yield return ammunition with
                    {
                        Id = PlusId(ammunition.Id, bonus), Name = Plus(ammunition.Name, bonus), MagicBonus = bonus,
                        Rarity = (Rarity)bonus, Cost = Cost(ammunition, (Rarity)bonus), Description = AmmunitionDescription,
                        AmmunitionFor = ammunition.Id, Aliases = [],
                    };
            else if (item is ArmorDefinition armor)
                for (int bonus = 1; bonus <= 3; bonus++)
                    yield return armor with
                    {
                        Id = PlusId(armor.Id, bonus), Name = Plus(armor.Name, bonus), ArmorClass = armor.ArmorClass + bonus,
                        Rarity = (Rarity)(bonus + 1), Cost = Cost(armor, (Rarity)(bonus + 1)), Description = ArmorDescription, Aliases = [],
                    };
        }
    }

    private static LocalizedText Plus(LocalizedText name, int bonus) => LocalizedText.Create(l => $"{name[l]} +{bonus}");

    private static string Cost(ItemDefinition item, Rarity rarity) => $"{item.Price.CopperPieces / 100 + Value(rarity)} gp";

    /// <summary>Charges left of <paramref name="item"/> on the sheet.</summary>
    public static int ChargesLeft(CharacterSheet sheet, ItemDefinition item) => Math.Max(0, item.Charges - sheet.ItemUsesSpent.GetValueOrDefault(item.Id));

    /// <summary>
    /// A wand (or another item casting <paramref name="spellId"/>) the character carries, with a charge left or casting it at
    /// will (no charges), equipped when it is worn and attuned when it asks for it; null when none.
    /// </summary>
    public static ItemDefinition? WandOf(CharacterStats stats, string spellId)
    {
        var catalog = Content.ContentLoader.LoadSrd();
        return stats.Sheet.Inventory.Where(e => catalog.Items.GetValueOrDefault(e.ItemId) is { Worn: false } || e.Equipped)
            .Select(e => catalog.Items.GetValueOrDefault(e.ItemId))
            .FirstOrDefault(i => i is { Use: SpellItemUse use } && use.Casts(spellId)
                && (use.OncePerDawn ? !stats.Sheet.ItemUsesSpent.ContainsKey(DailyKey(i.Id, spellId)) : i.Charges == 0 || ChargesLeft(stats.Sheet, i) > 0)
                && (!i.Attunement || stats.Attuned.Contains(i)));
    }

    /// <summary>The key of a spell an item casts once per dawn (<see cref="SpellItemUse.OncePerDawn"/>) in <c>CharacterSheet.ItemUsesSpent</c>: "helm-of-telepathy:suggestion".</summary>
    public static string DailyKey(string itemId, string spellId) => $"{itemId}:{spellId}";

    /// <summary>The item whose once-per-dawn spell <paramref name="key"/> stands for (<see cref="DailyKey"/>), or null.</summary>
    private static ItemDefinition? DailyItem(string key, RulesCatalog catalog) =>
        key.IndexOf(':', StringComparison.Ordinal) is > 0 and var at && catalog.Items.GetValueOrDefault(key[..at]) is { } item
            && (item.Use is SpellItemUse { OncePerDawn: true } || item.OnHit.Any(e => e.Daily == key[(at + 1)..])) ? item : null;

    /// <summary>
    /// Pearl of Power (<see cref="SpellSlotItemUse"/>): the highest expended spell slot of <paramref name="maxLevel"/> or lower
    /// is regained; the sheet and its level (null: no such slot expended).
    /// </summary>
    public static (CharacterSheet Sheet, int? Level) RegainSlot(CharacterStats stats, int maxLevel)
    {
        for (int level = Math.Min(maxLevel, stats.SpellSlots.Count); level >= 1; level--)
        {
            var id = CharacterStats.SpellSlotId(level);
            int expended = stats.Sheet.ExpendedUses.GetValueOrDefault(id);
            if (expended == 0)
                continue;
            var uses = new Dictionary<string, int>(stats.Sheet.ExpendedUses);
            if (expended == 1)
                uses.Remove(id);
            else
                uses[id] = expended - 1;
            return (stats.Sheet with { ExpendedUses = uses }, level);
        }
        return (stats.Sheet, null);
    }

    /// <summary>One charge of <paramref name="itemId"/> spent.</summary>
    public static CharacterSheet SpendCharge(CharacterSheet sheet, string itemId) =>
        sheet with { ItemUsesSpent = new Dictionary<string, int>(sheet.ItemUsesSpent) { [itemId] = sheet.ItemUsesSpent.GetValueOrDefault(itemId) + 1 } };

    /// <summary>
    /// At dawn, each item with charges carried regains its <see cref="ItemDefinition.ChargesRegain"/> (up to its maximum);
    /// the sheet and what was regained.
    /// </summary>
    public static (CharacterSheet Sheet, IReadOnlyList<LocalizedText> Notes) Dawn(CharacterSheet sheet, RulesCatalog catalog, IRandomSource random)
    {
        var notes = new List<LocalizedText>();
        // Spells cast once per dawn (Helm of Telepathy), daily properties (Staff of Thunder and Lightning): each can be used again.
        var daily = sheet.ItemUsesSpent.Keys.Where(k => DailyItem(k, catalog) is not null).ToList();
        foreach (var item in daily.Select(k => DailyItem(k, catalog)!).Distinct())
            notes.Add(item.OnHit.Count > 0
                ? LocalizedText.Create(l => l.Pick($"{item.Name[l]} : ses propriétés peuvent de nouveau servir.", $"{item.Name[l]}: its properties can be used again."))
                : LocalizedText.Create(l => l.Pick($"{item.Name[l]} : ses sorts peuvent de nouveau être lancés.", $"{item.Name[l]}: its spells can be cast again.")));
        if (daily.Count > 0)
            sheet = sheet with { ItemUsesSpent = sheet.ItemUsesSpent.Where(e => !daily.Contains(e.Key)).ToDictionary(e => e.Key, e => e.Value) };
        foreach (var item in sheet.Inventory.Select(e => catalog.Items.GetValueOrDefault(e.ItemId)).OfType<ItemDefinition>().Distinct()
            .Where(i => i.Charges > 0 && i.ChargesRegain is not null && sheet.ItemUsesSpent.GetValueOrDefault(i.Id) > 0))
        {
            var roll = new DiceRoller(random).Roll(DiceExpression.Parse(item.ChargesRegain!));
            int spent = sheet.ItemUsesSpent[item.Id];
            int regained = Math.Min(spent, Math.Max(0, roll.Total));
            var spentUses = new Dictionary<string, int>(sheet.ItemUsesSpent);
            if (spent - regained == 0)
                spentUses.Remove(item.Id);
            else
                spentUses[item.Id] = spent - regained;
            sheet = sheet with { ItemUsesSpent = spentUses };
            int left = ChargesLeft(sheet, item);
            notes.Add(LocalizedText.Create(l => l.Pick($"{item.Name[l]} regagne {regained} charge(s) à l’aube ({item.ChargesRegain} : {roll.Total}) — {left}/{item.Charges}.",
                $"{item.Name[l]} regains {regained} charge(s) at dawn ({item.ChargesRegain}: {roll.Total}) — {left}/{item.Charges}.")));
        }
        return (sheet, notes);
    }
}
