using System.Text.Json.Serialization;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Definitions;

/// <summary>
/// The area of effect a rule gives, in feet (SRD "Area of Effect"): read square by square on a map, where it catches whoever stands
/// in it, friends included. Without a map the fight counts by zones (<see cref="SpellArea"/>, <see cref="MonsterArea"/>).
/// </summary>
/// <param name="Type">A Cylinder is a Sphere seen from above.</param>
/// <param name="Feet">Radius, length, side or distance.</param>
public sealed record AreaOfEffect(AreaShape Type, int Feet)
{
    /// <summary>The width of a Line or the thickness of a wall.</summary>
    public int WidthFeet { get; init; } = GridFeet;

    /// <summary>A Cube set against its caster (Thunderwave). Cones, Lines and Emanations always come from their creature.</summary>
    public bool FromSelf { get; init; }

    /// <summary>"Each creature of your choice", "each enemy": the side of whoever makes it is spared.</summary>
    public bool Choice { get; init; }

    /// <summary>Creature types it never affects ("isn't an Undead", "demons succeed automatically").</summary>
    public IReadOnlyList<string> Spares { get; init; } = [];

    /// <summary>How much larger for each spell slot level above the spell's (Confusion).</summary>
    public int FeetPerLevel { get; init; }

    private const int GridFeet = 5;

    /// <summary>Whether it starts at the creature that makes it, who is then out of it, and is aimed in a direction.</summary>
    [JsonIgnore] public bool FromCreature => FromSelf || Type is AreaShape.Cone or AreaShape.Line or AreaShape.Emanation;

    /// <summary>Nothing to aim: it goes all around.</summary>
    [JsonIgnore] public bool AllAround => Type == AreaShape.Emanation;

    [JsonIgnore] public GridArea OnGrid => new(Type, Math.Max(1, Feet / GridFeet), Math.Max(1, WidthFeet / GridFeet), FromSelf);

    public AreaOfEffect Upcast(int levels) => FeetPerLevel == 0 || levels <= 0 ? this : this with { Feet = Feet + levels * FeetPerLevel };
}
