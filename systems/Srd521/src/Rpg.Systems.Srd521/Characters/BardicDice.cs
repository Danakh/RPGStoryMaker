using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Checks;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// A Bardic Inspiration die a Bard gave a member of the party (<see cref="CharacterSheet.BardicDie"/>): the SRD lets the creature
/// add it to a D20 Test it fails; the engine rolls it on the first failed ability check, saving throw or attack roll it can
/// turn into a success (the die's maximum reaches the missing points), then it is spent.
/// </summary>
public static class BardicDice
{
    /// <summary>The die's number of faces ("1d8" or "d8" → 8), or 0.</summary>
    public static int Faces(string? die) => die is not null && die.IndexOfAny(['d', 'D']) is >= 0 and var at && int.TryParse(die[(at + 1)..], out int faces) ? faces : 0;

    /// <summary>
    /// Adds the die to <paramref name="result"/> when it failed and the die can turn it; returns the line to append to the roll
    /// (null when the die was not used) and the sheet without the die.
    /// </summary>
    public static LocalizedText? Boost(ref CharacterSheet sheet, ref D20TestResult result, IRandomSource random) =>
        result.Success != false || result.Spec.Dc is not { } dc ? null : Boost(ref sheet, ref result, dc, random);

    /// <summary>
    /// Adds the die to an attack roll that missed <paramref name="armorClass"/> when the die can turn it into a hit (never a
    /// natural 1); returns the line to append (null when the die was not used) and the sheet without the die.
    /// </summary>
    public static LocalizedText? BoostAttack(ref CharacterSheet sheet, ref D20TestResult result, int armorClass, IRandomSource random) =>
        result.Natural == 1 || result.Total >= armorClass ? null : Boost(ref sheet, ref result, armorClass, random);

    private static LocalizedText? Boost(ref CharacterSheet sheet, ref D20TestResult result, int dc, IRandomSource random)
    {
        int faces = Faces(sheet.BardicDie);
        if (faces == 0 || result.AutoFailed || dc - result.Total > faces)
            return null;
        int roll = random.NextInt(1, faces);
        var source = new LocalizedText("Inspiration bardique", "Bardic Inspiration");
        result.Setup.AddModifier(source, roll);
        result = result with { Total = result.Total + roll };
        var die = sheet.BardicDie;
        sheet = sheet with { BardicDie = null };
        int total = result.Total;
        bool success = total >= dc;
        return LocalizedText.Create(l => l.Pick($" ({source[l]} : {die} [{roll}] → {total}, {(success ? "réussite" : "échec")})",
            $" ({source[l]}: {die} [{roll}] → {total}, {(success ? "success" : "failure")})"));
    }
}
