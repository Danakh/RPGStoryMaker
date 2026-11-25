using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Characters;

/// <summary>
/// Character Advancement: a character gains a level as soon as their Experience Points reach the next threshold, up to
/// the <see cref="LevelCap(ClassDefinition)"/> of the class advanced in (<c>ClassDefinition.MaxLevel</c>: the highest level
/// whose class features are in the content; each class declares its own). Hit Points follow the fixed value
/// per level computed by <see cref="CharacterEvaluator"/>; the Hit Points gained are added to the current ones. New choices
/// (spells, Expertise…) show up as pending choices of the evaluation.
/// </summary>
public static class Advancement
{
    /// <summary>Experience Points needed for levels 1 to 20 (Character Advancement table).</summary>
    public static IReadOnlyList<int> ExperienceThresholds { get; } =
        [0, 300, 900, 2700, 6500, 14000, 23000, 34000, 48000, 64000, 85000, 100000, 120000, 140000, 165000, 195000, 225000, 265000, 305000, 355000];

    /// <summary>The highest level a character of <paramref name="class"/> can reach (its content covers every level up to it).</summary>
    public static int LevelCap(ClassDefinition @class) => Math.Min(@class.MaxLevel, ExperienceThresholds.Count);

    /// <summary>
    /// The highest level <paramref name="sheet"/> can ever be asked to reach: the cap of its class, or 20 when multiclassing is
    /// allowed (where <see cref="Apply"/> stops once no class can take the next level).
    /// </summary>
    public static int LevelCap(CharacterSheet sheet, RulesCatalog catalog) =>
        sheet.Multiclassing ? ExperienceThresholds.Count : LevelCap(catalog.Classes[sheet.ClassId]);

    /// <summary>
    /// Whether some class can take level <c>sheet.Level + 1</c>: the initial class (where unchosen levels go) below its cap, or, when
    /// multiclassing, a class the character already has below its cap or a new one they qualify for.
    /// </summary>
    public static bool CanGainLevel(CharacterSheet sheet, RulesCatalog catalog)
    {
        var initial = catalog.Classes[sheet.ClassId];
        var stats = CharacterEvaluator.Evaluate(sheet, catalog).Stats;
        if (stats is null)
            return false;
        if (stats.ClassLevel(initial.Id) < LevelCap(initial))
            return true;
        if (!sheet.Multiclassing || !initial.Qualifies(a => stats.Abilities[a]))
            return false;
        return stats.Classes.Any(c => c.Class != initial && c.Level < LevelCap(c.Class))
            || catalog.Classes.Values.Any(c => stats.ClassLevel(c.Id) == 0 && c.Qualifies(a => stats.Abilities[a]));
    }

    /// <summary>The level <paramref name="experience"/> gives, ignoring the class caps.</summary>
    public static int LevelFor(int experience) => ExperienceThresholds.Count(t => experience >= t);

    /// <summary>Experience Points needed for the next level, or null at level 20.</summary>
    public static int? NextThreshold(int level) => level < ExperienceThresholds.Count ? ExperienceThresholds[level] : null;

    /// <summary>
    /// Raises the level of <paramref name="sheet"/> while its Experience Points allow (up to the level cap of its class).
    /// Returns the sheet unchanged and no note when no level is gained.
    /// </summary>
    public static (CharacterSheet Sheet, LocalizedText? Note) Apply(CharacterSheet sheet, RulesCatalog catalog)
    {
        int target = Math.Min(LevelFor(sheet.Experience), LevelCap(sheet, catalog));
        if (target <= sheet.Level || sheet.Dead)
            return (sheet, null);
        // One level at a time: a level goes to the initial class unless another class is chosen for it, and a class at its cap
        // takes no more. When the initial class is at its cap, one more level is gained (its class is the pending choice).
        if (sheet.Multiclassing)
        {
            int level = sheet.Level;
            var initial = catalog.Classes[sheet.ClassId];
            while (level < target && CanGainLevel(sheet with { Level = level }, catalog))
            {
                bool initialFull = CharacterEvaluator.Evaluate(sheet with { Level = level }, catalog).Stats?.ClassLevel(initial.Id) >= LevelCap(initial);
                level++;
                if (initialFull)
                    break;
            }
            target = level;
            if (target <= sheet.Level)
                return (sheet, null);
        }

        int before = CharacterEvaluator.Evaluate(sheet, catalog).Stats?.MaxHitPoints ?? 0;
        var raised = sheet with { Level = target };
        var evaluation = CharacterEvaluator.Evaluate(raised, catalog);
        int gained = Math.Max(0, (evaluation.Stats?.MaxHitPoints ?? before) - before);
        // A character at 0 Hit Points stays down: the new Hit Points come with the next healing.
        if (raised.CurrentHitPoints > 0)
            raised = raised with { CurrentHitPoints = raised.CurrentHitPoints + gained };

        if (evaluation.Stats?.LevelUpReplacement is not null)
            raised = raised with { LevelUpReplacementReady = true };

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
