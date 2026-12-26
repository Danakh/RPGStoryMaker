namespace Rpg.Core.Dice;

/// <summary>
/// Dice that can be taken back: from <see cref="Begin"/> on, every roll of <paramref name="inner"/> is kept, and <see cref="Rewind"/> has
/// the same ones come again, in order, before new ones are rolled. What lets a rule system stop in the middle of something to ask the
/// player, then do it again from the start with the answer (a Reaction).
/// </summary>
public sealed class RewindableDice(IRandomSource inner) : IRandomSource
{
    private readonly List<int> _rolls = [];
    private int _next;
    private bool _keeping;

    /// <summary>What was rolled since <see cref="Begin"/>, to be saved.</summary>
    public IReadOnlyList<int> Rolls => _rolls;

    /// <summary>Starts keeping the rolls; <paramref name="rolls"/>: those already made, which come first.</summary>
    public void Begin(IEnumerable<int>? rolls = null)
    {
        _rolls.Clear();
        _rolls.AddRange(rolls ?? []);
        _next = 0;
        _keeping = true;
    }

    public void Rewind() => _next = 0;

    /// <summary>Nothing will be taken back any more.</summary>
    public void End()
    {
        _rolls.Clear();
        _next = 0;
        _keeping = false;
    }

    public int NextInt(int minInclusive, int maxInclusive)
    {
        if (_next < _rolls.Count)
        {
            int kept = _rolls[_next];
            if (kept >= minInclusive && kept <= maxInclusive)
            {
                _next++;
                return kept;
            }
            // Something went another way than the first time: the rest of the rolls mean nothing.
            _rolls.RemoveRange(_next, _rolls.Count - _next);
        }
        int roll = inner.NextInt(minInclusive, maxInclusive);
        if (_keeping)
        {
            _rolls.Add(roll);
            _next = _rolls.Count;
        }
        return roll;
    }
}
