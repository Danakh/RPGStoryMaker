using System.Text;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Cli;

/// <summary>Plain-text renderings of character sheets and d20 test results for the console, in a given language.</summary>
public sealed class SheetFormatter(Language language)
{
    private string T(string french, string english) => language.Pick(french, english);

    private string S(LocalizedText text) => text[language];

    public string Format(CharacterStats stats, RulesCatalog catalog)
    {
        var sheet = stats.Sheet;
        var sb = new StringBuilder();
        sb.AppendLine($"══ {sheet.Name} ══");
        sb.AppendLine(T(
            $"{S(stats.Species.Name)} {S(stats.Class.Name)} niveau {stats.Level} — historique {S(stats.Background.Name)}",
            $"{S(stats.Species.Name)} {S(stats.Class.Name)} level {stats.Level} — {S(stats.Background.Name)} background"));
        sb.AppendLine(T("Catégorie de taille ", "Size ") + S(RulesText.Name(stats.Size))
            + T(", Vitesse ", ", Speed ") + RulesText.Distance(stats.Speed, language)
            + (stats.Darkvision > 0 ? T(", Vision dans le noir ", ", Darkvision ") + RulesText.Distance(stats.Darkvision, language) : ""));
        sb.AppendLine();

        sb.AppendLine(T("PV", "HP") + $" {sheet.CurrentHitPoints}/{stats.MaxHitPoints}"
            + (sheet.TemporaryHitPoints > 0 ? T($" (+{sheet.TemporaryHitPoints} temp.)", $" (+{sheet.TemporaryHitPoints} temp.)") : "")
            + T("   CA ", "   AC ") + $"{stats.ArmorClass.Total} ({string.Join(", ", stats.ArmorClass.Parts.Select(p => $"{S(p.Source)} {p.Value}"))})"
            + T("   Bonus de maîtrise ", "   Proficiency Bonus ") + RulesText.Signed(stats.ProficiencyBonus)
            + T("   Perception passive ", "   Passive Perception ") + stats.PassivePerception);
        sb.AppendLine();

        sb.AppendLine(T("Caractéristiques     Valeur Mod.  Sauvegarde", "Abilities            Score  Mod.  Saving throw"));
        foreach (var ability in AbilityScores.All)
        {
            var save = stats.SavingThrowModifier(ability);
            var mark = stats.SavingThrowProficiencies.Contains(ability) ? "●" : " ";
            sb.AppendLine($"  {S(RulesText.Name(ability)),-18} {stats.Abilities[ability],5}  {RulesText.Signed(stats.AbilityModifier(ability)),4}  {mark} {RulesText.Signed(save)}");
        }
        sb.AppendLine();

        sb.AppendLine(T("Compétences (● maîtrise, ◆ expertise)", "Skills (● proficiency, ◆ expertise)"));
        foreach (var skill in Skills.All.OrderBy(s => S(RulesText.Name(s)), StringComparer.Create(language.Culture(), ignoreCase: true)))
        {
            var mark = stats.Expertise.Contains(skill) ? "◆" : stats.IsProficient(skill) ? "●" : " ";
            sb.AppendLine($"  {mark} {S(RulesText.Name(skill)),-16} ({S(RulesText.Abbreviation(Skills.AbilityOf(skill)))}) {RulesText.Signed(stats.SkillModifier(skill))}");
        }
        sb.AppendLine();

        var martialRestricted = stats.MartialWeaponsWithAnyProperty.Count > 0
            ? [T($"armes de guerre dotées de la propriété {Or(stats.MartialWeaponsWithAnyProperty.Select(p => S(RulesText.Name(p))))}",
                 $"Martial weapons that have the {Or(stats.MartialWeaponsWithAnyProperty.Select(p => S(RulesText.Name(p))))} property")]
            : Array.Empty<string>();
        var weapons = stats.WeaponCategories.Order().Select(c => S(RulesText.Name(c)))
            .Concat(martialRestricted)
            .Concat(stats.WeaponIds.Select(id => S(catalog.Items[id].Name)));
        sb.AppendLine(T("Maîtrises d’arme : ", "Weapon proficiencies: ") + Join(weapons));
        sb.AppendLine(T("Formation aux armures : ", "Armor training: ") + Join(stats.ArmorTraining.Order().Select(c => S(RulesText.Name(c)))));
        sb.AppendLine(T("Maîtrises d’outils : ", "Tool proficiencies: ") + Join(stats.ToolProficiencies.Select(id => S(catalog.Items[id].Name))));
        sb.AppendLine(T("Langues : ", "Languages: ") + Join(stats.Languages.Select(id => S(catalog.Languages[id].Name))));
        if (stats.WeaponMasteries.Count > 0)
            sb.AppendLine(T("Bottes d’arme : ", "Weapon masteries: ") + Join(stats.WeaponMasteries.Select(id =>
            {
                var weapon = catalog.Item<WeaponDefinition>(id);
                return $"{S(weapon.Name)} ({S(RulesText.Name(weapon.Mastery!.Value))})";
            })));
        if (stats.Resistances.Count > 0)
            sb.AppendLine(T("Résistances : ", "Resistances: ") + Join(stats.Resistances.Select(r => S(RulesText.Name(r)))));
        sb.AppendLine();

        sb.AppendLine(T("Traits, aptitudes et dons", "Traits, features and feats"));
        foreach (var feature in stats.Features)
            sb.AppendLine($"  • {S(feature.Name)} ({S(feature.Source)}){T(" : ", ": ")}{S(feature.Description)}");
        sb.AppendLine();

        sb.AppendLine(T("Équipement", "Equipment") + $" ({RulesText.Weight(stats.CarriedWeight, language)} / {RulesText.Weight(stats.CarryingCapacity, language)})"
            + T(" — bourse : ", " — purse: ") + sheet.Purse.Format(language));
        foreach (var entry in sheet.Inventory)
        {
            var name = catalog.Items.TryGetValue(entry.ItemId, out var item) ? S(item.Name) : entry.ItemId;
            sb.AppendLine($"  {(entry.Equipped ? T("[équipé] ", "[equipped] ") : "")}{name}{(entry.Quantity > 1 ? $" ×{entry.Quantity}" : "")}");
        }

        var conditions = sheet.ActiveConditions.Select(c => S(RulesText.Name(c))).ToList();
        if (sheet.ExhaustionLevel > 0)
            conditions.Add($"{S(RulesText.Exhaustion)} {sheet.ExhaustionLevel}");
        if (conditions.Count > 0)
            sb.AppendLine().AppendLine(T("États : ", "Conditions: ") + string.Join(", ", conditions));

        foreach (var warning in stats.Warnings)
            sb.AppendLine($"⚠ {S(warning)}");

        return sb.ToString().TrimEnd();
    }

    /// <summary>E.g. "Discrétion (Dex) [Désavantage : Cotte de mailles] : [9, (11)] +1 Dex = 10 contre DD 12 → échec".</summary>
    public string Format(D20TestResult result, string label)
    {
        var sb = new StringBuilder(label);
        if (result.Mode != RollMode.Normal)
        {
            var sources = result.Setup.AdvantageSources.Where(s => s.Mode == result.Mode).Select(s => S(s.Source))
                .Concat(result.Spec.Situational == result.Mode ? [T("MJ", "GM")] : []);
            sb.Append($" [{S(result.Mode.Name())}{T(" : ", ": ")}{string.Join(", ", sources)}]");
        }
        else if (result.Setup.AdvantageSources.Count > 0 || result.Spec.Situational != RollMode.Normal)
        {
            sb.Append(T(" [Avantage et Désavantage s’annulent]", " [Advantage and Disadvantage cancel out]"));
        }

        sb.Append(T(" : [", ": [")).AppendJoin(", ", result.Dice.Select(d => d.Kept ? $"{d.Value}" : $"({d.Value})")).Append(']');
        foreach (var modifier in result.Setup.Modifiers)
            sb.Append($" {RulesText.Signed(modifier.Value)} {S(modifier.Source)}");
        sb.Append($" = {result.Total}");

        if (result.Spec.Dc is { } dc)
            sb.Append(T($" contre DD {dc}", $" vs DC {dc}"));
        if (result.AutoFailed)
            sb.Append(T(" → échec automatique (", " → automatic failure (") + string.Join(", ", result.Setup.AutoFailSources.Select(S)) + ")");
        else if (result.Success is { } success)
            sb.Append(success ? T(" → réussite", " → success") : T(" → échec", " → failure"));

        return sb.ToString();
    }

    private string Join(IEnumerable<string> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? T("aucune", "none") : string.Join(", ", list);
    }

    private string Or(IEnumerable<string> values) => string.Join(T(" ou ", " or "), values);
}
