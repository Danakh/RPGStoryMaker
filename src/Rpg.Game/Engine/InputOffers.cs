using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// What is offered to the player as their next input: what the GM left for later in the last one, the GM's suggestions, the
/// system's and the town's; never what the model declined to answer.
/// </summary>
internal sealed class InputOffers(GameEngine engine) : EnginePart(engine)
{
    /// <summary>A GM answer set <see cref="GameSession.Remaining"/> during this call: shown once the turn hands over to the player.</summary>
    private bool _remainingChanged;

    /// <summary>The suggestions offered before the player's latest input, recalled to the GM so that it offers others (not saved).</summary>
    public IReadOnlyList<string> Previous { get; private set; } = [];

    /// <summary>The player took their turn: nothing is offered until the GM answers.</summary>
    public void Close()
    {
        Session.Remaining.Clear();
        Previous = [.. Session.Suggestions];
        Session.Suggestions.Clear();
    }

    /// <summary>
    /// What an answer of the GM leaves for later and suggests. Only what the player asked for can be left for later: a model put the
    /// scene's objective there ("drive the gang off"), shown as the player's own wish, then told to the GM as such
    /// (<see cref="GmPrompts.StillWanted"/>), who opened the next scene with the character already inside the lair.
    /// </summary>
    public void Take(GmResponse response)
    {
        Session.Remaining.Clear();
        Session.Remaining.AddRange((response.Remaining ?? []).Where(AskedByPlayer));
        _remainingChanged = true;
        Suggest(response.Suggestions ?? []);
    }

    /// <summary>Whether the player's last input holds this intent; false when they have not spoken yet.</summary>
    private bool AskedByPlayer(string intent) =>
        Session.Log.OfType<PlayerActed>().LastOrDefault() is { } input && Likeness.ComesFrom(intent, input.Text);

    /// <summary>Offers what the GM suggests, without what was left for later nor the same thing twice.</summary>
    public void Suggest(IReadOnlyList<string> suggestions)
    {
        Session.Suggestions.Clear();
        if (Options.SuggestActions)
            Session.Suggestions.AddRange(suggestions
                .Where(s => !Session.Remaining.Any(r => WorldState.SameName(r, s)))
                .Aggregate(new List<string>(), (kept, s) => kept.Any(k => Likeness.SameSuggestion(k, s)) ? kept : [.. kept, s])
                .Take(GmResponse.MaxSuggestions)
                .OrderBy(LeadsAwayEarly));
    }

    /// <summary>
    /// A suggestion that takes the character out of the current adventure scene while its planned rewards are still to earn
    /// (and before the scene drags on): shown after the others. Claude Haiku offered "leave the crypt" first with the chalice
    /// still in hand, and the automatic player, who takes the first suggestion, left the adventure's climax unplayed.
    /// </summary>
    private bool LeadsAwayEarly(string suggestion) =>
        Adventure is not null && Session.Adventure is { Completed: false } progress && !Adventure.FindScene(progress.SceneId)!.IsFinal
        && Director.AdventureSceneInputs() < AdventureActions.StalledSceneNudge && AdventureActions.AvailableRewards(Adventure, progress).Any()
        && AdventureActions.LeadsAway(Adventure, progress, suggestion);

    /// <summary>The turn ends: adds what the system and the town suggest, and tells the player what was left for later, once they may act again.</summary>
    public void Complete(TurnOutputs outputs)
    {
        // The system's suggestions first (lighting a lamp in the dark…), unless the GM already made them.
        if (AwaitsPlayer)
        {
            Perceive();
            foreach (var suggested in PartyRules.SuggestedInputs.Reverse())
                if (!Session.Suggestions.Concat(Session.Remaining).Any(s => WorldState.SameName(s, suggested[Language])))
                    Session.Suggestions.Insert(0, suggested[Language]);
            if (Options.SuggestActions)
                Town.SuggestBoard();
            // What settles the event under way comes first: it does not wait.
            if (Options.SuggestActions)
                foreach (var input in Events.Suggested.Reverse())
                {
                    Session.Suggestions.RemoveAll(s => WorldState.SameName(s, input));
                    Session.Suggestions.Insert(0, input);
                }
        }
        DropRefused();
        if (_remainingChanged && AwaitsPlayer && Session.Remaining.Count > 0)
        {
            outputs.Note(GmPrompts.Deferred(Session.Remaining));
            Log(new InputDeferred([.. Session.Remaining]));
            _remainingChanged = false;
        }
    }

    /// <inheritdoc cref="GameEngine.RecordRefusedInput"/>
    public void RecordRefusedInput(string text)
    {
        var refused = Session.Story.RefusedInputs;
        if (string.IsNullOrWhiteSpace(text) || IsRefusedInput(text))
            return;
        refused.Add(text.Trim());
        if (refused.Count > StoryState.MaxRefusedInputs)
            refused.RemoveRange(0, refused.Count - StoryState.MaxRefusedInputs);
        DropRefused();
    }

    /// <inheritdoc cref="GameEngine.IsRefusedInput"/>
    public bool IsRefusedInput(string text) =>
        Session.Story.RefusedInputs.Any(r => TextKeys.Normalize(r) == TextKeys.Normalize(text));

    /// <summary>Takes the refused inputs out of what is offered to the player (the GM may suggest one again).</summary>
    private void DropRefused()
    {
        if (Session.Story.RefusedInputs.Count == 0)
            return;
        Session.Suggestions.RemoveAll(IsRefusedInput);
        Session.Remaining.RemoveAll(IsRefusedInput);
    }
}
