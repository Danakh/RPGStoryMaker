namespace Rpg.Game.Rules;

/// <summary>
/// What the system's part of the GM's catalog may be narrowed to for the coming calls (docs/ARCHITECTURE.md, T11): the
/// catalog grows with the content (hundreds of creatures), the GM's schema and prompt must not.
/// </summary>
/// <param name="Levels">The levels of the living members of the party, the hero first.</param>
/// <param name="Creatures">
/// The creatures the content in play names (world NPCs' creatures, the foes and NPCs of the current adventure): always
/// offered, whatever their strength.
/// </param>
public sealed record GmContext(IReadOnlyList<int> Levels, IReadOnlySet<string> Creatures)
{
    /// <summary>No narrowing: a party unknown, no creature named (prompt fingerprints, tools).</summary>
    public static readonly GmContext None = new([], new HashSet<string>());

    /// <summary>The hero comes from our world (<see cref="IPlayerCharacter.Origin"/>): a system may offer the actions of such a hero.</summary>
    public bool Isekai { get; init; }

    public bool SameAs(GmContext other) => Levels.SequenceEqual(other.Levels) && Creatures.SetEquals(other.Creatures) && Isekai == other.Isekai;
}
