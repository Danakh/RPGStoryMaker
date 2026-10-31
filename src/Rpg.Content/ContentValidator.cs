using Rpg.Rules.Characters;
using Rpg.Rules.Definitions;
using Rpg.Rules.Dice;

namespace Rpg.Content;

/// <summary>Cross-reference checks on a catalog: every id referenced by content must exist and choice ids must be unique.</summary>
public static class ContentValidator
{
    public static IReadOnlyList<string> Validate(RulesCatalog catalog)
    {
        var errors = new List<string>();
        var choiceIds = new HashSet<string>();

        void CheckItem(string itemId, string context, IReadOnlySet<string>? choiceOptions = null)
        {
            if (itemId.StartsWith(CharacterCreation.ChoiceItemPrefix, StringComparison.Ordinal))
            {
                if (choiceOptions is null)
                    errors.Add($"{context} : référence à un choix inattendue « {itemId} ».");
                return;
            }
            if (!catalog.Items.ContainsKey(itemId))
                errors.Add($"{context} : objet inconnu « {itemId} ».");
        }

        void CheckGrants(IEnumerable<Grant> grants, string context)
        {
            foreach (var grant in grants)
            {
                if (grant is ChoiceGrant choice && !choiceIds.Add(choice.ChoiceId))
                    errors.Add($"{context} : identifiant de choix en double « {choice.ChoiceId} ».");

                switch (grant)
                {
                    case ToolProficiencyGrant g:
                        foreach (var tool in g.Tools.Where(t => catalog.Items.GetValueOrDefault(t) is not ToolDefinition))
                            errors.Add($"{context} : outil inconnu « {tool} ».");
                        break;
                    case WeaponProficiencyGrant g:
                        foreach (var weapon in (g.Weapons ?? []).Where(w => catalog.Items.GetValueOrDefault(w) is not WeaponDefinition))
                            errors.Add($"{context} : arme inconnue « {weapon} ».");
                        break;
                    case LanguagesGrant g:
                        foreach (var language in g.Languages.Where(l => !catalog.Languages.ContainsKey(l)))
                            errors.Add($"{context} : langue inconnue « {language} ».");
                        break;
                    case FeatGrant g when !catalog.Feats.ContainsKey(g.FeatId):
                        errors.Add($"{context} : don inconnu « {g.FeatId} ».");
                        break;
                    case FeatChoiceGrant g when !catalog.Feats.Values.Any(f => f.Category == g.Category):
                        errors.Add($"{context} : aucun don de catégorie « {g.Category} ».");
                        break;
                    case OptionChoiceGrant g:
                        if (g.Options.Count < g.Count)
                            errors.Add($"{context} : {g.ChoiceId} propose moins d'options que de choix.");
                        foreach (var option in g.Options)
                            CheckGrants(option.Grants, $"{context} / {option.Name}");
                        break;
                    case SkillChoiceGrant g when g.From.Count > 0 && g.From.Count < g.Count:
                        errors.Add($"{context} : {g.ChoiceId} propose moins de compétences que de choix.");
                        break;
                }
            }
        }

        foreach (var item in catalog.Items.Values)
        {
            try
            {
                _ = item.Price;
            }
            catch (FormatException ex)
            {
                errors.Add($"Objet {item.Id} : {ex.Message}");
            }

            switch (item)
            {
                case WeaponDefinition weapon:
                    if (!DiceExpression.TryParse(weapon.Damage, out _))
                        errors.Add($"Arme {weapon.Id} : dégâts invalides « {weapon.Damage} ».");
                    if (weapon.Has(WeaponProperty.Versatile) != (weapon.VersatileDamage is not null))
                        errors.Add($"Arme {weapon.Id} : propriété Polyvalente et dégâts polyvalents incohérents.");
                    if ((weapon.Has(WeaponProperty.Thrown) || weapon.Has(WeaponProperty.Ammunition)) && weapon.RangeNormal is null)
                        errors.Add($"Arme {weapon.Id} : portée manquante.");
                    if (weapon.Has(WeaponProperty.Ammunition) && (weapon.AmmunitionId is null || !catalog.Items.ContainsKey(weapon.AmmunitionId)))
                        errors.Add($"Arme {weapon.Id} : munitions inconnues « {weapon.AmmunitionId} ».");
                    break;
                case PackDefinition pack:
                    foreach (var content in pack.Contents)
                        CheckItem(content.ItemId, $"Sac {pack.Id}");
                    break;
            }
        }

        foreach (var species in catalog.Species.Values)
        {
            if (species.Sizes.Count == 0)
                errors.Add($"Espèce {species.Id} : aucune taille.");
            foreach (var trait in species.Traits)
                CheckGrants(trait.Grants, $"Espèce {species.Id} / {trait.Name}");
        }

        foreach (var background in catalog.Backgrounds.Values)
        {
            var context = $"Historique {background.Id}";
            if (background.Abilities.Distinct().Count() != 3)
                errors.Add($"{context} : trois caractéristiques distinctes attendues.");
            if (!catalog.Feats.TryGetValue(background.FeatId, out var feat))
                errors.Add($"{context} : don inconnu « {background.FeatId} ».");
            else if (feat.Category != "origin")
                errors.Add($"{context} : le don {feat.Id} n'est pas un don d'origine.");
            CheckGrants(background.Grants, context);
            CheckEquipment(background.Equipment, context, background.Grants);
        }

        foreach (var @class in catalog.Classes.Values)
        {
            var context = $"Classe {@class.Id}";
            if (@class.HitDie is not (6 or 8 or 10 or 12))
                errors.Add($"{context} : dé de vie invalide d{@class.HitDie}.");
            CheckGrants(@class.Proficiencies, context);
            foreach (var feature in @class.Features)
                CheckGrants(feature.Feature.Grants, $"{context} / {feature.Feature.Name}");
            CheckEquipment(@class.Equipment, context, @class.Proficiencies);
        }

        foreach (var feat in catalog.Feats.Values)
            CheckGrants(feat.Grants, $"Don {feat.Id}");

        return errors;

        void CheckEquipment(IReadOnlyList<EquipmentOption> options, string context, IReadOnlyList<Grant> grants)
        {
            if (options.Select(o => o.Id).Distinct().Count() != options.Count)
                errors.Add($"{context} : options d'équipement en double.");
            var choiceOptions = grants.OfType<OptionChoiceGrant>().SelectMany(g => g.Options.Select(o => o.Id)).ToHashSet();
            foreach (var option in options)
            {
                try
                {
                    _ = option.GoldAmount;
                }
                catch (FormatException ex)
                {
                    errors.Add($"{context} option {option.Id} : {ex.Message}");
                }
                foreach (var item in option.Items)
                {
                    CheckItem(item.ItemId, $"{context} option {option.Id}", choiceOptions);
                    if (item.ItemId.StartsWith(CharacterCreation.ChoiceItemPrefix, StringComparison.Ordinal))
                    {
                        // Every option of the referenced choice must be an existing item.
                        foreach (var optionId in choiceOptions.Where(id => !catalog.Items.ContainsKey(id)))
                            errors.Add($"{context} option {option.Id} : l'option de choix « {optionId} » n'est pas un objet.");
                    }
                }
            }
        }
    }
}
