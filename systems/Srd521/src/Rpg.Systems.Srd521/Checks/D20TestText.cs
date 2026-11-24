using System.Text;
using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Checks;

/// <summary>Readable rendering of a d20 test result: advantage sources, dice, modifiers, total and outcome.</summary>
public static class D20TestText
{
    /// <summary>E.g. "Wisdom (Perception) check [Advantage: GM]: [14, (6)] +1 WIS +2 Proficiency = 17 vs DC 15 → success".</summary>
    public static LocalizedText Describe(D20TestResult result, LocalizedText label) => LocalizedText.Create(l =>
    {
        var sb = new StringBuilder(label[l]);
        if (result.Mode != RollMode.Normal)
        {
            var sources = result.Setup.AdvantageSources.Where(s => s.Mode == result.Mode).Select(s => s.Source[l])
                .Concat(result.Spec.Situational == result.Mode ? [l.Pick("MJ", "GM")] : []);
            sb.Append($" [{result.Mode.Name()[l]}{l.Pick(" : ", ": ")}{string.Join(", ", sources)}]");
        }
        else if (result.Setup.AdvantageSources.Count > 0 || result.Spec.Situational != RollMode.Normal)
        {
            sb.Append(l.Pick(" [Avantage et Désavantage s’annulent]", " [Advantage and Disadvantage cancel out]"));
        }

        sb.Append(l.Pick(" : [", ": [")).AppendJoin(", ", result.Dice.Select(d => d.Kept ? $"{d.Value}" : $"({d.Value})")).Append(']');
        if (result.Setup.MinimumNaturalSource is { } talent && result.Dice.FirstOrDefault(d => d.Kept) is { } kept && kept.Value < result.Natural)
            sb.Append($" → {result.Natural} ({talent[l]})");
        foreach (var modifier in result.Setup.Modifiers)
            sb.Append($" {RulesText.Signed(modifier.Value)} {modifier.Source[l]}");
        sb.Append($" = {result.Total}");

        if (result.Spec.Dc is { } dc)
            sb.Append(l.Pick($" contre DD {dc}", $" vs DC {dc}"));
        sb.Append(Outcome(result)[l]);
        return sb.ToString();
    });

    /// <summary>" → success", " → failure", " → automatic failure (Paralyzed)", or nothing without a DC.</summary>
    public static LocalizedText Outcome(D20TestResult result) => LocalizedText.Create(l =>
        result.AutoFailed
            ? l.Pick(" → échec automatique (", " → automatic failure (") + string.Join(", ", result.Setup.AutoFailSources.Select(s => s[l])) + ")"
            : result.Success is { } success
                ? success ? l.Pick(" → réussite", " → success") : l.Pick(" → échec", " → failure")
                : "");
}
