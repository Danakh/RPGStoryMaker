using Rpg.Localization;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Combat in zones (no grid): each enemy is at a distance band from the player character.
/// Melee = within 5 feet (reach), Near = about 30 feet, Far = about 60 feet.
/// </summary>
public enum CombatRange
{
    Melee,
    Near,
    Far,
}

public static class CombatRanges
{
    /// <summary>Distance used for range checks (normal / long range of ranged attacks).</summary>
    public static int Feet(this CombatRange range) => range switch
    {
        CombatRange.Melee => 5,
        CombatRange.Near => 30,
        CombatRange.Far => 60,
        _ => throw new ArgumentOutOfRangeException(nameof(range)),
    };

    /// <summary>Movement needed to go from a band to the adjacent one: 25 feet between Melee and Near, 30 feet between Near and Far.</summary>
    public static int StepCost(CombatRange from, CombatRange to) =>
        Math.Abs((int)from - (int)to) == 1
            ? Math.Abs(from.Feet() - to.Feet())
            : throw new ArgumentException("Only adjacent bands can be crossed in one step.");

    public static LocalizedText Name(this CombatRange range) => LocalizedText.Create(l => range switch
    {
        CombatRange.Melee => l.Pick("au contact", "in melee"),
        CombatRange.Near => l.Pick($"proche ({RulesText.Distance(30, l)})", $"near ({RulesText.Distance(30, l)})"),
        CombatRange.Far => l.Pick($"loin ({RulesText.Distance(60, l)})", $"far ({RulesText.Distance(60, l)})"),
        _ => throw new ArgumentOutOfRangeException(nameof(range)),
    });

    public static bool TryParse(string? text, out CombatRange range)
    {
        range = default;
        var key = text is null ? "" : RulesText.Normalize(text);
        foreach (var (value, names) in new[]
                 {
                     (CombatRange.Melee, new[] { "melee", "contact", "aucontact" }),
                     (CombatRange.Near, new[] { "near", "proche" }),
                     (CombatRange.Far, new[] { "far", "loin" }),
                 })
        {
            if (names.Contains(key))
            {
                range = value;
                return true;
            }
        }
        return false;
    }
}
