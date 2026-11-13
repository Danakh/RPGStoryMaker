using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// What a character can make, and what it costs (SRD "Crafting Nonmagical Items", "Brewing Potions of Healing", "Scribing Spell
/// Scrolls"): the tool that crafts the item (<see cref="ToolDefinition.Crafts"/>) and proficiency with it, raw materials worth
/// half the price, a day of 8 hours' work per 10 GP of price — shared with one helper proficient with the tool —; a Potion of
/// Healing with an Herbalism Kit, 25 GP and a day; a Spell Scroll of a prepared spell with proficiency in Arcana or with
/// Calligrapher's Supplies, at the cost and time of its level.
/// </summary>
public static class Crafting
{
    /// <summary>Hours of work in a day of crafting.</summary>
    public const int HoursPerDay = 8;

    /// <summary>The Potion of Healing brewed with an Herbalism Kit ("Brewing Potions of Healing").</summary>
    public const string PotionOfHealing = "potion-of-healing";

    /// <summary>The kit that brews it.</summary>
    public const string HerbalismKit = "herbalism-kit";

    /// <summary>Calligrapher's Supplies: with Arcana, what lets a spellcaster scribe a scroll.</summary>
    public const string CalligraphersSupplies = "calligraphers-supplies";

    /// <summary>Prefix of the generated Spell Scroll items: "spell-scroll-&lt;spell id&gt;".</summary>
    public const string ScrollPrefix = "spell-scroll-";

    /// <summary>The id of the Spell Scroll of <paramref name="spellId"/>.</summary>
    public static string ScrollId(string spellId) => ScrollPrefix + spellId;

    /// <summary>"Spell Scroll Costs": days of work and cost by spell level (cantrip = 0).</summary>
    private static readonly (int Days, int Gp)[] ScrollCosts = [(1, 15), (1, 25), (3, 100), (5, 150), (10, 1000), (25, 1500), (40, 10000), (50, 12500), (60, 15000), (120, 50000)];

    /// <summary>
    /// A Spell Scroll item for each spell (Cantrip and Level 1 at their SRD price, 30 and 50 GP; the SRD prices no higher
    /// scroll: twice its scribing cost).
    /// </summary>
    public static IEnumerable<GearDefinition> ScrollItems(IEnumerable<SpellDefinition> spells) => spells.Select(spell => new GearDefinition
    {
        Id = ScrollId(spell.Id),
        Name = LocalizedText.Create(l => l.Pick($"Parchemin de sort ({spell.Name[l]})", $"Spell Scroll ({spell.Name[l]})")),
        Cost = spell.Level switch { 0 => "30 gp", 1 => "50 gp", var level => $"{ScrollCosts[Math.Min(level, 9)].Gp * 2} gp" },
        Use = new ScrollItemUse(spell.Id),
    });

    /// <summary>The items <paramref name="tool"/> crafts, its categories expanded and its exceptions left out.</summary>
    public static IReadOnlyList<ItemDefinition> Crafts(ToolDefinition tool, RulesCatalog catalog)
    {
        var made = new List<ItemDefinition>();
        var left = tool.Crafts.Where(c => c.StartsWith('-')).Select(c => c[1..]).ToHashSet();
        foreach (var entry in tool.Crafts.Where(c => !c.StartsWith('-')))
        {
            IEnumerable<ItemDefinition> items = entry switch
            {
                "weapons:melee" => catalog.Items.Values.OfType<WeaponDefinition>().Where(w => !w.Ranged),
                "weapons:ranged" => catalog.Items.Values.OfType<WeaponDefinition>().Where(w => w.Ranged),
                "armor:light" => catalog.Items.Values.OfType<ArmorDefinition>().Where(a => a.Category == ArmorCategory.Light),
                "armor:medium" => catalog.Items.Values.OfType<ArmorDefinition>().Where(a => a.Category == ArmorCategory.Medium),
                "armor:heavy" => catalog.Items.Values.OfType<ArmorDefinition>().Where(a => a.Category == ArmorCategory.Heavy),
                _ => catalog.Items.TryGetValue(entry, out var item) ? [item] : [],
            };
            made.AddRange(items.Where(i => !left.Contains(i.Id) && !made.Contains(i)));
        }
        return made;
    }

    /// <summary>Content errors of the tools' craft lists: unknown ids and categories.</summary>
    public static IEnumerable<string> Validate(RulesCatalog catalog)
    {
        string[] categories = ["weapons:melee", "weapons:ranged", "armor:light", "armor:medium", "armor:heavy"];
        foreach (var tool in catalog.Items.Values.OfType<ToolDefinition>())
            foreach (var entry in tool.Crafts)
                if (!categories.Contains(entry) && !catalog.Items.ContainsKey(entry.TrimStart('-')))
                    yield return $"Tool {tool.Id}: unknown item or category \"{entry}\" in \"crafts\".";
    }

    /// <summary>The tools that craft <paramref name="item"/>.</summary>
    public static IEnumerable<ToolDefinition> ToolsFor(ItemDefinition item, RulesCatalog catalog) =>
        catalog.Items.Values.OfType<ToolDefinition>().Where(t => Crafts(t, catalog).Contains(item));

    /// <summary>
    /// What making <paramref name="quantity"/> × <paramref name="item"/> asks of <paramref name="stats"/>' character, with
    /// <paramref name="helpers"/> (the other living members of the party, who may lend a hand when proficient with the tool).
    /// </summary>
    /// <exception cref="LocalizedException">Nothing the character can make: no tool for it, no proficiency, not enough money…</exception>
    public static CraftPlan Plan(CharacterStats stats, RulesCatalog catalog, ItemDefinition item, int quantity, IEnumerable<(string Name, CharacterStats Stats)> helpers)
    {
        var sheet = stats.Sheet;
        quantity = Math.Max(1, quantity);
        CraftPlan plan;
        if (item is GearDefinition { Use: ScrollItemUse scroll })
        {
            var spell = catalog.Spells[scroll.Spell];
            if (!stats.Spells.Any(s => s.Spell.Id == spell.Id))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{sheet.Name} doit avoir préparé {spell.Name[l]} pour l’écrire sur un parchemin.", $"{sheet.Name} must have {spell.Name[l]} prepared to scribe it.")));
            if (!stats.SkillProficiencies.Contains(Skill.Arcana) && !stats.ToolProficiencies.Contains(CalligraphersSupplies))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"Écrire un parchemin de sort demande la maîtrise d’Arcanes ou du {catalog.Items[CalligraphersSupplies].Name[l]}.",
                    $"Scribing a spell scroll requires proficiency in Arcana or with {catalog.Items[CalligraphersSupplies].Name[l]}.")));
            var (days, gp) = ScrollCosts[Math.Min(spell.Level, 9)];
            plan = new CraftPlan(item, quantity, null, null, Money.Gp(gp) * quantity, days * quantity);
        }
        else if (item.Id == PotionOfHealing && stats.ToolProficiencies.Contains(HerbalismKit))
        {
            var kit = (ToolDefinition)catalog.Items[HerbalismKit];
            if (!Owns(sheet, kit.Id))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Il faut un {kit.Name[l]} pour préparer {item.Name[l]}.", $"{kit.Name[l]} is needed to brew {item.Name[l]}.")));
            plan = new CraftPlan(item, quantity, kit, null, Money.Gp(25) * quantity, quantity);
        }
        else
        {
            var tools = ToolsFor(item, catalog).ToList();
            if (tools.Count == 0)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{item.Name[l]} ne se fabrique avec aucun outil connu.", $"{item.Name[l]} is not crafted with any known tool.")));
            var tool = tools.FirstOrDefault(t => stats.ToolProficiencies.Contains(t.Id) && Owns(sheet, t.Id))
                ?? throw new LocalizedException(LocalizedText.Create(l =>
                {
                    var names = string.Join(l.Pick(" ou ", " or "), tools.Select(t => t.Name[l]));
                    return l.Pick($"Fabriquer {item.Name[l]} demande d’avoir et de maîtriser : {names}.", $"Crafting {item.Name[l]} requires owning and being proficient with: {names}.");
                }));
            var price = item.Price * quantity;
            int days = (int)Math.Max(1, Math.Ceiling(price.CopperPieces / 1000.0));
            // One helper proficient with the tool halves the time ("Normally, only one other character can assist you").
            var helper = helpers.FirstOrDefault(h => h.Stats.ToolProficiencies.Contains(tool.Id));
            if (helper.Name is not null)
                days = (days + 1) / 2;
            plan = new CraftPlan(item, quantity, tool, helper.Name, new Money(price.CopperPieces / 2), days);
        }
        if (sheet.Purse.CopperPieces < plan.Materials.CopperPieces)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Matières premières : {plan.Materials.Format(l)}, mais {sheet.Name} n’a que {sheet.Purse.Format(l)}.",
                $"Raw materials: {plan.Materials.Format(l)}, but {sheet.Name} has only {sheet.Purse.Format(l)}.")));
        return plan;
    }

    private static bool Owns(CharacterSheet sheet, string itemId) => sheet.Inventory.Any(e => e.ItemId == itemId);
}

/// <summary>
/// Making <see cref="Quantity"/> × <see cref="Item"/>: with <see cref="Tool"/> (null for a scroll), helped by
/// <see cref="Helper"/>, for <see cref="Materials"/> and <see cref="Days"/> days of 8 hours' work.
/// </summary>
public sealed record CraftPlan(ItemDefinition Item, int Quantity, ToolDefinition? Tool, string? Helper, Money Materials, int Days)
{
    /// <summary>Game minutes from the start to the end of the work: a day of 8 hours' work, then the night, for each day.</summary>
    public int Minutes => (Days - 1) * Rpg.Game.World.GameTime.MinutesPerDay + Crafting.HoursPerDay * 60;

    /// <summary>"Fabrication : 2 × Flèches (20) avec Outils de menuisier, 1 jour de travail, 1 po de matières premières."</summary>
    public LocalizedText Describe(string maker) => LocalizedText.Create(l =>
        l.Pick($"{maker} fabrique ", $"{maker} crafts ") + (Quantity > 1 ? $"{Quantity} × " : "") + Item.Name[l]
        + (Tool is null ? "" : l.Pick($" avec {Tool.Name[l]}", $" with {Tool.Name[l]}"))
        + (Helper is null ? "" : l.Pick($", aidé par {Helper}", $", helped by {Helper}"))
        + l.Pick($" : {Days} jour(s) de travail (8 h par jour), {Materials.Format(l)} de matières premières.", $": {Days} day(s) of work (8 hours a day), {Materials.Format(l)} of raw materials."));
}
