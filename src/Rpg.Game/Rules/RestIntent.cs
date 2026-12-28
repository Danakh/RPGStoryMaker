using Rpg.Game.GameMaster;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>What is wrong with the rest of an answer, compared with what the player said (<see cref="RestIntent.Missed"/>).</summary>
public enum MissedRest
{
    None,
    /// <summary>The player rests and the answer does not do it: the characters would recover in the story only.</summary>
    Forgotten,
    /// <summary>The player sleeps and the answer takes a short break.</summary>
    NightTakenAsBreak,
}

/// <summary>
/// Rests announced in a player's input. Small models narrate them and forget the action. They are read in the kinds of
/// what the input attempts (<see cref="GmIntent.Rest"/>, <see cref="GmIntent.Sleep"/>), never in its words, which took "lay the
/// dead to rest" for one. The rule system says what a rest is worth and words the remark.
/// </summary>
public static class RestIntent
{
    /// <summary>
    /// The rest the answer's <paramref name="actions"/> miss. A rest left for later in <paramref name="remaining"/>, or a fight
    /// started by the answer, covers it. A night counts even when nothing is to be recovered (its hours pass).
    /// </summary>
    /// <param name="intents">What the input attempts, by kind.</param>
    /// <param name="isNight">Whether a rest action is a night's sleep; null when the action's rest is unknown.</param>
    /// <param name="recovers">Whether a short break would give something back to the party now.</param>
    public static MissedRest Missed(IReadOnlyList<GmIntent> intents, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining, Func<GmAction, bool?> isNight, bool recovers)
    {
        var rests = actions.Where(a => a.Type == GmActionNames.Rest).Select(isNight).ToList();
        var announced = intents.Where(i => i is { By: null, Kind: GmIntent.Rest or GmIntent.Sleep }).ToList();
        bool sleeps = announced.Any(i => i.Kind == GmIntent.Sleep);
        if (sleeps && rests.Contains(false) && !rests.Contains(true))
            return MissedRest.NightTakenAsBreak;
        return announced.Count == 0 || actions.Any(a => a.Type is GmActionNames.Rest or GmActionNames.StartCombat)
            || announced.All(i => remaining.Any(r => Likeness.ComesFrom(i.Text, r))) || !sleeps && !recovers
                ? MissedRest.None : MissedRest.Forgotten;
    }
}
