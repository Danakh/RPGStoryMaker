using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Checks;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// College of Lore's Peerless Skill (Bard level 14): a failed ability check or attack roll can be boosted by expending a use
/// of the character's own Bardic Inspiration, rolling the die and adding it; unlike other "boost after seeing the roll"
/// features, the use is spent only when it turns the roll into a success (on a final failure it stays available).
/// </summary>
public static class PeerlessSkill
{
    /// <summary>Ability checks (not saving throws): see <see cref="BoostCore"/>.</summary>
    public static LocalizedText? Boost(CharacterStats stats, ref CharacterSheet sheet, ref D20TestResult result, IRandomSource random)
    {
        if (result.Success != false || result.AutoFailed || result.Spec.Kind != D20TestKind.AbilityCheck || result.Spec.Dc is not { } dc)
            return null;
        return BoostCore(stats, ref sheet, ref result, random, dc);
    }

    /// <summary>Attack rolls that missed <paramref name="armorClass"/> (never a natural 1): see <see cref="BoostCore"/>.</summary>
    public static LocalizedText? BoostAttack(CharacterStats stats, ref CharacterSheet sheet, ref D20TestResult result, int armorClass, IRandomSource random) =>
        result.Natural == 1 || result.Total >= armorClass ? null : BoostCore(stats, ref sheet, ref result, random, armorClass);

    private static LocalizedText? BoostCore(CharacterStats stats, ref CharacterSheet sheet, ref D20TestResult result, IRandomSource random, int dc)
    {
        if (stats.PeerlessSkillSource is not { } source || stats.BardicInspiration is not { } feature || stats.RemainingUses(feature) == 0)
            return null;
        int faces = BardicDice.Faces(stats.BardicInspirationDie);
        if (faces == 0)
            return null;
        int roll = random.NextInt(1, faces);
        result.Setup.AddModifier(source, roll);
        result = result with { Total = result.Total + roll };
        int total = result.Total;
        bool success = total >= dc;
        // Spent only when it turns the roll into a success: a final failure costs nothing.
        if (success)
            sheet = sheet.WithExpendedUse(feature.Id);
        var die = stats.BardicInspirationDie;
        return LocalizedText.Create(l => l.Pick($" ({source[l]} : {die} [{roll}] → {total}, {(success ? "réussite" : "échec, non dépensée")})",
            $" ({source[l]}: {die} [{roll}] → {total}, {(success ? "success" : "failure, not expended")})"));
    }
}
