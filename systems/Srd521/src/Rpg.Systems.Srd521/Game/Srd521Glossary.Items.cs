using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The items of the catalog as the player browses them: mundane equipment, then the magic items by rarity, each with what
/// it is worth, what it gives while equipped and what using it does. Spell Scrolls are left out: the Spells category
/// already lists what they cast.
/// </summary>
public sealed partial class Srd521Glossary
{
    public const string Items = "items";

    /// <summary>Every item of the catalog but the per-spell Spell Scrolls, the mundane ones first, then by rarity and name.</summary>
    private IEnumerable<ItemDefinition> ListedItems => catalog.Items.Values
        .Where(i => i.Use is not ScrollItemUse)
        .OrderBy(i => i.Rarity is { } rarity ? (int)rarity : -1)
        .ThenBy(i => i.Name.French, StringComparer.Ordinal);

    /// <summary>The heading an item is listed under: its rarity, or mundane equipment.</summary>
    private static LocalizedText Rarity(ItemDefinition item) => item.Rarity is { } rarity
        ? LocalizedText.Create(l => l.Pick($"Objet {RulesText.Name(rarity)[l]}", $"{RulesText.Name(rarity)[l]} item"))
        : L("Équipement ordinaire", "Mundane equipment");

    /// <summary>What kind of item it is, in a word or two (the entry's tag and the start of its line).</summary>
    private static LocalizedText ItemKind(ItemDefinition item) => item switch
    {
        WeaponDefinition { Category: WeaponCategory.Simple } => L("Arme courante", "Simple weapon"),
        WeaponDefinition => L("Arme de guerre", "Martial weapon"),
        ArmorDefinition { Category: ArmorCategory.Shield } => L("Bouclier", "Shield"),
        ArmorDefinition { Category: ArmorCategory.Light } => L("Armure légère", "Light armor"),
        ArmorDefinition { Category: ArmorCategory.Medium } => L("Armure intermédiaire", "Medium armor"),
        ArmorDefinition => L("Armure lourde", "Heavy armor"),
        ToolDefinition => L("Outil", "Tool"),
        PackDefinition => L("Paquetage", "Pack"),
        GearDefinition { Pieces: > 0 } => L("Munitions", "Ammunition"),
        GearDefinition { Vehicle: not null } => L("Véhicule", "Vehicle"),
        GearDefinition { MountCapacity: not null } => L("Monture", "Mount"),
        GearDefinition { Use: PoisonItemUse } => L("Poison", "Poison"),
        { Rarity: not null } => L("Objet merveilleux", "Wondrous item"),
        _ => L("Équipement", "Gear"),
    };

    private static GlossaryEntry ItemEntry(ItemDefinition item)
    {
        var tags = new List<LocalizedText> { ItemKind(item) };
        if (item.Attunement)
            tags.Add(L("Harmonisation requise", "Requires Attunement"));
        return new(item.Id, item.Name, LocalizedText.Create(l => $"{ItemKind(item)[l]}, {item.Price.Format(l)}"), Rarity(item), tags);
    }

    private GlossaryArticle ItemArticle(ItemDefinition item)
    {
        var facts = new List<SheetEntry>
        {
            new(L("Prix", "Price"), LocalizedText.Create(l => item.Price.Format(l))),
            new(L("Poids", "Weight"), LocalizedText.Create(l => item.Weight == 0 ? l.Pick("—", "—") : RulesText.Weight(item.Weight, l))),
        };
        if (item.Rarity is not null)
            facts.Add(new(L("Rareté", "Rarity"), Rarity(item)));
        if (item.Attunement)
            facts.Add(new(L("Harmonisation", "Attunement"), L("requise", "required")));
        if (item.Charges > 0)
            facts.Add(new(L("Charges", "Charges"), LocalizedText.Invariant(item.Charges.ToString()),
                item.ChargesRegain is { } regain ? LocalizedText.Create(l => l.Pick($"{regain} à l’aube", $"{regain} at dawn")) : L("sans recharge", "never regained")));
        facts.AddRange(KindFacts(item));

        var sections = new List<GlossarySection>();
        if (item.Grants.Count > 0)
            sections.Add(new(L("Tant qu’il est équipé", "While equipped"),
                [.. item.Grants.Select(g => new GlossaryItem(LocalizedText.Empty, GrantText(g)))]));
        if (item.Use is { } use)
            sections.Add(new(L("Utilisation", "Using it"),
                [new(Consumables.Verb(item), LocalizedText.Create(l => Consumables.Summary(item)[l] + (use.Uses > 1 ? l.Pick($" ({use.Uses} utilisations)", $" ({use.Uses} uses)") : "")))]));
        if (item is PackDefinition pack)
            sections.Add(new(L("Contenu", "Contents"), [.. pack.Contents.Select(c => new GlossaryItem(
                catalog.Items.TryGetValue(c.ItemId, out var content) ? content.Name : LocalizedText.Invariant(c.ItemId),
                LocalizedText.Invariant($"×{c.Quantity}")))]));
        return new(item.Name, LocalizedText.Create(l => $"{ItemKind(item)[l]}, {Rarity(item)[l].ToLowerInvariant()}"), facts, item.Description, sections);
    }

    /// <summary>
    /// What a grant of an item gives, in a sentence; <c>Consumables.GrantName</c> covers the ones a lasting potion gives
    /// (speeds, breathing, enlarge) and this covers the ones the magic items wear.
    /// </summary>
    private LocalizedText GrantText(Grant grant) => grant switch
    {
        DamageResistanceGrant g => LocalizedText.Create(l => l.Pick($"Résistance aux dégâts {RulesText.DamageOf(g.DamageType, l)}",
            $"Resistance to {RulesText.DamageOf(g.DamageType, l)} damage")),
        ArmorClassBonusGrant g => LocalizedText.Create(l => l.Pick($"+{g.Bonus} à la classe d’armure", $"+{g.Bonus} bonus to Armor Class")),
        UnarmoredArmorClassBonusGrant g => LocalizedText.Create(l => l.Pick($"+{g.Bonus} à la classe d’armure sans armure ni bouclier",
            $"+{g.Bonus} bonus to Armor Class while wearing no armor and using no Shield")),
        UnarmoredBaseArmorClassGrant g => LocalizedText.Create(l => l.Pick($"classe d’armure de base {g.ArmorClass} + Dex sans armure",
            $"base Armor Class {g.ArmorClass} plus Dexterity while wearing no armor")),
        RangedArmorClassBonusGrant g => LocalizedText.Create(l => l.Pick($"+{g.Bonus} à la classe d’armure contre les attaques à distance",
            $"+{g.Bonus} bonus to Armor Class against ranged attack rolls")),
        SavingThrowBonusGrant g => LocalizedText.Create(l => l.Pick($"+{g.Bonus} à tous les jets de sauvegarde", $"+{g.Bonus} bonus to all saving throws")),
        AbilityCheckBonusGrant g => LocalizedText.Create(l => l.Pick($"+{g.Bonus} à tous les tests de caractéristique", $"+{g.Bonus} bonus to all ability checks")),
        SpellcastingBonusGrant g => LocalizedText.Create(l => l.Pick($"+{g.Bonus} aux jets d’attaque de sort", $"+{g.Bonus} bonus to spell attack rolls")
            + (g.SaveDc ? l.Pick(" et au DD des sorts", " and to the spell save DC") : "")),
        MagicSaveAdvantageGrant => L("Avantage aux jets de sauvegarde contre les sorts et autres effets magiques",
            "Advantage on saving throws against spells and other magical effects"),
        DisplacementGrant => L("Désavantage aux jets d’attaque contre soi, jusqu’aux dégâts subis", "Disadvantage on attack rolls against the wearer, until it takes damage"),
        AbilityScoreMinimumGrant g => LocalizedText.Create(l => l.Pick($"{RulesText.Name(g.Ability)[l]} de {g.Score} si elle est inférieure",
            $"{RulesText.Name(g.Ability)[l]} becomes {g.Score} unless it is already higher")),
        AbilityScoreFlatIncreaseGrant g => LocalizedText.Create(l => string.Join(l.Pick(" et ", " and "), g.Abilities.Select(a => RulesText.Name(a)[l]))
            + l.Pick($" +{g.Amount} (maximum {g.Maximum})", $" +{g.Amount} (maximum {g.Maximum})")),
        SaveAdvantageAgainstConditionGrant g => LocalizedText.Create(l => l.Pick($"Avantage aux jets de sauvegarde contre l’état {RulesText.Name(g.Condition)[l]}",
            $"Advantage on saving throws against the {RulesText.Name(g.Condition)[l]} condition")),
        ConditionImmunityGrant g => LocalizedText.Create(l => l.Pick($"Immunité contre l’état {RulesText.Name(g.Condition)[l]}",
            $"Immunity to the {RulesText.Name(g.Condition)[l]} condition")),
        InitiativeAdvantageGrant => L("Avantage aux jets d’Initiative", "Advantage on Initiative rolls"),
        DarkvisionGrant g => LocalizedText.Create(l => l.Pick($"Vision dans le noir {RulesText.Distance(g.Feet, l)}", $"Darkvision {RulesText.Distance(g.Feet, l)}")),
        MinimumSpeedGrant g => LocalizedText.Create(l => l.Pick($"Vitesse d’au moins {RulesText.Distance(g.Feet, l)}", $"a Speed of at least {RulesText.Distance(g.Feet, l)}")),
        RangedWeaponDamageBonusGrant g => LocalizedText.Create(l => l.Pick($"+{g.Bonus} aux dégâts des armes à distance", $"+{g.Bonus} to the damage of ranged weapons")),
        MissileSnaringGrant => L("Réaction pour réduire de 1d10 + Dex les dégâts d’une attaque à distance", "a Reaction to reduce the damage of a ranged attack by 1d10 plus Dexterity"),
        DeathSaveMinimumGrant g => LocalizedText.Create(l => l.Pick($"un jet de sauvegarde contre la mort inférieur à {g.Minimum} compte pour {g.Minimum}",
            $"a Death Saving Throw below {g.Minimum} counts as {g.Minimum}")),
        DoubleHitDieHealingGrant => L("un dé de vie dépensé rend deux fois plus de points de vie", "a Hit Point Die restores twice as many Hit Points"),
        SpellDamageImmunityGrant g => LocalizedText.Create(l => l.Pick($"Immunité aux dégâts de {SpellName(g.Spell)[l]}", $"Immunity to the damage of {SpellName(g.Spell)[l]}")),
        HitPointsPerLevelGrant g => LocalizedText.Create(l => l.Pick($"maximum de points de vie +{g.Amount} par niveau", $"Hit Point maximum +{g.Amount} per level")),
        LanguagesGrant g => LocalizedText.Create(l => l.Pick("comprend et parle ", "understands and speaks ")
            + string.Join(", ", g.Languages.Select(id => catalog.Languages.TryGetValue(id, out var language) ? language.Name[l] : id))),
        ArmorTrainingGrant g => LocalizedText.Create(l => l.Pick("formation aux ", "training with ")
            + string.Join(", ", g.Categories.Select(c => RulesText.Name(c)[l]))),
        WeaponProficiencyGrant g when g.Weapons is { Count: > 0 } weapons => LocalizedText.Create(l => l.Pick("maîtrise de ", "proficiency with ")
            + string.Join(", ", weapons.Select(w => catalog.Items.TryGetValue(w, out var weapon) ? weapon.Name[l] : w))),
        _ => Consumables.GrantName(grant),
    };

    private LocalizedText SpellName(string id) => catalog.Spells.TryGetValue(id, out var spell) ? spell.Name : LocalizedText.Invariant(id);

    /// <summary>The figures that belong to this kind of item: a weapon's damage, an armor's Armor Class, a vehicle's speed…</summary>
    private static IEnumerable<SheetEntry> KindFacts(ItemDefinition item)
    {
        switch (item)
        {
            case WeaponDefinition weapon:
                yield return new(L("Dégâts", "Damage"), LocalizedText.Create(l => $"{weapon.Damage} {RulesText.DamageOf(weapon.DamageType, l)}"
                    + (weapon.VersatileDamage is { } versatile ? l.Pick($" ({versatile} à deux mains)", $" ({versatile} two-handed)") : "")),
                    weapon.MagicBonus > 0 ? LocalizedText.Invariant($"+{weapon.MagicBonus}") : null);
                if (weapon.Properties.Count > 0)
                    yield return new(L("Propriétés", "Properties"), LocalizedText.Create(l => string.Join(", ", weapon.Properties.Select(p => RulesText.Name(p)[l]))));
                if (weapon.Mastery is { } mastery)
                    yield return new(L("Botte d’arme", "Mastery"), RulesText.Name(mastery));
                if (weapon.RangeNormal is { } range)
                    yield return new(L("Portée", "Range"), LocalizedText.Create(l => RulesText.Distance(range, l)
                        + (weapon.RangeLong is { } far ? "/" + RulesText.Distance(far, l) : "")));
                foreach (var extra in weapon.ExtraDamage)
                    yield return new(L("Dégâts supplémentaires", "Extra damage"), LocalizedText.Create(l => extra.Dice
                        + (extra.Type is { } type ? " " + RulesText.DamageOf(type, l) : l.Pick(" du type de l’arme", " of the weapon’s type"))
                        + (extra.Ranged ? l.Pick(", à distance", ", ranged only") : "")),
                        extra.CreatureTypes.Count == 0 ? null
                            : LocalizedText.Create(l => string.Join(l.Pick(" ou ", " or "), extra.CreatureTypes.Select(t => Consumables.CreatureType(t)[l]))));
                if (weapon.BonusAgainst is { } against)
                    yield return new(L("Bonus renforcé", "Higher bonus"), LocalizedText.Invariant($"+{weapon.MagicBonus + against.Bonus}"),
                        LocalizedText.Create(l => string.Join(l.Pick(" ou ", " or "), against.CreatureTypes.Select(t => Consumables.CreatureType(t)[l]))));
                foreach (var effect in weapon.OnHit)
                    yield return new(L("Au toucher", "On a hit"), HitEffectText.Describe(effect), HitEffectText.When(effect));
                break;
            case ArmorDefinition armor:
                yield return new(L("Classe d’armure", "Armor Class"), LocalizedText.Create(l => (armor.Category == ArmorCategory.Shield ? "+" : "") + armor.ArmorClass
                    + (armor.AddDexterity ? l.Pick(" + Dex", " + Dex") : "") + (armor.MaxDexterityBonus is { } cap ? $" (max {cap})" : "")));
                if (armor.StrengthRequirement is { } strength)
                    yield return new(L("Force requise", "Strength"), LocalizedText.Invariant(strength.ToString()));
                if (armor.StealthDisadvantage)
                    yield return new(L("Discrétion", "Stealth"), L("Désavantage", "Disadvantage"));
                break;
            case ToolDefinition tool:
                if (tool.Ability is { } ability)
                    yield return new(L("Caractéristique", "Ability"), RulesText.Name(ability));
                if (tool.Skills.Count > 0)
                    yield return new(L("Compétences", "Skills"), LocalizedText.Create(l => string.Join(", ", tool.Skills.Select(s => RulesText.Name(s)[l]))));
                break;
            case GearDefinition gear:
                if (gear.Pieces > 0)
                    yield return new(L("Pièces", "Pieces"), LocalizedText.Invariant(gear.Pieces.ToString()));
                foreach (var effect in gear.OnHit)
                    yield return new(L("Au toucher", "On a hit"), HitEffectText.Describe(effect), HitEffectText.When(effect));
                if (gear.Hands > 0)
                    yield return new(L("Mains", "Hands"), LocalizedText.Invariant(gear.Hands.ToString()));
                if (gear.Light is { } light)
                    yield return new(L("Lumière", "Light"), LocalizedText.Create(l => l.Pick($"vive {RulesText.Distance(light.Bright, l)}, faible {RulesText.Distance(light.Dim, l)} de plus",
                        $"Bright {RulesText.Distance(light.Bright, l)}, Dim {RulesText.Distance(light.Dim, l)} more")),
                        light.Minutes is { } minutes ? Rpg.Game.World.GameTime.Duration(minutes) : null);
                if (gear.Holds is { } holds)
                    yield return new(L("Contient", "Holds"), LocalizedText.Create(l => RulesText.Weight(holds, l)));
                if (gear.MountCapacity is { } capacity)
                    yield return new(L("Capacité de charge", "Carrying capacity"), LocalizedText.Create(l => RulesText.Weight(capacity, l)));
                if (gear.Vehicle is { } vehicle)
                    // A drawn vehicle has no speed of its own; a large one sails or flies at so many miles per hour (km/h = mph × 1,5).
                    yield return new(L("Véhicule", "Vehicle"), LocalizedText.Create(l => vehicle.Drawn ? l.Pick("tracté", "drawn")
                        : l.Pick($"{(vehicle.Speed ?? 0) * 1.5m:0.##} km/h", $"{vehicle.Speed ?? 0:0.##} mph")),
                        VehicleDetail(vehicle));
                break;
        }
    }

    private static LocalizedText? VehicleDetail(VehicleDefinition vehicle) => LocalizedText.Create(l => string.Join(", ",
        new[]
        {
            vehicle.Crew is { } crew ? l.Pick($"équipage {crew}", $"crew {crew}") : null,
            vehicle.Passengers is { } passengers ? l.Pick($"{passengers} passagers", $"{passengers} passengers") : null,
            vehicle.CargoTons is { } cargo ? l.Pick($"{cargo} tonnes de cargaison", $"{cargo} tons of cargo") : null,
            vehicle.ArmorClass is { } armorClass ? l.Pick($"CA {armorClass}", $"AC {armorClass}") : null,
            vehicle.HitPoints is { } hitPoints ? l.Pick($"{hitPoints} PV", $"{hitPoints} HP") : null,
            vehicle.DamageThreshold is { } threshold ? l.Pick($"seuil de dégâts {threshold}", $"damage threshold {threshold}") : null,
        }.OfType<string>()));
}
