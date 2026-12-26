using Rpg.Localization;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>What the place of a fight on a map is known by (the altar, the well): told when the fight starts, then who stands where, for the GM's narration.</summary>
public sealed partial class Fight
{
    private void SayFeatures()
    {
        if (Map is { Features.Count: > 0 } map)
            Say(LocalizedText.Create(l => l.Pick("Les lieux : ", "The place: ") + string.Join(", ", map.Features.Select(f => $"{f.Name[l]} ({f.Cells[0]})")) + "."));
    }

    /// <summary>"Thorin: behind the altar; wolf (dead): by the well.": everyone near a named feature; null on zones, or when nobody is.</summary>
    public LocalizedText? Whereabouts()
    {
        if (Map is not { Features.Count: > 0 } map || Grid is not { } grid)
            return null;
        var placed = Order.Distinct().Where(c => c.SwallowedBy is null && !Absent(c) && grid.Own(c) is not null)
            .Select(c => (Who: c, Where: Beside(map, grid, c))).Where(x => x.Where is not null).ToList();
        return placed.Count == 0 ? null : LocalizedText.Create(l => l.Pick("Où ils sont : ", "Where they are: ")
            + string.Join(l.Pick(" ; ", "; "), placed.Select(p => p.Who.DisplayName[l] + l.Pick(" ", " ") + p.Where![l])) + ".");
    }

    /// <summary>Where a creature stands by the nearest feature, at most two squares away: at it, behind it (from its nearest opponent), by it.</summary>
    private LocalizedText? Beside(TacticalMap map, GridField grid, Combatant c)
    {
        var space = grid.Space(c);
        int Gap(MapFeature feature) => feature.Cells.Min(cell => space.Distance(new Footprint(cell, 1)));
        var feature = map.Features.MinBy(Gap)!;
        int gap = Gap(feature);
        if (gap > 2)
            return null;
        if (gap == 0)
            return LocalizedText.Create(l => l.Pick("au niveau " + Of(feature.Name.French), "at " + feature.Name.English));
        bool behind = Order.Distinct().Where(o => o.OnPartySide != c.OnPartySide && !o.IsDown && o.SwallowedBy is null && !Absent(o) && grid.Own(o) is not null)
            .OrderBy(o => grid.Distance(c, o)).FirstOrDefault() is { } opponent && Between(feature, space, grid.Space(opponent));
        return LocalizedText.Create(l => behind ? l.Pick("derrière " + feature.Name.French, "behind " + feature.Name.English)
            : l.Pick("près " + Of(feature.Name.French), "by " + feature.Name.English));
    }

    /// <summary>Whether the straight line from one space to the other goes over the feature.</summary>
    private static bool Between(MapFeature feature, Footprint from, Footprint to)
    {
        static (double X, double Y) Center(Footprint space) => (space.Anchor.X + space.Side / 2.0, space.Anchor.Y + space.Side / 2.0);
        var (a, b) = (Center(from), Center(to));
        int steps = 4 * (1 + from.Distance(to));
        return Enumerable.Range(0, steps + 1).Select(i => i / (double)steps)
            .Any(t => feature.Cells.Contains(new((int)Math.Floor(a.X + t * (b.X - a.X)), (int)Math.Floor(a.Y + t * (b.Y - a.Y)))));
    }

    /// <summary>French "de" before a name with its article: "le puits" gives "du puits", "les piliers" "des piliers".</summary>
    private static string Of(string name) =>
        name.StartsWith("le ", StringComparison.OrdinalIgnoreCase) ? "du " + name[3..]
        : name.StartsWith("les ", StringComparison.OrdinalIgnoreCase) ? "des " + name[4..]
        : name.Length > 0 && "aeiouyéèêâîôûàh".Contains(char.ToLowerInvariant(name[0])) ? "d’" + name
        : "de " + name;
}
