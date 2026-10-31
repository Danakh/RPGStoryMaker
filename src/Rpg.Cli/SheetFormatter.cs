using System.Text;
using Rpg.Rules.Abilities;
using Rpg.Rules.Characters;
using Rpg.Rules.Checks;
using Rpg.Rules.Definitions;
using Rpg.Rules.Dice;
using Rpg.Rules.Text;

namespace Rpg.Cli;

/// <summary>Plain-text renderings of character sheets and d20 test results for the console.</summary>
public static class SheetFormatter
{
    public static string Format(CharacterStats stats, RulesCatalog catalog)
    {
        var sheet = stats.Sheet;
        var sb = new StringBuilder();
        sb.AppendLine($"══ {sheet.Name} ══");
        sb.AppendLine($"{stats.Species.Name} {stats.Class.Name} niveau {stats.Level} — historique {stats.Background.Name}");
        sb.AppendLine($"Taille {RulesText.Name(stats.Size)}, vitesse {RulesText.Distance(stats.Speed)}"
            + (stats.Darkvision > 0 ? $", vision dans le noir {RulesText.Distance(stats.Darkvision)}" : ""));
        sb.AppendLine();

        sb.AppendLine($"PV {sheet.CurrentHitPoints}/{stats.MaxHitPoints}" + (sheet.TemporaryHitPoints > 0 ? $" (+{sheet.TemporaryHitPoints} temp.)" : "")
            + $"   CA {stats.ArmorClass.Total} ({string.Join(", ", stats.ArmorClass.Parts.Select(p => $"{p.Source} {p.Value}"))})"
            + $"   Maîtrise {RulesText.Signed(stats.ProficiencyBonus)}   Perception passive {stats.PassivePerception}");
        sb.AppendLine();

        sb.AppendLine("Caractéristiques     Score  Mod.  Sauvegarde");
        foreach (var ability in AbilityScores.All)
        {
            var save = stats.SavingThrowModifier(ability);
            var mark = stats.SavingThrowProficiencies.Contains(ability) ? "●" : " ";
            sb.AppendLine($"  {RulesText.Name(ability),-18} {stats.Abilities[ability],5}  {RulesText.Signed(stats.AbilityModifier(ability)),4}  {mark} {RulesText.Signed(save)}");
        }
        sb.AppendLine();

        sb.AppendLine("Compétences (● maîtrise, ◆ expertise)");
        foreach (var skill in Skills.All.OrderBy(RulesText.Name))
        {
            var mark = stats.Expertise.Contains(skill) ? "◆" : stats.IsProficient(skill) ? "●" : " ";
            sb.AppendLine($"  {mark} {RulesText.Name(skill),-16} ({RulesText.Abbreviation(Skills.AbilityOf(skill))}) {RulesText.Signed(stats.SkillModifier(skill))}");
        }
        sb.AppendLine();

        var weapons = stats.WeaponCategories.Select(RulesText.Name)
            .Concat(stats.MartialWeaponsWithAnyProperty.Count > 0
                ? [$"armes de guerre {string.Join(" ou ", stats.MartialWeaponsWithAnyProperty.Select(p => p == WeaponProperty.Finesse ? "de finesse" : "légères"))}"]
                : [])
            .Concat(stats.WeaponIds.Select(id => catalog.Items[id].Name));
        sb.AppendLine($"Armes : {Join(weapons)}");
        sb.AppendLine($"Armures : {Join(stats.ArmorTraining.Order().Select(RulesText.Name))}");
        sb.AppendLine($"Outils : {Join(stats.ToolProficiencies.Select(id => catalog.Items[id].Name))}");
        sb.AppendLine($"Langues : {Join(stats.Languages.Select(id => catalog.Languages[id].Name))}");
        if (stats.WeaponMasteries.Count > 0)
            sb.AppendLine($"Bottes d'armes : {Join(stats.WeaponMasteries.Select(id => catalog.Items[id].Name))}");
        if (stats.Resistances.Count > 0)
            sb.AppendLine($"Résistances : {Join(stats.Resistances.Select(RulesText.Name))}");
        sb.AppendLine();

        sb.AppendLine("Capacités et dons");
        foreach (var feature in stats.Features)
            sb.AppendLine($"  • {feature.Name} ({feature.Source}) : {feature.Description}");
        sb.AppendLine();

        sb.AppendLine($"Équipement ({RulesText.Weight(stats.CarriedWeight)} / {RulesText.Weight(stats.CarryingCapacity)}) — bourse : {sheet.Purse}");
        foreach (var entry in sheet.Inventory)
        {
            var name = catalog.Items.TryGetValue(entry.ItemId, out var item) ? item.Name : entry.ItemId;
            sb.AppendLine($"  {(entry.Equipped ? "[équipé] " : "")}{name}{(entry.Quantity > 1 ? $" ×{entry.Quantity}" : "")}");
        }

        var conditions = sheet.ActiveConditions.Select(RulesText.Name).ToList();
        if (sheet.ExhaustionLevel > 0)
            conditions.Add($"{RulesText.Exhaustion} {sheet.ExhaustionLevel}");
        if (conditions.Count > 0)
            sb.AppendLine().AppendLine($"États : {string.Join(", ", conditions)}");

        foreach (var warning in stats.Warnings)
            sb.AppendLine($"⚠ {warning}");

        return sb.ToString().TrimEnd();
    }

    /// <summary>E.g. "Discrétion (DEX) : [14, (3)] +3 DEX +4 Expertise −2 Épuisement 1 = 19 contre DD 15 → réussite".</summary>
    public static string Format(D20TestResult result, string label)
    {
        var sb = new StringBuilder(label);
        if (result.Mode != RollMode.Normal)
        {
            var sources = result.Setup.AdvantageSources.Where(s => s.Mode == result.Mode).Select(s => s.Source)
                .Concat(result.Spec.Situational == result.Mode ? ["MJ"] : []);
            sb.Append($" [{result.Mode.ToFrench()} : {string.Join(", ", sources)}]");
        }
        else if (result.Setup.AdvantageSources.Count > 0 || result.Spec.Situational != RollMode.Normal)
        {
            sb.Append(" [avantage et désavantage s'annulent]");
        }

        sb.Append(" : [").AppendJoin(", ", result.Dice.Select(d => d.Kept ? $"{d.Value}" : $"({d.Value})")).Append(']');
        foreach (var modifier in result.Setup.Modifiers)
            sb.Append($" {RulesText.Signed(modifier.Value)} {modifier.Source}");
        sb.Append($" = {result.Total}");

        if (result.Spec.Dc is { } dc)
            sb.Append($" contre DD {dc}");
        if (result.AutoFailed)
            sb.Append($" → échec automatique ({string.Join(", ", result.Setup.AutoFailSources)})");
        else if (result.Success is { } success)
            sb.Append(success ? " → réussite" : " → échec");

        return sb.ToString();
    }

    private static string Join(IEnumerable<string> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? "aucune" : string.Join(", ", list);
    }
}
