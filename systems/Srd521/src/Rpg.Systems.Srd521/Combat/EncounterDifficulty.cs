using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

public enum EncounterDifficultyLevel
{
    /// <summary>Within the Low budget.</summary>
    Low,
    Moderate,
    High,
    /// <summary>Above the High budget: potentially deadly.</summary>
    BeyondHigh,
}

/// <summary>
/// Encounter difficulty by the SRD 5.2.1 XP budget ("Combat Encounters"): the XP budget per character of the party's level,
/// times the number of characters (one in solo play), compared with the total XP of the monsters.
/// </summary>
public sealed record EncounterDifficulty(int TotalExperience, int Low, int Moderate, int High)
{
    public EncounterDifficultyLevel Level =>
        TotalExperience > High ? EncounterDifficultyLevel.BeyondHigh
        : TotalExperience > Moderate ? EncounterDifficultyLevel.High
        : TotalExperience > Low ? EncounterDifficultyLevel.Moderate
        : EncounterDifficultyLevel.Low;

    public static EncounterDifficulty Evaluate(IReadOnlyList<int> characterLevels, IEnumerable<MonsterDefinition> monsters)
    {
        if (characterLevels.Count == 0 || characterLevels.Any(l => l is < 1 or > 20))
            throw new ArgumentException("Character levels must be between 1 and 20.", nameof(characterLevels));
        int low = 0, moderate = 0, high = 0;
        foreach (var level in characterLevels)
        {
            var budget = ChallengeRatings.BudgetPerCharacter[level - 1];
            low += budget.Low;
            moderate += budget.Moderate;
            high += budget.High;
        }
        return new EncounterDifficulty(monsters.Sum(m => m.Experience), low, moderate, high);
    }

    public static LocalizedText Name(EncounterDifficultyLevel level) => level switch
    {
        EncounterDifficultyLevel.Low => new("Faible", "Low"),
        EncounterDifficultyLevel.Moderate => new("Modérée", "Moderate"),
        EncounterDifficultyLevel.High => new("Élevée", "High"),
        _ => new("Au-delà d’Élevée (potentiellement mortelle)", "Beyond High (potentially deadly)"),
    };

    /// <summary>"Difficulté Modérée (75 PX ; budgets Faible 50, Modérée 75, Élevée 100)".</summary>
    public LocalizedText Describe() => LocalizedText.Create(l => l.Pick(
        $"Difficulté {Name(Level)[l]} ({TotalExperience} PX ; budgets Faible {Low}, Modérée {Moderate}, Élevée {High})",
        $"{Name(Level)[l]} difficulty ({TotalExperience} XP; budgets Low {Low}, Moderate {Moderate}, High {High})"));
}
