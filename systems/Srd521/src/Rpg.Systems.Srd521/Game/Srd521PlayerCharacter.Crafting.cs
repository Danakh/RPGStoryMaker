using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using static Rpg.Systems.Srd521.Game.Srd521GameRules;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Crafting outside fights (<see cref="Crafting"/>): the GM's craft action — the engine checks the tool, the proficiency and
/// the money, pays the raw materials, adds the items and makes the days of work pass (<see cref="GmActionApplied.Elapsed"/>).
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    private LocalizedText? PlanCraft(GmAction action, out CraftPlan? plan)
    {
        plan = null;
        if (action.GetText("item") is not { } name)
            return Missing("item");
        if (Sheet.Dead || Sheet.CurrentHitPoints == 0)
            return new($"{Sheet.Name} ne peut pas travailler.", $"{Sheet.Name} cannot work.");
        if (FindCatalogItem(name) is not { } item)
            return LocalizedText.Create(l => l.Pick($"« {name} » n'est pas un objet des règles : rien à fabriquer selon elles (raconte-le, ou give_item pour un objet de l'histoire).",
                $"\"{name}\" is not an item of the rules: nothing to craft by them (narrate it, or give_item for a story item)."));
        try
        {
            var helpers = PartyMembers.Where(m => m != this).Select(m => (m.Sheet.Name, m.Stats()));
            plan = Crafting.Plan(Stats(), catalog, item, action.GetInt("quantity") ?? 1, helpers);
            return null;
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
    }

    private GmActionResult ApplyCraft(GmAction action)
    {
        PlanCraft(action, out var plan);
        Sheet = Sheet with
        {
            Purse = Sheet.Purse - plan!.Materials,
            Inventory = Add(Sheet.Inventory, plan.Item.Id, plan.Quantity),
        };
        var note = plan.Describe(Sheet.Name);
        return new GmActionApplied(LocalizedText.Create(l => note[l] + l.Pick($" Bourse : {Sheet.Purse.Format(l)}.", $" Purse: {Sheet.Purse.Format(l)}.")))
        {
            Elapsed = plan.Minutes,
        };
    }
}
