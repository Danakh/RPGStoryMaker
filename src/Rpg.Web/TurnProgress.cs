using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>
/// What the turn being played has shown so far, from the events it sends before its result (the game hub's messages, or the
/// engine in the page): the outputs already produced and the narration as the GM writes it. Empty outside a turn.
/// </summary>
/// <param name="fightResolved">
/// The fight as it stands before the GM narrates (an ended one in its last state: the last foe down), to show at once instead of
/// the state before the command until the end of the turn.
/// </param>
public sealed class TurnProgress(Action<EncounterUpdateDto> fightResolved) : IGameTurnEvents
{
    private readonly List<GameOutputDto> _outputs = [];
    private bool _playing;
    private string _streamed = "";

    // The narration of an answer the GM was asked to correct: the new answer often repeats it, so it stays on screen
    // while the new narration is the beginning of it (no flicker of an identical text).
    private string _retried = "";

    public IReadOnlyList<GameOutputDto> Outputs => _outputs;

    /// <summary>The narration being written; empty: none yet.</summary>
    public string Narration => _retried.Length > 0 && _retried.StartsWith(_streamed, StringComparison.Ordinal) ? _retried : _streamed;

    /// <summary>The GM announced a roll or a fight before its narration: that narration is not streamed (it is dropped before the dice).</summary>
    public bool Withheld { get; private set; }

    /// <summary>The player's command of the fight is resolved: the GM is now narrating.</summary>
    public bool FightResolved { get; private set; }

    /// <summary>Something new to show (at each piece of the narration).</summary>
    public event Action? Changed;

    public void Begin()
    {
        Clear();
        _playing = true;
    }

    /// <summary>The turn is over: its result says everything, an event arriving late is ignored.</summary>
    public void End()
    {
        _playing = false;
        Clear();
    }

    private void Clear()
    {
        _outputs.Clear();
        ClearNarration();
        FightResolved = false;
    }

    private void ClearNarration()
    {
        _streamed = "";
        _retried = "";
        Withheld = false;
    }

    private void Update(Action change)
    {
        if (!_playing)
            return;
        change();
        Changed?.Invoke();
    }

    public void NarrationDelta(string text) => Update(() => _streamed += text);

    public void NarrationDiscarded() => Update(ClearNarration);

    public void NarrationWithheld() => Update(() =>
    {
        ClearNarration();
        Withheld = true;
    });

    public void NarrationRetried() => Update(() =>
    {
        if (_streamed.Length > 0)
            _retried = _streamed;
        _streamed = "";
    });

    public void EncounterUpdated(EncounterUpdateDto update) => Update(() =>
    {
        FightResolved = true;
        fightResolved(update);
    });

    public void Output(GameOutputDto output) => Update(() =>
    {
        // Any output ends the streamed text: a narration replaces it, other outputs come after the answer.
        if (output.Kind == "narration")
            ClearNarration();
        else
            _retried = "";
        Withheld = false;
        _outputs.Add(output);
    });
}
