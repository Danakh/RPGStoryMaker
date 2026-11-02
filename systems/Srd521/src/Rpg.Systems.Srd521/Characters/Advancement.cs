using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Character Advancement: a character gains a level as soon as their Experience Points reach the next threshold, up to
/// <see cref="MaxLevel"/> (the highest level whose class features are in the content). Hit Points follow the fixed value
/// per level computed by <see cref="CharacterEvaluator"/>; the Hit Points gained are added to the current ones. New choices
/// (spells, Expertise…) show up as pending choices of the evaluation.
/// </summary>
public static class Advancement
{
    /// <summary>Experience Points needed for levels 1 to 20 (Character Advancement table).</summary>
    public static IReadOnlyList<int> ExperienceThresholds { get; } =
        [0, 300, 900, 2700, 6500, 14000, 23000, 34000, 48000, 64000, 85000, 100000, 120000, 140000, 165000, 195000, 225000, 265000, 305000, 355000];

    /// <summary>Highest level supported by the content (class features of levels 1 and 2).</summary>
    public const int MaxLevel = 2;

    /// <summary>The level <paramref name="experience"/> gives, ignoring <see cref="MaxLevel"/>.</summary>
    public static int LevelFor(int experience) => ExperienceThresholds.Count(t => experience >= t);

    /// <summary>Experience Points needed for the next level, or null at level 20.</summary>
    public static int? NextThreshold(int level) => level < ExperienceThresholds.Count ? ExperienceThresholds[level] : null;

    /// <summary>
    /// Raises the level of <paramref name="sheet"/> while its Experience Points allow (up to <see cref="MaxLevel"/>).
    /// Returns the sheet unchanged and no note when no level is gained.
    /// </summary>
    public static (CharacterSheet Sheet, LocalizedText? Note) Apply(CharacterSheet sheet, RulesCatalog catalog)
    {
        int target = Math.Min(LevelFor(sheet.Experience), MaxLevel);
        if (target <= sheet.Level || sheet.Dead)
            return (sheet, null);

        int before = CharacterEvaluator.Evaluate(sheet, catalog).Stats?.MaxHitPoints ?? 0;
        var raised = sheet with { Level = target };
        var evaluation = CharacterEvaluator.Evaluate(raised, catalog);
        int gained = Math.Max(0, (evaluation.Stats?.MaxHitPoints ?? before) - before);
        // A character at 0 Hit Points stays down: the new Hit Points come with the next healing.
        if (raised.CurrentHitPoints > 0)
            raised = raised with { CurrentHitPoints = raised.CurrentHitPoints + gained };

        var @class = catalog.Classes[sheet.ClassId];
        var features = @class.Features.Where(f => f.Level > sheet.Level && f.Level <= target).Select(f => f.Feature.Name).ToList();
        bool choices = evaluation.PendingChoices.Count > 0;
        var note = LocalizedText.Create(l =>
            l.Pick($"Niveau {target} atteint ! +{gained} PV maximum", $"Level {target} reached! +{gained} maximum HP")
            + (features.Count > 0 ? l.Pick(" ; nouvelles aptitudes : ", "; new features: ") + string.Join(", ", features.Select(f => f[l])) : "")
            + (choices ? l.Pick(" ; des choix sont à faire (sorts, compétences…).", "; choices are to be made (spells, skills…).") : "."));
        return (raised, note);
    }
}
