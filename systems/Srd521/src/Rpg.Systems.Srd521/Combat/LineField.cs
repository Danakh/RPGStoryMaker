using Rpg.Localization;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// The battlefield without a map: a line of three bands (<see cref="CombatRange"/>) seen from the player character, who is its
/// origin and leads the party. What they do is therefore done by the others: whoever they go toward comes a band closer, whoever
/// they back away from is a band farther. Everyone else moves along the line on their own — a foe coming to the party, a companion
/// or an ally going ahead to meet one, then coming back. Two of them are as many bands apart as there are between them: a foe in
/// melee with a companion gone ahead may be near the player character.
/// </summary>
internal sealed class LineField : IBattlefield
{
    private const int Last = (int)CombatRange.Far;

    /// <summary>The band where each one stands: 0 with the player character.</summary>
    private readonly Dictionary<Combatant, int> _bands = [];

    public int Distance(Combatant a, Combatant b) => Between(a, b).Feet();

    public LocalizedText Describe(Combatant a, Combatant b) => Between(a, b).Name();

    /// <summary>At the same distance from <paramref name="origin"/>, be it on either side.</summary>
    public bool Together(Combatant origin, Combatant a, Combatant b) => Between(origin, a) == Between(origin, b);

    public void Place(Combatant c, CombatRange range) => _bands[c] = (int)range;

    public void PlaceWith(Combatant c, Combatant other) => _bands[c] = At(other);

    public IEnumerable<FieldStep> Toward(Combatant mover, Combatant target)
    {
        for (var range = Between(mover, target); range > CombatRange.Melee; range--)
            yield return new(StepCost(range, range - 1), (range - 1).Feet());
    }

    /// <summary>
    /// Going away is going up the line: nobody passes behind the player character, who walks the longest of the stretches opening
    /// between them and those they leave.
    /// </summary>
    public FieldStep? Away(Combatant mover, IReadOnlyCollection<Combatant> others)
    {
        var bands = Moving(mover, others).Select(At).Where(band => band < Last).ToList();
        if (bands.Count == 0)
            return null;
        int to = At(mover) + 1;
        int nearest = others.Select(o => Math.Min(Last, mover.IsHero ? At(o) + 1 : Math.Abs(to - At(o)))).DefaultIfEmpty(Last).Min();
        return new(bands.Max(band => StepCost((CombatRange)band, (CombatRange)(band + 1))), ((CombatRange)nearest).Feet());
    }

    /// <summary>A band is out of reach of the next one: all those who are in melee.</summary>
    public IReadOnlyList<Combatant> LeftBehind(Combatant mover, Combatant target, IEnumerable<Combatant> others) =>
        [.. others.Where(o => Between(mover, o) == CombatRange.Melee)];

    public void StepToward(Combatant mover, Combatant target)
    {
        if (mover.IsHero)
            _bands[target] = Math.Max(0, At(target) - 1);
        else
            _bands[mover] = At(mover) + Math.Sign(At(target) - At(mover));
    }

    public void StepAway(Combatant mover, IReadOnlyCollection<Combatant> others)
    {
        foreach (var c in Moving(mover, others))
            _bands[c] = Math.Min(Last, At(c) + 1);
    }

    /// <summary>A band farther from <paramref name="from"/>, on the side where <paramref name="target"/> stands; at the end of the line there is nowhere to go. Whatever the feet: a band is the least there is.</summary>
    public void Push(Combatant from, Combatant target, int feet = 10)
    {
        int band = At(target);
        _bands[target] = Math.Clamp(band >= At(from) ? band + 1 : band - 1, 0, Last);
    }

    /// <summary>The movement between two adjacent bands: 25 feet between melee and near, 30 feet between near and far.</summary>
    private static int StepCost(CombatRange from, CombatRange to) => Math.Abs(from.Feet() - to.Feet());

    /// <summary>Those whose band changes when <paramref name="mover"/> goes away: the others when it is the player character.</summary>
    private static IEnumerable<Combatant> Moving(Combatant mover, IReadOnlyCollection<Combatant> others) => mover.IsHero ? others : [mover];

    private CombatRange Between(Combatant a, Combatant b) => (CombatRange)Math.Min(Last, Math.Abs(At(a) - At(b)));

    private int At(Combatant c) => _bands.TryGetValue(c, out int band) ? band
        : throw new InvalidOperationException($"{c.Id} was never placed on the battlefield.");
}
