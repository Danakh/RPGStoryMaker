using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Core.Dice;

namespace Rpg.Systems.Srd521.Content;

/// <summary>
/// Cross-reference checks on a catalog: every id referenced by content must exist and choice ids must be unique.
/// Messages target content authors, so they are in English. (Missing translations are rejected earlier, when parsing.)
/// </summary>
public static class ContentValidator
{
    public static IReadOnlyList<string> Validate(RulesCatalog catalog)
    {
        var errors = new List<string>();
        var choiceIds = new HashSet<string>();

        void CheckItem(string itemId, string context, bool allowChoice = false)
        {
            if (itemId.StartsWith(CharacterCreation.ChoiceItemPrefix, StringComparison.Ordinal))
            {
                if (!allowChoice)
                    errors.Add($"{context}: unexpected choice reference \"{itemId}\".");
                return;
            }
            if (!catalog.Items.ContainsKey(itemId))
                errors.Add($"{context}: unknown item \"{itemId}\".");
        }

        void CheckGrants(IEnumerable<Grant> grants, string context)
        {
            foreach (var grant in grants)
            {
                if (grant is ChoiceGrant choice && !choiceIds.Add(choice.ChoiceId))
                    errors.Add($"{context}: duplicate choice id \"{choice.ChoiceId}\".");

                switch (grant)
                {
                    case ToolProficiencyGrant g:
                        foreach (var tool in g.Tools.Where(t => catalog.Items.GetValueOrDefault(t) is not ToolDefinition))
                            errors.Add($"{context}: unknown tool \"{tool}\".");
                        break;
                    case WeaponProficiencyGrant g:
                        foreach (var weapon in (g.Weapons ?? []).Where(w => catalog.Items.GetValueOrDefault(w) is not WeaponDefinition))
                            errors.Add($"{context}: unknown weapon \"{weapon}\".");
                        break;
                    case LanguagesGrant g:
                        foreach (var language in g.Languages.Where(l => !catalog.Languages.ContainsKey(l)))
                            errors.Add($"{context}: unknown language \"{language}\".");
                        break;
                    case FeatGrant g when !catalog.Feats.ContainsKey(g.FeatId):
                        errors.Add($"{context}: unknown feat \"{g.FeatId}\".");
                        break;
                    case FeatChoiceGrant g when !catalog.Feats.Values.Any(f => f.Category == g.Category):
                        errors.Add($"{context}: no feat of category \"{g.Category}\".");
                        break;
                    case OptionChoiceGrant g:
                        if (g.Options.Count < g.Count)
                            errors.Add($"{context}: {g.ChoiceId} offers fewer options than choices.");
                        foreach (var option in g.Options)
                            CheckGrants(option.Grants, $"{context} / {option.Name.English}");
                        break;
                    case SkillChoiceGrant g when g.From.Count > 0 && g.From.Count < g.Count:
                        errors.Add($"{context}: {g.ChoiceId} offers fewer skills than choices.");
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
            catch (LocalizedException ex)
            {
                errors.Add($"Item {item.Id}: {ex.Message}");
            }

            switch (item)
            {
                case WeaponDefinition weapon:
                    if (!DiceExpression.TryParse(weapon.Damage, out _))
                        errors.Add($"Weapon {weapon.Id}: invalid damage \"{weapon.Damage}\".");
                    if (weapon.Has(WeaponProperty.Versatile) != (weapon.VersatileDamage is not null))
                        errors.Add($"Weapon {weapon.Id}: Versatile property and versatile damage are inconsistent.");
                    if ((weapon.Has(WeaponProperty.Thrown) || weapon.Has(WeaponProperty.Ammunition)) && weapon.RangeNormal is null)
                        errors.Add($"Weapon {weapon.Id}: missing range.");
                    if (weapon.Has(WeaponProperty.Ammunition) && (weapon.AmmunitionId is null || !catalog.Items.ContainsKey(weapon.AmmunitionId)))
                        errors.Add($"Weapon {weapon.Id}: unknown ammunition \"{weapon.AmmunitionId}\".");
                    if (weapon.WeaponKind is { } kind && catalog.Items.GetValueOrDefault(kind) is not WeaponDefinition { WeaponKind: null })
                        errors.Add($"Weapon {weapon.Id}: weapon kind \"{kind}\" must be a base weapon.");
                    break;
                case PackDefinition pack:
                    foreach (var content in pack.Contents)
                        CheckItem(content.ItemId, $"Pack {pack.Id}");
                    break;
            }
        }

        foreach (var species in catalog.Species.Values)
        {
            if (species.Sizes.Count == 0)
                errors.Add($"Species {species.Id}: no size.");
            foreach (var trait in species.Traits)
                CheckGrants(trait.Grants, $"Species {species.Id} / {trait.Name.English}");
        }

        foreach (var background in catalog.Backgrounds.Values)
        {
            var context = $"Background {background.Id}";
            if (background.Abilities.Distinct().Count() != 3)
                errors.Add($"{context}: three distinct abilities expected.");
            if (!catalog.Feats.TryGetValue(background.FeatId, out var feat))
                errors.Add($"{context}: unknown feat \"{background.FeatId}\".");
            else if (feat.Category != "origin")
                errors.Add($"{context}: feat {feat.Id} is not an Origin feat.");
            CheckGrants(background.Grants, context);
            CheckEquipment(background.Equipment, context, background.Grants);
        }

        foreach (var @class in catalog.Classes.Values)
        {
            var context = $"Class {@class.Id}";
            if (@class.HitDie is not (6 or 8 or 10 or 12))
                errors.Add($"{context}: invalid hit die d{@class.HitDie}.");
            CheckGrants(@class.Proficiencies, context);
            foreach (var feature in @class.Features)
                CheckGrants(feature.Feature.Grants, $"{context} / {feature.Feature.Name.English}");
            CheckEquipment(@class.Equipment, context, @class.Proficiencies);
        }

        foreach (var feat in catalog.Feats.Values)
            CheckGrants(feat.Grants, $"Feat {feat.Id}");

        return errors;

        void CheckEquipment(IReadOnlyList<EquipmentOption> options, string context, IReadOnlyList<Grant> grants)
        {
            if (options.Select(o => o.Id).Distinct().Count() != options.Count)
                errors.Add($"{context}: duplicate equipment options.");
            var choiceOptions = grants.OfType<OptionChoiceGrant>().SelectMany(g => g.Options.Select(o => o.Id)).ToHashSet();
            foreach (var option in options)
            {
                try
                {
                    _ = option.GoldAmount;
                }
                catch (LocalizedException ex)
                {
                    errors.Add($"{context} option {option.Id}: {ex.Message}");
                }
                foreach (var item in option.Items)
                {
                    CheckItem(item.ItemId, $"{context} option {option.Id}", allowChoice: choiceOptions.Count > 0);
                    if (item.ItemId.StartsWith(CharacterCreation.ChoiceItemPrefix, StringComparison.Ordinal))
                    {
                        // Every option of the referenced choice must be an existing item.
                        foreach (var optionId in choiceOptions.Where(id => !catalog.Items.ContainsKey(id)))
                            errors.Add($"{context} option {option.Id}: choice option \"{optionId}\" is not an item.");
                    }
                }
            }
        }
    }
}
