using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Consumable items (<see cref="ItemDefinition.Use"/>): finding the one the player names, spending a use, the lasting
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
    /// <remarks>An id wins over a name: "chariot" is the Chariot (French « Char »), not the Wagon (French « Chariot »).</remarks>
    public static ItemDefinition? FindInCatalog(RulesCatalog catalog, string name) =>
        catalog.Items.Values.FirstOrDefault(i => i.Id == name || Same(i.Id, name))
        ?? catalog.Items.Values.FirstOrDefault(i => Same(i.Name.French, name) || Same(i.Name.English, name))
        ?? catalog.Items.Values.FirstOrDefault(i => i.Aliases.Any(a => Same(a, name)));

    /// <summary>The carried consumables, with their quantity.</summary>
    public static IReadOnlyList<(ItemDefinition Item, int Quantity)> Carried(CharacterSheet sheet, RulesCatalog catalog) => sheet.Inventory
        .GroupBy(e => e.ItemId)
        .Select(g => (Item: catalog.Items.GetValueOrDefault(g.Key) as ItemDefinition, Quantity: g.Sum(e => e.Quantity)))
        .Where(c => c.Item?.Use is not null)
        .Select(c => (c.Item!, c.Quantity))
        .ToList();

    /// <summary>
    /// A carried consumable by id, name, alias, or a unique start of its name ("potion"); throws a <see cref="LocalizedException"/>
    /// naming what the character carries otherwise.
    /// </summary>
    public static ItemDefinition Find(CharacterSheet sheet, RulesCatalog catalog, string name)
    {
        var carried = Carried(sheet, catalog).Select(c => c.Item).ToList();
        var item = FindInCatalog(catalog, name);
        if (item is not null && carried.Contains(item))
            return item;
        // "flûte": a carried item starting so (Pipes of Haunting) before the catalog's other one (a Flute); "gemme élémentaire":
        // the carried Elemental Gem (Blue Sapphire) rather than the plain one.
        if (item is null || !carried.Contains(item))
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
        if (item is not null and not { Use: not null })
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{item.Name[l]} ne s’utilise pas ainsi (pas de consommable).", $"{item.Name[l]} cannot be used that way (not a consumable).")));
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
    public static CharacterSheet Spend(CharacterSheet sheet, ItemDefinition item)
    {
        // An item with charges (Pearl of Power) spends one and stays.
        if (item.Charges > 0)
            return MagicItems.SpendCharge(sheet, item.Id);
        // An item used at will (Broom of Flying) stays as it is.
        if (item.Use is LastingItemUse { Magic: true } or SaveItemUse { Reusable: true })
            return sheet;
        int uses = item.Use?.Uses ?? 1;
        int spent = sheet.ItemUsesSpent.GetValueOrDefault(item.Id) + 1;
        var spentUses = new Dictionary<string, int>(sheet.ItemUsesSpent);
        if (spent < uses)
        {
            spentUses[item.Id] = spent;
            return sheet with { ItemUsesSpent = spentUses };
        }
        return Remove(sheet, item);
    }

    /// <summary>One <paramref name="item"/> leaves the inventory (used up, destroyed), one not equipped first.</summary>
    public static CharacterSheet Remove(CharacterSheet sheet, ItemDefinition item)
    {
        var spentUses = new Dictionary<string, int>(sheet.ItemUsesSpent);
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
    public static int? UsesLeft(CharacterSheet sheet, ItemDefinition item) =>
        item.Use is { Uses: > 1 } use ? use.Uses - sheet.ItemUsesSpent.GetValueOrDefault(item.Id) : null;

    public static bool HasEffect(CharacterSheet sheet, string effect) => sheet.ItemEffects.Contains(effect);

    /// <summary>The injury poison the character's weapon is coated with (<see cref="PoisonItemUse"/>), or null.</summary>
    public static ItemDefinition? CoatedPoison(CharacterSheet sheet, RulesCatalog catalog) =>
        sheet.ItemEffects.Select(e => catalog.Items.GetValueOrDefault(e)).OfType<ItemDefinition>().FirstOrDefault(g => g.Use is PoisonItemUse { Type: PoisonKind.Injury });

    /// <summary>The weapon is coated already: with Basic Poison or an injury poison (one at a time).</summary>
    public static bool IsCoated(CharacterSheet sheet, RulesCatalog catalog) => HasEffect(sheet, WeaponPoisonEffect) || CoatedPoison(sheet, catalog) is not null;

    /// <summary>
    /// A weapon coated with an injury poison: it "remains potent until delivered through a wound or washed off" — kept through
    /// fights and rests until a hit delivers it.
    /// </summary>
    public static CharacterSheet WithCoating(CharacterSheet sheet, ItemDefinition poison) =>
        (sheet with { ItemEffects = sheet.ItemEffects.Contains(poison.Id) ? sheet.ItemEffects : [.. sheet.ItemEffects, poison.Id] })
            .WithEffect(new TimedEffect(TimedEffect.OfItem(poison.Id), EffectEnd.Timer));

    /// <summary>Game minutes an item's effect lasts: Antitoxin 1 hour, a coated weapon's poison 1 minute.</summary>
    public static int EffectMinutes(string effect) => effect == AntitoxinEffect || effect.StartsWith("resistance:", StringComparison.Ordinal) ? 60 : 1;

    /// <summary>The item effect of a Potion of Resistance: "resistance:fire" (read by <c>CharacterEvaluator</c>).</summary>
    public static string ResistanceEffect(DamageType type) => "resistance:" + type.ToString().ToLowerInvariant();

    /// <summary>
    /// Null when <paramref name="item"/> can be used now: an item with charges needs one left (and to be equipped when worn
    /// and attuned when it asks for it); otherwise why not.
    /// </summary>
    public static LocalizedText? CannotUse(CharacterStats stats, ItemDefinition item)
    {
        if (item.Charges > 0 && MagicItems.ChargesLeft(stats.Sheet, item) == 0)
            return item.ChargesRegain is null
                ? LocalizedText.Create(l => l.Pick($"{item.Name[l]} n’a plus de charge.", $"{item.Name[l]} has no charge left."))
                : LocalizedText.Create(l => l.Pick($"{item.Name[l]} n’a plus de charge (elle revient à l’aube).", $"{item.Name[l]} has no charge left (it returns at dawn)."));
        if (item.Attunement && !stats.Attuned.Contains(item))
            return LocalizedText.Create(l => l.Pick($"{item.Name[l]} demande d’être équipé et harmonisé.", $"{item.Name[l]} must be equipped and attuned."));
        return null;
    }

    /// <summary>A potion with a lasting effect drunk (<see cref="LastingItemUse"/>): its grants for its duration, even through a rest.</summary>
    public static CharacterSheet WithLastingEffect(CharacterSheet sheet, ItemDefinition potion) =>
        (sheet with { ItemEffects = sheet.ItemEffects.Contains(potion.Id) ? sheet.ItemEffects : [.. sheet.ItemEffects, potion.Id] })
            .WithEffect(new TimedEffect(TimedEffect.OfItem(potion.Id), EffectEnd.Timer, ((LastingItemUse)potion.Use!).Minutes));

    /// <summary>The Invisible condition of a dust thrown into the air (<see cref="InvisibilityItemUse"/>) for <paramref name="minutes"/>: the item's effect on the clock.</summary>
    public static CharacterSheet WithItemInvisibility(CharacterSheet sheet, ItemDefinition dust, int minutes) =>
        (sheet with { ItemEffects = sheet.ItemEffects.Contains(dust.Id) ? sheet.ItemEffects : [.. sheet.ItemEffects, dust.Id] })
            .WithEffect(new TimedEffect(TimedEffect.OfItem(dust.Id), EffectEnd.Timer, minutes));

    /// <summary>The item whose dust makes the character Invisible now (<see cref="InvisibilityItemUse"/>), or null.</summary>
    public static ItemDefinition? InvisibleBy(CharacterSheet sheet, RulesCatalog catalog) =>
        sheet.ItemEffects.Select(e => catalog.Items.GetValueOrDefault(e)).OfType<ItemDefinition>().FirstOrDefault(g => g.Use is InvisibilityItemUse);

    /// <summary>"Vitesse d’escalade égale à la Vitesse, 1 heure": what a lasting potion gives, for texts.</summary>
    public static string LastingText(LastingItemUse lasting, Language l) =>
        string.Join(l.Pick(" et ", " and "), lasting.Grants.Select(g => GrantText(g, l))) + l.Pick(" pendant ", " for ") + Rpg.Game.World.GameTime.Duration(lasting.Minutes)[l];

    /// <summary>"Thorin boit Potion d’escalade : …", "Thorin utilise Bottes ailées (action Magie) : …", "Thorin s’enduit d’Huile d’insaisissabilité (10 minutes) : …".</summary>
    /// <param name="chargesLeft">The item's charges left once used (Winged Boots).</param>
    public static LocalizedText LastingNote(LocalizedText who, ItemDefinition item, int chargesLeft = 0) => LocalizedText.Create(l =>
    {
        var lasting = (LastingItemUse)item.Use!;
        var effect = LastingText(lasting, l);
        if (lasting.ApplyMinutes > 0)
            return l.Pick($"{who[l]} s’enduit de {item.Name[l]} ({lasting.ApplyMinutes} minutes) : {effect}.", $"{who[l]} applies {item.Name[l]} ({lasting.ApplyMinutes} minutes): {effect}.");
        if (lasting.Magic)
            return l.Pick($"{who[l]} utilise {item.Name[l]} (action Magie) : {effect}", $"{who[l]} uses {item.Name[l]} (Magic action): {effect}")
                + (item.Charges > 0 ? l.Pick($" — {chargesLeft} charge(s) restante(s).", $" — {chargesLeft} charge(s) left.") : ".");
        return l.Pick($"{who[l]} boit {item.Name[l]} : {effect}.", $"{who[l]} drinks {item.Name[l]}: {effect}.");
    });

    /// <summary>A lasting potion's grant, for the sheet's item effects.</summary>
    public static LocalizedText GrantName(Grant grant) => LocalizedText.Create(l => GrantText(grant, l));

    private static string GrantText(Grant grant, Language l) => grant switch
    {
        ClimbSpeedGrant { Feet: null } => l.Pick("Vitesse d’escalade égale à sa Vitesse", "a Climb Speed equal to their Speed"),
        ClimbSpeedGrant c => l.Pick("Vitesse d’escalade de ", "a Climb Speed of ") + RulesText.Distance(c.Feet!.Value, l),
        SwimSpeedGrant { Feet: null } => l.Pick("Vitesse de nage égale à sa Vitesse", "a Swim Speed equal to their Speed"),
        SwimSpeedGrant s => l.Pick("Vitesse de nage de ", "a Swim Speed of ") + RulesText.Distance(s.Feet!.Value, l),
        FlySpeedGrant f => l.Pick("Vitesse de vol de ", "a Fly Speed of ") + RulesText.Distance(f.Feet, l),
        FreedomOfMovementGrant => l.Pick("l’effet de liberté de mouvement (Terrain difficile sans surcoût, ni Vitesse réduite ni état Entravé ou Paralysé par la magie, état Agrippé quitté pour 1,50 m de déplacement)",
            "the effect of Freedom of Movement (no extra cost for Difficult Terrain, no Speed reduced nor Restrained or Paralyzed condition by magic, the Grappled condition ended for 5 feet of movement)"),
        BreathingGrant { Anywhere: true } => l.Pick("respire normalement dans tout environnement", "breathes normally in any environment"),
        BreathingGrant => l.Pick("respire sous l’eau", "breathes underwater"),
        SkillAdvantageGrant s => l.Pick($"Avantage aux tests de {RulesText.Name(s.Skill)[l]}", $"Advantage on {RulesText.Name(s.Skill)[l]} checks"),
        EnlargeGrant => l.Pick("l’effet « agrandissement » d’agrandissement/rapetissement (taille supérieure d’une catégorie, Avantage aux tests et jets de sauvegarde de Force, +1d4 dégâts avec les armes et à mains nues)",
            "the “enlarge” effect of Enlarge/Reduce (one size larger, Advantage on Strength checks and saving throws, +1d4 damage with weapons and Unarmed Strikes)"),
        _ => grant.GetType().Name,
    };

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
    public static LocalizedText Verb(ItemDefinition item) => item.Use switch
    {
        HealItemUse when item.Id == "goodberry" => new("Manger", "Eat"),
        HealItemUse when item.Charges > 0 => new("Utiliser", "Use"),
        LastingItemUse { ApplyMinutes: > 0 } => new("Appliquer", "Apply"),
        LastingItemUse { Magic: true } => new("Utiliser", "Use"),
        HealItemUse or AntitoxinItemUse or ResistanceItemUse or LastingItemUse => new("Boire", "Drink"),
        WeaponPoisonItemUse or PoisonItemUse { Type: PoisonKind.Injury } => new("Enduire son arme", "Coat weapon"),
        PoisonItemUse { Type: PoisonKind.Ingested } => new("Verser", "Pour"),
        PoisonItemUse { Type: PoisonKind.Inhaled } => new("Répandre", "Release"),
        PoisonItemUse => new("Appliquer", "Apply"),
        ThrownItemUse => new("Lancer", "Throw"),
        ScrollItemUse => new("Lire", "Read"),
        SaveItemUse { Utilize: true } => new("Lancer en l’air", "Throw into the air"),
        SummonItemUse { Utilize: true } => new("Briser", "Break"),
        InvisibilityItemUse => new("Lancer en l’air", "Throw into the air"),
        CallItemUse => new("Jouer", "Play"),
        _ => new("Utiliser", "Use"),
    };

    /// <summary>What the item does, starting with what using it spends (hints of buttons, GM reports).</summary>
    public static LocalizedText Summary(ItemDefinition item) => LocalizedText.Create(l => item.Use switch
    {
        HealItemUse heal when item.Charges > 0 => l.Pick($"Action Magie : récupère {heal.Dice} PV, une fois par aube", $"Magic action: regain {heal.Dice} HP, once per dawn"),
        HealItemUse heal => l.Pick($"Action Bonus : récupère {heal.Dice} PV", $"Bonus Action: regain {heal.Dice} HP"),
        LastingItemUse { ApplyMinutes: > 0 } lasting => l.Pick($"{lasting.ApplyMinutes} minutes pour l’appliquer, hors combat : ", $"{lasting.ApplyMinutes} minutes to apply, outside fights: ") + LastingText(lasting, l)
            + (lasting.Poured is not null ? l.Pick(" ; en combat, versée au sol (action Magie) : l’effet de graisse sur les adversaires au contact", "; in a fight, poured on the ground (Magic action): the effect of Grease on the enemies in melee") : ""),
        LastingItemUse { Magic: true } lasting => l.Pick("Action Magie", "Magic action") + (item.Charges > 0 ? l.Pick(", une charge", ", one charge") : "") + l.Pick(" : ", ": ") + LastingText(lasting, l),
        LastingItemUse lasting => l.Pick("Action Bonus : ", "Bonus Action: ") + LastingText(lasting, l),
        SpellSlotItemUse slot => l.Pick($"Action Magie : regagne un emplacement de sort dépensé du niveau {slot.MaxLevel} ou moins, une fois par aube",
            $"Magic action: regain one expended spell slot of level {slot.MaxLevel} or lower, once per dawn"),
        ResistanceItemUse resist => l.Pick($"Action Bonus : Résistance aux dégâts {RulesText.Name(resist.DamageType)[l].ToLowerInvariant()} pendant 1 heure",
            $"Bonus Action: Resistance to {RulesText.Name(resist.DamageType)[l]} damage for 1 hour"),
        SpellItemUse { OncePerDawn: true } => l.Pick("Lance chacun des sorts de l’objet une fois par aube", "Casts each of the item’s spells once per dawn"),
        SpellItemUse when item.Charges == 0 => l.Pick("Lance le sort de l’objet à volonté", "Casts the item’s spell at will"),
        SpellItemUse wand => l.Pick("Une charge : lance le sort de l’objet", "One charge: casts the item’s spell"),
        AntitoxinItemUse => l.Pick("Action Bonus : Avantage aux jets de sauvegarde contre l’état Empoisonné pendant 1 heure",
            "Bonus Action: Advantage on saving throws against the Poisoned condition for 1 hour"),
        WeaponPoisonItemUse poison => l.Pick($"Action Bonus : le prochain coup perforant ou tranchant de l’arme inflige {poison.Dice} dégâts de poison de plus (1 minute)",
            $"Bonus Action: the weapon’s next Piercing or Slashing hit deals {poison.Dice} more Poison damage (1 minute)"),
        PoisonItemUse { Type: PoisonKind.Injury } injury => l.Pick("Action Bonus : enduit l’arme en main jusqu’à son prochain coup perforant ou tranchant ; la créature touchée : ",
            "Bonus Action: coats the weapon in hand until its next Piercing or Slashing hit; the creature hit: ") + Poisons.Effect(injury)[l],
        PoisonItemUse poison => l.Pick($"Poison ({Poisons.KindName(poison.Type)[l]}), hors combat : ", $"Poison ({Poisons.KindName(poison.Type)[l]}), outside fights: ") + Poisons.Effect(poison)[l],
        ThrownItemUse thrown => l.Pick("Remplace une attaque de l’action Attaque, ", "Replaces one attack of the Attack action, ")
            + RulesText.Distance(thrown.RangeFeet, l) + l.Pick(" : JS de Dextérité (DD 8 + Dex + maîtrise) ou ", ": Dexterity save (DC 8 + Dex + proficiency) or ")
            + ThrownEffect(thrown, l),
        SaveItemUse save => SaveText(item, save, cone: false, l),
        SummonItemUse summon => SummonText(item, summon, l),
        CallItemUse call => CallText(call, l),
        InvisibilityItemUse invisible => l.Pick($"Action Utilisation : vous et chaque créature à {RulesText.Distance(invisible.RadiusFeet, l)} au plus êtes Invisibles pendant {invisible.Minutes} minutes ; l’état prend fin pour une créature dès qu’elle attaque, inflige des dégâts ou lance un sort",
            $"Utilize action: you and each creature within {RulesText.Distance(invisible.RadiusFeet, l)} have the Invisible condition for {invisible.Minutes} minutes; it ends for a creature right after it attacks, deals damage or casts a spell"),
        StabilizeItemUse => l.Pick("Action Utilisation : stabilise une créature inconsciente à 0 point de vie", "Utilize action: stabilizes an Unconscious creature at 0 Hit Points"),
        ScrollItemUse => l.Pick("Temps d’incantation du sort : le lance sans emplacement s’il est sur la liste de sorts du lecteur, puis tombe en poussière",
            "The spell’s casting time: casts it without a spell slot if it is on the reader’s spell list, then crumbles to dust"),
        _ => "",
    });

    /// <summary>What an item forcing a save does, or its Cone (<see cref="SaveItemUse.ConeCharges"/>).</summary>
    public static LocalizedText SaveSummary(ItemDefinition item, bool cone) => LocalizedText.Create(l => SaveText(item, (SaveItemUse)item.Use!, cone, l));

    private static string SaveText(ItemDefinition item, SaveItemUse save, bool cone, Language l)
    {
        var action = save.Utilize ? l.Pick("Action Utilisation", "Utilize action") : l.Pick("Action Magie", "Magic action");
        var cost = cone ? l.Pick($", {save.ConeCharges} charges", $", {save.ConeCharges} charges") : item.Charges > 0 ? l.Pick(", une charge", ", one charge") : "";
        int length = cone ? save.ConeFeet : save.RangeFeet;
        var who = cone || save.Cone ? l.Pick($"chaque adversaire dans un cône de {RulesText.Distance(length, l)}", $"each enemy in a {RulesText.Distance(length, l)} Cone")
            : save.SingleTarget ? l.Pick($"une créature visible à {RulesText.Distance(save.RangeFeet, l)} au plus", $"one creature you can see within {RulesText.Distance(save.RangeFeet, l)}")
            : save.Everyone ? l.Pick($"vous et chaque créature à {RulesText.Distance(save.RangeFeet, l)} au plus, alliés compris", $"you and every creature within {RulesText.Distance(save.RangeFeet, l)}, allies included")
            : l.Pick($"chaque adversaire à {RulesText.Distance(save.RangeFeet, l)} au plus", $"each enemy within {RulesText.Distance(save.RangeFeet, l)}");
        var notes = new List<string>();
        if (save.HalfOnSuccess)
            notes.Add(l.Pick("réussite : la moitié des dégâts", "success: half the damage"));
        if (save.Repeats)
            notes.Add(l.Pick("JS répété à la fin de chacun de ses tours", "save repeated at the end of each of its turns"));
        if (save.Until == ConditionEnd.SourceTurnEnd)
            notes.Add(l.Pick("jusqu’à la fin de votre prochain tour", "until the end of your next turn"));
        if (save.ExplosionDamage is { } explosion)
            notes.Add(l.Pick($"{save.ExplosionPercent} % de chances d’exploser : {explosion.Dice} {RulesText.DamageOf(explosion.Type, l)} à l’utilisateur, objet détruit",
                $"{save.ExplosionPercent}% chance to explode: {explosion.Dice} {RulesText.DamageOf(explosion.Type, l)} to the user, item destroyed"));
        return l.Pick($"{action}{cost} : {who}, JS de {RulesText.Name(save.Ability)[l]} DD {save.Dc} ou ", $"{action}{cost}: {who}, DC {save.Dc} {RulesText.Name(save.Ability)[l]} save or ")
            + SaveFailure(save, l) + (save.Choking ? l.Pick(" et s’asphyxie", " and choking") : "") + (notes.Count > 0 ? $" ({string.Join(l.Pick(" ; ", "; "), notes)})" : "");
    }

    /// <summary>What a failed save brings: "5d8 Thunder damage and Deafened".</summary>
    internal static string SaveFailure(SaveItemUse save, Language l) => string.Join(l.Pick(" et ", " and "), new[]
    {
        save.Damage is { } damage ? $"{damage.Dice} {RulesText.DamageOf(damage.Type, l)}" : null,
        save.Condition is { } condition ? RulesText.Name(condition)[l] : null,
    }.OfType<string>());

    private static string SummonText(ItemDefinition item, SummonItemUse summon, Language l)
    {
        var action = summon.Utilize ? l.Pick("Action Utilisation", "Utilize action") : l.Pick("Action Magie", "Magic action");
        var cost = item.Charges > 0 ? l.Pick(", une charge", ", one charge") : "";
        var monsters = Content.ContentLoader.LoadSrd().Monsters;
        var creature = summon.Creatures.Count == 1 ? monsters[summon.Creatures[0]].Name[l]
            : l.Pick($"une créature tirée au 1d{summon.Creatures.Count} (", $"a creature rolled on 1d{summon.Creatures.Count} (")
                + string.Join(", ", summon.Creatures.Select(m => monsters[m].Name[l])) + ")";
        var returns = summon.Returns ? l.Pick(" ; l’objet revient s’il survit, détruit s’il meurt", "; the item comes back if it survives, destroyed if it dies") : "";
        return l.Pick($"{action}{cost} : invoque {creature}, qui combat aux côtés du groupe et agit après vous jusqu’à la fin du combat{returns}",
            $"{action}{cost}: summons {creature}, fighting at the party’s side and acting after you until the end of the fight{returns}");
    }

    private static string CallText(CallItemUse call, Language l)
    {
        var monsters = Content.ContentLoader.LoadSrd().Monsters;
        var creature = monsters[call.Creature].Name[l];
        var indifferent = call.Indifferent.Count == 0 ? "" : l.Pick(" ; ", "; ") + string.Join(l.Pick(" et ", " and "), call.Indifferent.Select(m => monsters[m].Name[l]))
            + l.Pick(" vous sont Indifférents tant que vous ne les menacez pas", " are Indifferent to you unless you threaten them");
        return l.Pick($"Action Magie pour en jouer, action Bonus pour dépenser 1 à {call.MaxCharges} charges : une {creature} par charge, JS de {RulesText.Name(call.Ability)[l]} DD {call.Dc} ou elle combat à vos côtés tant que vous jouez à chaque round{indifferent}",
            $"Magic action to play, Bonus Action to spend 1 to {call.MaxCharges} charges: one {creature} per charge, DC {call.Dc} {RulesText.Name(call.Ability)[l]} save or it fights at your side while you play each round{indifferent}");
    }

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
        "Construct" => new("Artificiel", "Construct"),
        "Elemental" => new("Élémentaire", "Elemental"),
        "Ooze" => new("Vase", "Ooze"),
        "Plant" => new("Plante", "Plant"),
        "Aberration" => new("Aberration", "Aberration"),
        "Celestial" => new("Céleste", "Celestial"),
        "Dragon" => new("Dragon", "Dragon"),
        "Fey" => new("Fée", "Fey"),
        "Giant" => new("Géant", "Giant"),
        "Monstrosity" => new("Monstruosité", "Monstrosity"),
        _ => LocalizedText.Invariant(type),
    };

    private static bool Same(string a, string b) => RulesText.Normalize(a) == RulesText.Normalize(b);
}
