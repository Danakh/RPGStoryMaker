using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Core.Dice;

namespace Rpg.Systems.Srd521.Content;

/// <summary>
/// Cross-reference checks on a catalog: every id referenced by content must exist and choice ids must be unique.
/// Messages target content authors, so they are in English. (Missing translations are rejected earlier, when parsing.)
/// </summary>
public static class ContentValidator
{
    /// <summary>Monster actions on several creatures that are no area: a trample along a path, creatures engulfed or held.</summary>
    private static readonly string[] ShapelessActions = ["trampling-charge", "engulf", "tentacle-slam", "whelm"];

    public static IReadOnlyList<string> Validate(RulesCatalog catalog)
    {
        var errors = new List<string>();
        var choiceIds = new HashSet<string>();
        var spellChoiceReferences = new List<(string? ChoiceId, string Context)>();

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
                    case FeatChoiceGrant g:
                        if (g.AllowedCategories.Count == 0)
                            errors.Add($"{context}: {g.ChoiceId} has no feat category.");
                        foreach (var category in g.AllowedCategories.Where(c => !catalog.Feats.Values.Any(f => f.Category == c)))
                            errors.Add($"{context}: no feat of category \"{category}\".");
                        break;
                    case OptionChoiceGrant g:
                        if (g.Options.Count < g.Count)
                            errors.Add($"{context}: {g.ChoiceId} offers fewer options than choices.");
                        foreach (var option in g.Options)
                        {
                            CheckGrants(option.Grants, $"{context} / {option.Name.English}");
                            foreach (var later in option.Features)
                                CheckGrants(later.Feature.Grants, $"{context} / {option.Name.English} / {later.Feature.Name.English}");
                        }
                        break;
                    case SkillChoiceGrant g when g.From.Count > 0 && g.From.Count < g.Count:
                        errors.Add($"{context}: {g.ChoiceId} offers fewer skills than choices.");
                        break;
                    case SpellChoiceGrant g:
                        if (catalog.Spells.Values.Count(g.Offers) < g.Count)
                            errors.Add($"{context}: {g.ChoiceId} offers fewer {g.List} spells of level {g.Level} than choices.");
                        spellChoiceReferences.Add((g.FromChoice, context));
                        spellChoiceReferences.Add((g.AbilityChoiceId, context));
                        break;
                    case KnownSpellGrant g:
                        if (!catalog.Spells.ContainsKey(g.Spell))
                            errors.Add($"{context}: unknown spell \"{g.Spell}\".");
                        spellChoiceReferences.Add((g.AbilityChoiceId, context));
                        break;
                    case AtLevelGrant g:
                        if (g.Level is < 2 or > 20)
                            errors.Add($"{context}: level {g.Level} out of 2–20.");
                        CheckGrants(g.Grants, $"{context} / level {g.Level}");
                        break;
                    case GiantAncestryGrant g when !GiantAncestryGrant.Boons.Contains(g.Boon):
                        errors.Add($"{context}: unknown Giant Ancestry boon \"{g.Boon}\".");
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

            foreach (var effect in item.OnHit)
            {
                if (item is not (WeaponDefinition or GearDefinition { Pieces: > 0 }))
                    errors.Add($"Item {item.Id}: only a weapon or ammunition has an effect on a hit.");
                foreach (var dice in new[] { effect.Damage?.Dice, effect.Save?.Damage?.Dice }.OfType<string>().Where(d => !DiceExpression.TryParse(d, out _)))
                    errors.Add($"Item {item.Id}: invalid damage on a hit \"{dice}\".");
                if ((effect.MaxCharges > 0 || effect.ChargePerKill) && item.Charges < Math.Max(1, effect.MaxCharges))
                    errors.Add($"Item {item.Id}: an effect spending charges needs an item with charges.");
                if (effect.DrainsLife && effect.Damage is null)
                    errors.Add($"Item {item.Id}: an effect that drains life needs damage.");
                if (effect is { Damage: null, Save: null, Destroys: false, Exhaustion: 0, Aftermath: null })
                    errors.Add($"Item {item.Id}: an effect on a hit does something.");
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
                    foreach (var extra in weapon.ExtraDamage)
                    {
                        if (!DiceExpression.TryParse(extra.Dice, out _))
                            errors.Add($"Weapon {weapon.Id}: invalid extra damage \"{extra.Dice}\".");
                        if (extra.Ranged && !weapon.Ranged && !weapon.Has(WeaponProperty.Thrown))
                            errors.Add($"Weapon {weapon.Id}: extra damage on a ranged attack needs a Ranged or Thrown weapon.");
                        if (weapon.ExtraDamage.Count > 1 && extra.CreatureTypes.Count == 0 && !extra.Ranged && extra != weapon.ExtraDamage[^1])
                            errors.Add($"Weapon {weapon.Id}: an extra damage without condition is only the last entry (the first one that applies is dealt).");
                    }
                    break;
                case PackDefinition pack:
                    foreach (var content in pack.Contents)
                        CheckItem(content.ItemId, $"Pack {pack.Id}");
                    break;
                case GearDefinition { Light: { } light } source:
                    if (light.Minutes is <= 0)
                        errors.Add($"Gear {source.Id}: a light source burns for at least a minute.");
                    if (light.Fuel is { } fuel)
                    {
                        CheckItem(fuel, $"Gear {source.Id}");
                        if (light.Minutes is null)
                            errors.Add($"Gear {source.Id}: a light source with fuel needs its burning time.");
                    }
                    if (light.Hooded is { } hooded && (hooded.Reach == 0 || hooded.Reach > light.Reach))
                        errors.Add($"Gear {source.Id}: a lowered hood sheds some light, less than the source.");
                    break;
            }

            // What using the item does, for any item that has a use: gear (a consumable, a wand) or a weapon (the
            // Trident of Fish Command, a staff that is also a Quarterstaff).
            if (item is { Use: { } use } gear)
            {
                if (use.Uses < 1)
                    errors.Add($"Item {gear.Id}: uses must be at least 1.");
                var dice = use switch
                {
                    HealItemUse heal => heal.Dice,
                    WeaponPoisonItemUse poison => poison.Dice,
                    ThrownItemUse thrown => thrown.Damage,
                    _ => null,
                };
                if (dice is not null && !DiceExpression.TryParse(dice, out _))
                    errors.Add($"Item {gear.Id}: invalid dice \"{dice}\".");
                if (use is PoisonItemUse poisonUse)
                {
                    foreach (var poisonDice in new[] { poisonUse.Damage, poisonUse.RepeatDamage, poisonUse.PoisonedHours }.OfType<string>())
                        if (!DiceExpression.TryParse(poisonDice, out _))
                            errors.Add($"Item {gear.Id}: invalid dice \"{poisonDice}\".");
                    if (poisonUse.Dc <= 0 || poisonUse.Damage is null && !poisonUse.Poisoned)
                        errors.Add($"Item {gear.Id}: a poison needs a DC and damage or the Poisoned condition.");
                    if (!poisonUse.Poisoned && (poisonUse.While is not null || poisonUse.HalfSpeed || poisonUse.NoLies || poisonUse.Unhealable || poisonUse.Repeat == PoisonRepeat.Day))
                        errors.Add($"Item {gear.Id}: what a poison does \"while Poisoned in this way\" needs the Poisoned condition.");
                    if (poisonUse.Poisoned && poisonUse.PoisonedMinutes is null && poisonUse.PoisonedHours is null && poisonUse.Repeat is null)
                        errors.Add($"Item {gear.Id}: the Poisoned condition of a poison needs a duration or repeated saves.");
                    if (poisonUse.Midnight && (poisonUse.Damage is null || poisonUse.Poisoned))
                        errors.Add($"Item {gear.Id}: a poison acting at midnight deals damage then, nothing before.");
                }
                if (use is ThrownItemUse t && (t.Damage is null) != (t.DamageType is null))
                    errors.Add($"Item {gear.Id}: thrown damage and damage type go together.");
                if (use is ThrownItemUse { Damage: null, Burning: false, Oil: false })
                    errors.Add($"Item {gear.Id}: a thrown item without effect.");
                if (use is SaveItemUse save && (save.Dc <= 0 || save.RangeFeet <= 0 || save.SingleTarget && save.Everyone
                    || save.ConeCharges is { } cone && (cone > gear.Charges || save.SingleTarget is false)))
                    errors.Add($"Item {gear.Id}: a save item needs a DC and a range, one target or an area, and a Cone only as a second use costing at most its charges.");
                if (use is SaveItemUse outcome && (outcome.Damage is null && outcome.Condition is null || outcome.HalfOnSuccess && outcome.Damage is null
                    || outcome.Reusable && gear.Charges > 0 || outcome.ExplosionPercent > 0 != (outcome.ExplosionDamage is not null)
                    || new[] { outcome.Damage, outcome.ExplosionDamage }.OfType<DamageEffect>().Any(d => !DiceExpression.TryParse(d.Dice, out _))))
                    errors.Add($"Item {gear.Id}: a save item deals valid damage or gives a condition, and is either reusable or has charges.");
                if (use is SummonItemUse summon && (summon.Creatures.Count == 0 || summon.Creatures.Any(m => !catalog.Monsters.ContainsKey(m))))
                    errors.Add($"Item {gear.Id}: a summoning item needs creatures of the catalog.");
                if (use is CallItemUse call && (!catalog.Monsters.ContainsKey(call.Creature) || call.Indifferent.Any(m => !catalog.Monsters.ContainsKey(m))
                    || call.Dc <= 0 || call.MaxCharges < 1 || call.MaxCharges > gear.Charges))
                    errors.Add($"Item {gear.Id}: pipes calling creatures need creatures of the catalog, a DC and charges.");
                if (use is LastingItemUse { Poured: { } poured } && (!catalog.Spells.TryGetValue(poured, out var pouredSpell)
                    || pouredSpell.Effect is not SpellSaveEffect { Condition: not null, Lingers: true }))
                    errors.Add($"Item {gear.Id}: an oil poured duplicates a spell leaving an area with a condition (Grease).");
                if (use is LastingItemUse { Magic: true, ApplyMinutes: > 0 })
                    errors.Add($"Item {gear.Id}: an item used with the Magic action is not applied over minutes.");
                if (use is SpellItemUse { OncePerDawn: true } && gear.Charges > 0)
                    errors.Add($"Item {gear.Id}: an item casting each spell once per dawn has no charges.");
                // An item used up by its use (no charges) is not held gear: a potion or a flask is not in hand (a wand or a gem is).
                if (gear is GearDefinition { Hands: > 0 } && gear.Charges == 0)
                    errors.Add($"Item {gear.Id}: an item used up by its use is not held gear.");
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
            if (@class.MaxLevel < 1 || @class.MaxLevel > Advancement.ExperienceThresholds.Count)
                errors.Add($"{context}: maxLevel {@class.MaxLevel} outside 1 to {Advancement.ExperienceThresholds.Count}.");
            CheckGrants(@class.Proficiencies, context);
            foreach (var feature in @class.Features.Where(f => f.Level < 1 || f.Level > @class.MaxLevel))
                errors.Add($"{context} / {feature.Feature.Name.English}: level {feature.Level} outside 1 to maxLevel {@class.MaxLevel}.");
            foreach (var later in @class.Features.SelectMany(f => f.Feature.Grants).OfType<OptionChoiceGrant>().SelectMany(g => g.Options)
                .SelectMany(o => o.Features.Select(f => (Option: o, Feature: f))).Where(x => x.Feature.Level < 1 || x.Feature.Level > @class.MaxLevel))
                errors.Add($"{context} / {later.Option.Name.English} / {later.Feature.Feature.Name.English}: level {later.Feature.Level} outside 1 to maxLevel {@class.MaxLevel}.");
            foreach (var feature in @class.Features)
                CheckGrants(feature.Feature.Grants, $"{context} / {feature.Feature.Name.English}");
            CheckEquipment(@class.Equipment, context, @class.Proficiencies);
        }

        foreach (var feat in catalog.Feats.Values)
            CheckGrants(feat.Grants, $"Feat {feat.Id}");

        foreach (var monster in catalog.Monsters.Values)
        {
            CheckMonster(monster, errors);
            foreach (var limbs in monster.Traits.OfType<LoathsomeLimbsTrait>().Where(t => !catalog.Monsters.ContainsKey(t.Limb)))
                errors.Add($"Monster {monster.Id} / {limbs.Name.English}: unknown limb \"{limbs.Limb}\".");
            foreach (var ability in monster.Spells.GroupBy(s => s.Ability).Where(g => g.Select(s => (s.Dc, s.AttackBonus)).Distinct().Count() > 1))
                errors.Add($"Monster {monster.Id}: its {ability.Key} spells do not share one save DC and attack bonus.");
            foreach (var spell in monster.Spells)
            {
                if (!catalog.Spells.TryGetValue(spell.Spell, out var definition))
                    errors.Add($"Monster {monster.Id}: unknown spell \"{spell.Spell}\".");
                else if (spell.Level < definition.Level)
                    errors.Add($"Monster {monster.Id}: {spell.Spell} cast below its level.");
                else if (!Combat.Fight.MonsterCastable(definition, spell.BonusAction))
                    errors.Add($"Monster {monster.Id}: {spell.Spell} has an effect the engine does not play for monsters{(spell.BonusAction ? " as a Bonus Action" : "")}.");
                else if (spell.Pool is not null && spell.PerDay is null)
                    errors.Add($"Monster {monster.Id}: {spell.Spell} has a pool but no uses per day.");
            }
        }

        foreach (var spell in catalog.Spells.Values)
            CheckSpell(spell, errors);
        foreach (var (choiceId, context) in spellChoiceReferences.Where(r => r.ChoiceId is not null && !choiceIds.Contains(r.ChoiceId)))
            errors.Add($"{context}: unknown choice \"{choiceId}\".");
        errors.AddRange(Characters.Crafting.Validate(catalog));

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
    private static readonly string[] SpellLists = ["bard", "cleric", "druid", "paladin", "ranger", "sorcerer", "warlock", "wizard"];

    private static readonly string[] SpecialSpellEffects =
        ["bless", "shield-of-faith", "mage-armor", "shield", "guidance", "resistance", "sanctuary", "shillelagh", "stabilize", "sleep", "command", "goodberry",
         "aid", "lesser-restoration", "invisibility", "misty-step", "spirit-guardians", "haste", "warding-bond", "find-steed",
         "divine-favor", "fog-cloud", "heroism", "protection-from-evil-and-good", "magic-weapon", "hunters-mark", "barkskin", "longstrider", "pass-without-trace", "dragons-breath", "hex", "blur", "light", "false-life", "remove-curse", "mending", "dispel-magic", "enlarge-reduce", "fly", "see-invisibility",
         "death-ward", "freedom-of-movement", "greater-invisibility", "stoneskin", "fire-shield", "conjure-woodland-beings", "conjure-minor-elementals", "giant-insect", "dimension-door",
         "mislead", "dispel-evil-and-good", "greater-restoration", "summon-dragon", "animate-objects", "revive", "raise-dead", "reincarnate", "gentle-repose",
         "chain-lightning", "flesh-to-stone", "globe-of-invulnerability", "harm", "heal", "irresistible-dance", "true-seeing",
         "animal-shapes", "antimagic-field", "holy-aura", "mind-blank", "earthquake", "maze", "power-word-stun",
         "conjure-celestial", "divine-word", "etherealness", "forcecage", "prismatic-spray", "resurrection",
         // Level 9.
         "foresight", "mass-heal", "power-word-heal", "power-word-kill", "true-resurrection", "wish"];

    private static void CheckSpell(SpellDefinition spell, List<string> errors)
    {
        var context = $"Spell {spell.Id}";
        if (spell.Level is < 0 or > 9)
            errors.Add($"{context}: invalid level {spell.Level}.");
        if (spell.Lists.Count == 0 || spell.Lists.Any(l => !SpellLists.Contains(l)))
            errors.Add($"{context}: unknown spell list in [{string.Join(", ", spell.Lists)}].");
        if (spell.Concentration != spell.Duration.English.StartsWith("Concentration", StringComparison.Ordinal))
            errors.Add($"{context}: the concentration flag does not match the duration.");
        if (spell.Components.Contains('M') != (spell.Material is not null))
            errors.Add($"{context}: the material component and its description do not match.");
        if (spell.MaterialCostGp is not null && spell.Material is null)
            errors.Add($"{context}: a material cost needs a material component.");
        switch (spell.Effect)
        {
            case SpellAttackEffect e:
                TryParseDice(e.Damage, context, errors);
                if (e.Rider is not (null or "advantageNextAttack" or "noOpportunityAttacks" or "slow10" or "spiritualWeapon" or "vampiricTouch" or "chromatic"))
                    errors.Add($"{context}: unknown attack rider \"{e.Rider}\".");
                if (e.LaterDamage is { } later)
                    TryParseDice(later, context, errors);
                if (e.Burst is { } burst)
                    TryParseDice(burst.Damage, context, errors);
                break;
            case SpellSaveEffect e:
                if ((e.Area == SpellArea.Single) != (e.Shape is null))
                    errors.Add($"{context}: an area spell gives its shape, and only an area spell.");
                if (e.Damage is { } damage)
                    TryParseDice(damage, context, errors);
                if ((e.Damage is null) != (e.DamageType is null))
                    errors.Add($"{context}: damage and damage type go together.");
                if (e.ExtraDamage is { } extra)
                    TryParseDice(extra, context, errors);
                if ((e.ExtraDamage is null) != (e.ExtraDamageType is null) || e.ExtraDamage is not null && e.Damage is null)
                    errors.Add($"{context}: extra damage needs its type and the first damage.");
                if (e.RecurringDamage && (e.Damage is null || !e.RepeatSave))
                    errors.Add($"{context}: recurring damage needs damage and a repeated save.");
                if (e.Damage is null && e.Condition is null && !e.Outline && !e.Confuse)
                    errors.Add($"{context}: a saving throw spell needs damage or a condition.");
                if (e.RepeatSave && e.Condition is null)
                    errors.Add($"{context}: a repeated save needs a condition to end.");
                if (e.CreatureType is not (null or "Humanoid" or "Undead" or "Beast"))
                    errors.Add($"{context}: unknown creature type \"{e.CreatureType}\".");
                break;
            case SpellHealEffect e:
                TryParseDice(e.Dice, context, errors);
                break;
            case SpellMissilesEffect e:
                TryParseDice(e.Damage, context, errors);
                break;
            case SpellRaysEffect e:
                TryParseDice(e.Damage, context, errors);
                break;
            case SpellSpecialEffect e when !SpecialSpellEffects.Contains(e.Id):
                errors.Add($"{context}: unknown special effect \"{e.Id}\".");
                break;
        }
    }

    private static void CheckMonster(MonsterDefinition monster, List<string> errors)
    {
        var context = $"Monster {monster.Id}";
        if (monster.Summoned)
            return;
        if (ChallengeRatings.ExperienceFor(monster.ChallengeRating) is not { } xp)
            errors.Add($"{context}: unknown challenge rating \"{monster.ChallengeRating}\".");
        // The archmage is a named SRD exception to its own CR 12 → XP table: both language documents give it 8,000 XP, not 8,400.
        else if (monster.Experience != xp && !(monster.ChallengeRating == "0" && monster.Experience == 0) && monster.Id != "archmage")
            errors.Add($"{context}: CR {monster.ChallengeRating} is worth {xp} XP, not {monster.Experience}.");
        if (monster.ExperienceInLair is { } lairXp && lairXp <= monster.Experience)
            errors.Add($"{context}: experienceInLair ({lairXp}) must be worth more than the normal {monster.Experience} XP.");

        if (TryParseDice(monster.HitDice, $"{context} hit dice", errors) is { } hitDice && Average(hitDice) != monster.HitPoints)
            errors.Add($"{context}: {monster.HitPoints} HP does not match the average of {monster.HitDice} ({Average(hitDice)}).");
        if (monster.ArmorClass is < 1 or > 30 || monster.Speed < 0)
            errors.Add($"{context}: invalid AC or speed.");
        if (monster.Attacks.Select(a => a.Id).Distinct().Count() != monster.Attacks.Count)
            errors.Add($"{context}: duplicate attack ids.");
        foreach (var trait in monster.Traits.OfType<MultiattackTrait>())
        {
            if (trait.Count < (trait.With.Count > 0 ? 1 : 2))
                errors.Add($"{context}: multiattack with fewer than two attacks (or one attack and an action).");
            foreach (var id in trait.With.Concat(trait.Replace).Where(id => monster.SaveAttacks.All(a => a.Id != id)))
                errors.Add($"{context}: multiattack names an unknown save action \"{id}\".");
            foreach (var (id, limit) in trait.Limits)
                if (monster.Attacks.All(a => a.Id != id) || limit < 1)
                    errors.Add($"{context}: multiattack limits an unknown attack \"{id}\" (or less than once).");
        }
        foreach (var trait in monster.Traits)
        {
            switch (trait)
            {
                case DamageAuraTrait aura:
                    TryParseDice(aura.Damage, $"{context} / aura", errors);
                    break;
                case DeathBurstTrait burst:
                    TryParseDice(burst.Damage, $"{context} / death burst", errors);
                    if (burst.Dc is < 5 or > 30)
                        errors.Add($"{context} / death burst: DCs go from 5 to 30.");
                    break;
                case MultipleHeadsTrait heads when heads.Heads < 2 || heads.Threshold < 1 || heads.Regrow < 1 || heads.Heal < 0
                    || monster.Traits.OfType<MultiattackTrait>().All(m => m.Count != heads.Heads):
                    errors.Add($"{context} / {trait.Name.English}: invalid heads, or the Multiattack count is not its number of heads.");
                    break;
                case TurnStartAuraTrait start when start.Dc is < 5 or > 30 || start.RangeFeet < 5:
                    errors.Add($"{context} / aura: invalid DC or range.");
                    break;
                case RampageTrait rampage when monster.Attacks.All(a => a.Id != rampage.Attack) || rampage.PerDay < 1:
                    errors.Add($"{context} / {trait.Name.English}: unknown attack \"{rampage.Attack}\" or invalid uses.");
                    break;
                case OozeCubeTrait ooze:
                    TryParseDice(ooze.PullDamage, $"{context} / ooze cube", errors);
                    if (monster.SaveAttacks.FirstOrDefault(a => a.Id == ooze.Engulf) is not { Grapple: not null })
                        errors.Add($"{context} / ooze cube: \"{ooze.Engulf}\" is not a grappling save action.");
                    break;
                case LoathsomeLimbsTrait { PerDay: < 1 } or LoathsomeLimbsTrait { Threshold: < 1 }:
                case ShapeShiftTrait shift when shift.Forms.Count < 2 || shift.Forms.Select(f => f.Id).Distinct().Count() != shift.Forms.Count:
                    errors.Add($"{context} / {trait.Name.English}: a shape-shifter needs two forms or more, with distinct ids.");
                    break;
                case AdhesiveTrait adhesive when adhesive.Form is { } adhesiveForm
                    && !monster.Traits.OfType<ShapeShiftTrait>().Any(t => t.Forms.Any(f => f.Id == adhesiveForm)):
                    errors.Add($"{context} / {trait.Name.English}: unknown form \"{adhesiveForm}\".");
                    break;
                case AdhesiveTrait { EscapeDc: < 5 or > 30 }:
                case ReelTrait { Feet: < 5 }:
                case BonusMoveTrait { Feet: < 5 }:
                case RegenerationTrait { HitPoints: < 1 }:
                case TransparentTrait { Dc: < 5 or > 30 }:
                case DeflectMissileTrait deflect when !DiceExpression.TryParse(deflect.Reduction, out _, out _) || !DiceExpression.TryParse(deflect.Damage, out _, out _)
                    || deflect.Recharge is < 2 or > 6 || deflect.Dc is < 5 or > 30:
                case ParryTrait { Bonus: < 1 }:
                case ProtectiveMagicTrait { Dc: < 5 or > 30 } or ProtectiveMagicTrait { PerDay: < 1 }:
                case LegendaryResistanceTrait { PerDay: < 1 }:
                    errors.Add($"{context} / {trait.Name.English}: invalid value.");
                    break;
                case LegendaryResistanceTrait { PerDayInLair: { } lairUses } legendary when lairUses <= legendary.PerDay:
                    errors.Add($"{context} / {trait.Name.English}: perDayInLair ({lairUses}) must be worth more than the normal {legendary.PerDay} uses a day.");
                    break;
            }
        }

        var forms = monster.Traits.OfType<ShapeShiftTrait>().SelectMany(t => t.Forms).Select(f => f.Id).ToHashSet();
        foreach (var attack in monster.Attacks)
        {
            var attackContext = $"{context} / {attack.Id}";
            foreach (var form in attack.Forms.Where(f => !forms.Contains(f)))
                errors.Add($"{attackContext}: unknown form \"{form}\".");
            TryParseDice(attack.Damage, attackContext, errors);
            if (attack.DamageIfGrappled is { } grappledDamage)
                TryParseDice(grappledDamage, attackContext, errors);
            if (attack.ExtraDamageWithAdvantage is { } extra)
                TryParseDice(extra, attackContext, errors);
            if (attack.ExtraDamage is { } other)
                TryParseDice(other, attackContext, errors);
            if ((attack.ExtraDamage is null) != (attack.ExtraDamageType is null))
                errors.Add($"{attackContext}: extraDamage and extraDamageType go together.");
            if (attack.IsRanged && (attack.RangeNormal is not > 0 || attack.RangeLong is not { } longRange || longRange < attack.RangeNormal))
                errors.Add($"{attackContext}: ranged attacks need a normal and a long range.");
            if ((attack.ConditionOnHit is null) != (attack.ConditionOnHitMaxSize is null))
                errors.Add($"{attackContext}: conditionOnHit and conditionOnHitMaxSize go together.");
            if (attack.ConditionOnHitUntil is not null && attack.ConditionOnHit is null)
                errors.Add($"{attackContext}: conditionOnHitUntil needs a conditionOnHit.");
            if (attack.DrainsMaximum && attack.ExtraDamage is null)
                errors.Add($"{attackContext}: drainsMaximum needs extraDamage.");
            if (attack.Grapple is { } grapple && (grapple.EscapeDc is < 5 or > 30 || !attack.IsMelee))
                errors.Add($"{attackContext}: a grapple needs a melee attack and an escape DC between 5 and 30.");
            if (attack.SaveOnHit?.Lasting is { } hitLasting)
                CheckLasting(hitLasting, attack.SaveOnHit.Worsens ?? attack.SaveOnHit.Condition, attack.SaveOnHit.Until, attackContext, errors);
            foreach (var dropped in attack.OnDropToZero)
            {
                if (dropped.FailedBy != 0)
                    errors.Add($"{attackContext}: onDropToZero has no save, so no failedBy.");
                if (dropped.Lasting is { } droppedLasting)
                    CheckLasting(droppedLasting, dropped.Condition, null, attackContext, errors);
            }
            if (attack.SaveOnHit is { Dc: < 5 or > 30 } || attack.CurseDc is < 5 or > 30)
                errors.Add($"{attackContext}: DCs go from 5 to 30.");
            if ((attack.Curse == MonsterCurse.Lycanthropy) != (attack.CurseDc is not null))
                errors.Add($"{attackContext}: a lycanthropy curse needs a curseDc, and only it has one.");
        }
        foreach (var save in monster.SaveAttacks)
        {
            if (save.Area == MonsterArea.Single && save.Shape is not null || save.Area != MonsterArea.Single && save.Shape is null && !ShapelessActions.Contains(save.Id))
                errors.Add($"{context} / {save.Id}: an area action gives its shape, and only an area action.");
            if (save.Damage is { } damage)
                TryParseDice(damage, $"{context} / {save.Id}", errors);
            if ((save.Damage is null) != (save.DamageType is null))
                errors.Add($"{context} / {save.Id}: damage and damageType go together.");
            if (save.Damage is null && save.Condition is null && save.Grapple is null && save.Hindrance is null && !save.CorrodesMetal && !save.Possesses)
                errors.Add($"{context} / {save.Id}: a save action deals damage, inflicts a condition or a hindrance, grapples, corrodes metal or possesses.");
            if (save.RepeatSave && save.Condition is null)
                errors.Add($"{context} / {save.Id}: repeatSave needs a condition.");
            if (save.Worsens is not null && !save.RepeatSave)
                errors.Add($"{context} / {save.Id}: worsens needs repeatSave.");
            if (save.ConditionDamage is { } burning)
            {
                TryParseDice(burning, $"{context} / {save.Id}", errors);
                if (save.Condition is null || save.ConditionDamageType is null)
                    errors.Add($"{context} / {save.Id}: conditionDamage needs a condition and a conditionDamageType.");
            }
            if (save.Until is not null && save.Condition is null)
                errors.Add($"{context} / {save.Id}: until needs a condition.");
            if (save.Lasting is { } lasting)
            {
                if (save.Condition is null)
                    errors.Add($"{context} / {save.Id}: lasting needs a condition.");
                else
                    CheckLasting(lasting, save.Worsens ?? save.Condition.Value, save.Worsens is null ? save.Until : null, $"{context} / {save.Id}", errors);
            }
            if ((save.Also.Count > 0 || save.ConditionUpTo is not null) && save.Condition is null)
                errors.Add($"{context} / {save.Id}: also and conditionUpTo need a condition.");
            foreach (var also in save.Also)
            {
                if (also.FailedBy < 0)
                    errors.Add($"{context} / {save.Id}: failedBy is 0 or more.");
                if (also.Lasting is { } alsoLasting)
                    CheckLasting(alsoLasting, also.Condition, null, $"{context} / {save.Id}", errors);
            }
            if (save.ConditionUpTo is not null && save.Damage is null)
                errors.Add($"{context} / {save.Id}: conditionUpTo needs damage (what a target above it takes).");
            if (save.CharmBreak is not null && save.Condition != Condition.Charmed)
                errors.Add($"{context} / {save.Id}: charmBreak needs the Charmed condition.");
            if ((save.DropsToZeroAt is not null || save.DrainsMaximum) && save.Damage is null)
                errors.Add($"{context} / {save.Id}: dropsToZeroAt and drainsMaximum need damage.");
            if (save.Grapple is not null && save.Area != MonsterArea.Single && save.Grapple.Limit == 1)
                errors.Add($"{context} / {save.Id}: only a single-target save action grapples, unless its grapple holds several creatures.");
            if (save.Dc is < 5 or > 30 || save.Grapple?.EscapeDc is < 5 or > 30)
                errors.Add($"{context} / {save.Id}: DCs go from 5 to 30.");
            if (save.HindranceDice is { } hindranceDice)
                TryParseDice(hindranceDice, $"{context} / {save.Id}", errors);
            if (save.Recharge is < 2 or > 6 || save.PerDay is < 1 || save.RangeFeet < 5)
                errors.Add($"{context} / {save.Id}: invalid recharge, uses per day or range.");
        }
        if (monster.SaveAttacks.Select(a => a.Id).Concat(monster.Attacks.Select(a => a.Id)).Distinct().Count() != monster.SaveAttacks.Count + monster.Attacks.Count)
            errors.Add($"{context}: duplicate attack ids.");
        foreach (var swallow in monster.Traits.OfType<SwallowTrait>())
        {
            TryParseDice(swallow.Damage, $"{context} / swallow", errors);
            if (!monster.Attacks.Any(a => a.Grapple is not null) && !monster.SaveAttacks.Any(a => a.Grapple is not null))
                errors.Add($"{context}: Swallow needs an attack that grapples.");
        }
        if (monster.LegendaryActions is { } legendaryActions)
        {
            var legendaryContext = $"{context} / legendary actions";
            if (legendaryActions.Uses < 1)
                errors.Add($"{legendaryContext}: invalid uses.");
            if (legendaryActions.UsesInLair is { } lairUses && lairUses <= legendaryActions.Uses)
                errors.Add($"{legendaryContext}: usesInLair ({lairUses}) must be worth more than the normal {legendaryActions.Uses} uses.");
            if (legendaryActions.Options.Count == 0)
                errors.Add($"{legendaryContext}: at least one option is needed.");
            if (legendaryActions.Options.Select(o => o.Id).Distinct().Count() != legendaryActions.Options.Count)
                errors.Add($"{legendaryContext}: duplicate option ids.");
            foreach (var option in legendaryActions.Options)
            {
                var optionContext = $"{legendaryContext} / {option.Id}";
                switch (option)
                {
                    case AttackLegendaryAction attack when monster.Attacks.All(a => a.Id != attack.AttackId):
                        errors.Add($"{optionContext}: unknown attack \"{attack.AttackId}\".");
                        break;
                    case SaveAttackLegendaryAction save:
                        if (monster.SaveAttacks.All(a => a.Id != save.SaveAttackId))
                            errors.Add($"{optionContext}: unknown save action \"{save.SaveAttackId}\".");
                        if (save.Heal is { } healDice)
                            TryParseDice(healDice, optionContext, errors);
                        break;
                    case HealLegendaryAction heal:
                        if (heal.Heal is null && heal.TemporaryHitPoints is null)
                            errors.Add($"{optionContext}: a heal option needs healing, Temporary Hit Points, or both.");
                        if (heal.Heal is { } healAmount)
                            TryParseDice(healAmount, optionContext, errors);
                        if (heal.TemporaryHitPoints is { } tempHp)
                            TryParseDice(tempHp, optionContext, errors);
                        if (heal.RangeFeet < 5)
                            errors.Add($"{optionContext}: invalid range.");
                        break;
                    case MoveLegendaryAction move:
                        if (monster.Attacks.All(a => a.Id != move.AttackId))
                            errors.Add($"{optionContext}: unknown attack \"{move.AttackId}\".");
                        if (move.Feet is < 5)
                            errors.Add($"{optionContext}: invalid movement.");
                        break;
                }
            }
        }
    }

    /// <summary>A condition outlasting the fight: a positive time, an end other than the timer or a holder condition, and never one that already ends by itself at a turn.</summary>
    private static void CheckLasting(ConditionLasting lasting, Condition? condition, ConditionEnd? until, string context, List<string> errors)
    {
        if (lasting.Minutes is <= 0 || lasting.Minutes is null && lasting.End == EffectEnd.Timer && lasting.While is null)
            errors.Add($"{context}: lasting needs positive minutes, an end other than the timer, or a condition it lasts while.");
        if (lasting.Wakes && condition != Condition.Unconscious)
            errors.Add($"{context}: only the Unconscious condition wakes.");
        if (lasting.While is { } holder && holder == condition)
            errors.Add($"{context}: a condition cannot last while itself.");
        if (until is not null)
            errors.Add($"{context}: a condition that ends at a turn (until) does not outlast the fight.");
    }

    private static DiceExpression? TryParseDice(string text, string context, List<string> errors)
    {
        if (DiceExpression.TryParse(text, out var expression, out var error))
            return expression;
        errors.Add($"{context}: {error?.English ?? text}");
        return null;
    }

    /// <summary>Average rounded down, as in stat blocks: "3d6" = 10, "2d8+2" = 11.</summary>
    private static int Average(DiceExpression expression) => (int)Math.Floor(expression.Terms.Sum(t => t switch
    {
        DiceTerm d => t.Sign * d.Count * (d.Sides + 1) / 2.0,
        ConstantTerm c => t.Sign * (double)c.Value,
        _ => 0,
    }));
}
