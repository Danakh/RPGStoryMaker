namespace Rpg.Tactics;

/// <summary>Where an area can be aimed at: the same answer for the rules and for the interface that draws it.</summary>
public static class GridAims
{
    /// <summary>
    /// The squares an area can be aimed at. One laid at a distance: those within <paramref name="range"/> squares and in sight.
    /// One that starts at its creature: the squares it could cover, which give the direction. None for an Emanation, which goes all around.
    /// </summary>
    public static IReadOnlyList<Cell> Squares(TacticalMap map, GridArea area, Footprint origin, int range) =>
        area.Shape == AreaShape.Emanation ? [] : [.. map.Cells().Where(cell => CanAim(map, area, origin, range, cell))];

    public static bool CanAim(TacticalMap map, GridArea area, Footprint origin, int range, Cell cell)
    {
        bool fromCreature = FromCreature(area);
        return area.Shape != AreaShape.Emanation && map.Contains(cell) && !map.Opaque(cell) && !(fromCreature && origin.Contains(cell))
            && origin.Distance(new Footprint(cell, 1)) <= (fromCreature ? area.Size : range) && GridSight.Visible(map, origin, new Footprint(cell, 1));
    }

    /// <summary>Whether the area starts at the creature that makes it.</summary>
    public static bool FromCreature(GridArea area) => area.FromSelf || area.Shape is AreaShape.Cone or AreaShape.Line or AreaShape.Emanation;
}
