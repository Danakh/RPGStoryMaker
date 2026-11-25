using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Checks;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Fiend Patron's Dark One's Own Luck (level 6): +1d10 added to a failed ability check or saving throw, after seeing the roll,
/// when the die can turn it into a success. One use at most per roll; Charisma modifier (minimum 1) uses per Long Rest.
/// </summary>
public static class DarkOnesOwnLuck
{
    /// <summary>
    /// Adds the die to <paramref name="result"/> when it failed and 1d10 can turn it; returns the line to append to the roll
    /// (null when not used) and the sheet with one use expended.
    /// </summary>
    public static LocalizedText? Boost(CharacterStats stats, ref CharacterSheet sheet, ref D20TestResult result, IRandomSource random)
    {
        if (stats.DarkOnesOwnLuck is not { } feature || stats.RemainingUses(feature) == 0 || result.Success != false || result.AutoFailed
            || result.Spec.Kind == D20TestKind.AttackRoll || result.Spec.Dc is not { } dc || dc - result.Total > 10)
            return null;
        int roll = random.NextInt(1, 10);
        var source = feature.Name;
        result.Setup.AddModifier(source, roll);
        result = result with { Total = result.Total + roll };
        sheet = sheet.WithExpendedUse(feature.Id);
        int total = result.Total;
        bool success = total >= dc;
        return LocalizedText.Create(l => l.Pick($" ({source[l]} : 1d10 [{roll}] → {total}, {(success ? "réussite" : "échec")})",
            $" ({source[l]}: 1d10 [{roll}] → {total}, {(success ? "success" : "failure")})"));
    }
}
