using Rpg.Localization;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// The distances of a fight without a map: where an encounter starts, how it is told, and the bands of its battlefield
/// (<see cref="LineField"/>). Melee = within 5 feet (reach), Near = about 30 feet, Far = about 60 feet. The rules themselves
/// count in feet (<see cref="Fight.Distance"/>).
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

    /// <summary>The band a distance in feet falls in: melee within 5 feet, near up to 45, far beyond.</summary>
    public static CombatRange Of(int feet) => feet <= 5 ? CombatRange.Melee : feet <= 45 ? CombatRange.Near : CombatRange.Far;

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
