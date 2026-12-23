using Rpg.Localization;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Where everyone stands in a fight, and the only one to know it (<see cref="Fight.Field"/>): the rules ask it for distances and
/// move through it, so that they are the same on a line of bands (<see cref="LineField"/>) and on a grid. It knows nothing of the
/// rules: what a step costs on top of the distance, who strikes the one who goes away, what waits for them where they arrive are
/// decided by <see cref="Fight"/>. Everyone is placed on entering the fight, and keeps their place once out of it.
/// </summary>
internal interface IBattlefield
{
    /// <summary>The distance between two combatants, in feet: at most <see cref="Fight.Reach"/> when they are in melee.</summary>
    int Distance(Combatant a, Combatant b);

    /// <summary>The distance between two combatants in words, for the log and the views: "in melee", "near (30 ft.)".</summary>
    LocalizedText Describe(Combatant a, Combatant b);

    /// <summary>
    /// Whether <paramref name="a"/> and <paramref name="b"/> stand together as seen from <paramref name="origin"/>: what is aimed
    /// at a group through one of them reaches the other (a Fireball, the second foe of Horde Breaker).
    /// </summary>
    bool Together(Combatant origin, Combatant a, Combatant b);

    /// <summary><paramref name="c"/> enters the fight at <paramref name="range"/> from the party.</summary>
    void Place(Combatant c, CombatRange range);

    /// <summary>
    /// <paramref name="c"/> stands where <paramref name="other"/> does: a creature born of another, a mount and its rider, a member
    /// back with the party.
    /// </summary>
    void PlaceWith(Combatant c, Combatant other);

    /// <summary>The steps that take <paramref name="mover"/> into melee with <paramref name="target"/>, in order; none when it is there.</summary>
    IEnumerable<FieldStep> Toward(Combatant mover, Combatant target);

    /// <summary>The step that takes <paramref name="mover"/> away from <paramref name="others"/>; null when it cannot get farther from any of them.</summary>
    FieldStep? Away(Combatant mover, IReadOnlyCollection<Combatant> others);

    /// <summary>Those of <paramref name="others"/> in melee with <paramref name="mover"/> now, and no longer once it has gone toward <paramref name="target"/>.</summary>
    IReadOnlyList<Combatant> LeftBehind(Combatant mover, Combatant target, IEnumerable<Combatant> others);

    /// <summary><paramref name="mover"/> takes the first step of <see cref="Toward"/>, if there is one.</summary>
    void StepToward(Combatant mover, Combatant target);

    /// <summary><paramref name="mover"/> takes the step of <see cref="Away"/>, if there is one.</summary>
    void StepAway(Combatant mover, IReadOnlyCollection<Combatant> others);

    /// <summary><paramref name="target"/> is pushed <paramref name="feet"/> feet away from <paramref name="from"/>: out of its reach, unless there is nowhere to go.</summary>
    void Push(Combatant from, Combatant target, int feet = 10);
}

/// <summary>A stretch of movement taken in one go: from one band to the next on a line, a square on a grid.</summary>
/// <param name="Cost">The movement it takes, in feet.</param>
/// <param name="Distance">Once there, the distance to the creature it goes toward, or to the nearest of those it goes away from, in feet.</param>
internal readonly record struct FieldStep(int Cost, int Distance);
