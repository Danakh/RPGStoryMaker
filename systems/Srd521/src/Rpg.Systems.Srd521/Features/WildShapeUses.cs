using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Spending a use of Wild Shape, for Wild Shape itself and for what costs one (Nature's Sanctuary, Nature Magician): with
/// Wild Resurgence and no use left, a spell slot gives one back first.
/// </summary>
public static class WildShapeUses
{
    /// <summary>Whether a use of Wild Shape can be spent now (one left, or a spell slot for Wild Resurgence).</summary>
    public static bool CanSpend(CharacterStats stats) =>
        stats.WildShape is { } feature
        && (stats.RemainingUses(feature) > 0 || (stats.WildResurgence && Enumerable.Range(1, stats.SpellSlots.Count).Any(level => stats.RemainingSlots(level) > 0)));

    /// <summary>Spends a use of Wild Shape on the actor's sheet. Throws when impossible.</summary>
    public static void Spend(IRulesContext context)
    {
        var stats = context.Stats;
        if (stats.WildShape is not { } feature)
            throw new LocalizedException("Aptitude Forme sauvage absente.", "No Wild Shape feature.");
        if (stats.RemainingUses(feature) == 0)
        {
            int slot = Enumerable.Range(1, stats.SpellSlots.Count).FirstOrDefault(level => stats.RemainingSlots(level) > 0);
            if (!stats.WildResurgence || slot == 0)
                throw new LocalizedException("Plus d’utilisation de Forme sauvage (repos nécessaire).", "No Wild Shape use left (rest needed).");
            context.Sheet = context.Sheet.WithExpendedUse(CharacterStats.SpellSlotId(slot)).WithExpendedUse(feature.Id, -1);
            context.Say(LocalizedText.Create(l => l.Pick($"  Regain sauvage : un emplacement du niveau {slot} redonne une utilisation de Forme sauvage.",
                $"  Wild Resurgence: a level {slot} spell slot gives back a use of Wild Shape.")));
        }
        context.Sheet = context.Sheet.WithExpendedUse(feature.Id);
    }
}
