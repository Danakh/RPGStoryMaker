using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Wizard and Sorcerer levels 6 to 10 in fights: a spell's extra damage (Elemental Affinity, Empowered Evocation: one damage roll of
/// the spell, once per cast) and two Metamagic options on one spell (Sorcery Incarnate while Innate Sorcery is active).
/// </summary>
public sealed partial class Fight
{
    /// <summary>
    /// What Elemental Affinity (Charisma modifier, a spell of the chosen damage type) and Empowered Evocation (Intelligence modifier, a
    /// Wizard spell of the Evocation school) add to ONE damage roll of <paramref name="known"/> dealing <paramref name="type"/>; 0 without them.
    /// </summary>
    internal int SpellExtraDamage(CharacterSpell known, DamageType type)
    {
        var stats = Stats();
        int bonus = 0;
        if (stats.ElementalAffinity == type)
            bonus += Math.Max(0, stats.AbilityModifier(Ability.Charisma));
        if (stats.EmpoweredEvocationSource is not null && known.Spell.School == SpellSchool.Evocation && known.Spell.Lists.Contains("wizard")
            && stats.SpellcastingAbilities.TryGetValue("wizard", out var wizardAbility) && wizardAbility == known.Ability)
            bonus += Math.Max(0, stats.AbilityModifier(Ability.Intelligence));
        return bonus;
    }

    /// <summary>Whether the cast uses the Metamagic option <paramref name="id"/>.</summary>
    private static bool Uses(List<(string Id, LocalizedText Name, int Cost, string[] Words)> options, string id) => options.Any(o => o.Id == id);

    /// <summary>
    /// The Metamagic options of a cast: <paramref name="metamagic"/> is one option id, or several separated by commas (two at most, and only
    /// while Innate Sorcery is active with Sorcery Incarnate); every option is checked and the total cost must be affordable.
    /// </summary>
    private List<(string Id, LocalizedText Name, int Cost, string[] Words)> CheckMetamagics(SpellDefinition spell, string? metamagic)
    {
        var ids = (metamagic ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (ids.Length == 0)
            return [];
        int allowed = Actor.InnateSorcery && Stats().SorceryIncarnateSource is not null ? 2 : 1;
        if (ids.Length > allowed)
            throw new LocalizedException("Une seule option de Métamagie par sort (deux avec Sorcellerie incarnée pendant la Sorcellerie innée).",
                "Only one Metamagic option per spell (two with Sorcery Incarnate while Innate Sorcery is active).");
        if (ids.Distinct().Count() != ids.Length)
            throw new LocalizedException("Une option de Métamagie ne s’applique qu’une fois à un sort.", "A Metamagic option applies only once to a spell.");
        var options = ids.Select(id => CheckMetamagic(spell, id)!.Value).ToList();
        // Arcane Apotheosis (level 20): one Metamagic option per turn costs no Sorcery Points, while Innate Sorcery is active.
        int cost = options.Sum(o => o.Cost) - (ArcaneApotheosisAvailable() ? options[0].Cost : 0);
        if (RemainingSorceryPoints < cost)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Ces options coûtent {cost} points de Sorcellerie.", $"These options cost {cost} Sorcery Points.")));
        return options;
    }
}
