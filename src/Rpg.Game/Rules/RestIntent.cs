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
/// what the input attempts (<see cref="GmIntent.Rest"/>, <see cref="GmIntent.Sleep"/>); when not known, in its words, in
/// either language ("je panse mes blessures", "I go to bed"), which mistakes "lay the dead to rest" for one. The rule system says
/// what a rest is worth and words the remark.
/// </summary>
public static class RestIntent
{
    private static readonly HashSet<string> SleepWords = new(StringComparer.Ordinal)
    {
        "dors", "dort", "dormir", "dormons", "endors", "endormir", "sommeil", "nuit", "sleep", "sleeps", "sleeping", "night", "overnight",
    };

    /// <summary>Pronouns before a reflexive "reposer" ("je me repose", "se reposer"): "reposer le calice" puts it back.</summary>
    private static readonly HashSet<string> ReflexiveWords = new(StringComparer.Ordinal) { "me", "m", "se", "s", "nous", "te", "t", "vous" };

    /// <summary>Words before "repos" meaning a rest ("un peu de repos", "un court repos"; not "rendre le repos aux morts").</summary>
    private static readonly HashSet<string> RestArticleWords = new(StringComparer.Ordinal) { "un", "petit", "court", "long", "de", "du" };

    private static readonly HashSet<string> RecoverVerbs = new(StringComparer.Ordinal)
    {
        "recuperer", "recupere", "recuperes", "recuperons", "recuperez", "reprendre", "reprends", "reprend", "reprenons", "reprenez",
        "retrouver", "retrouve", "retrouvons", "regain", "regains", "catch", "recover", "recovers",
    };

    private static readonly HashSet<string> StrengthWords = new(StringComparer.Ordinal)
    {
        "force", "forces", "energie", "energies", "souffle", "strength", "energy", "breath",
    };

    private static readonly HashSet<string> SpendVerbs = new(StringComparer.Ordinal) { "passe", "passer", "passons", "spend", "spends", "spending" };

    /// <summary>
    /// The rest the answer's <paramref name="actions"/> miss. A rest left for later in <paramref name="remaining"/>, or a fight
    /// started by the answer, covers it. A night counts even when nothing is to be recovered (its hours pass), except one still
    /// to come ("a drink before going to bed").
    /// </summary>
    /// <param name="intents">What the input attempts, by kind: read instead of its words when known (null: not known).</param>
    /// <param name="isNight">Whether a rest action is a night's sleep; null when the action's rest is unknown.</param>
    /// <param name="recovers">Whether a short break would give something back to the party now.</param>
    public static MissedRest Missed(string input, IReadOnlyList<GmIntent>? intents, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining, Func<GmAction, bool?> isNight, bool recovers)
    {
        var rests = actions.Where(a => a.Type == GmActionNames.Rest).Select(isNight).ToList();
        if (intents is not null)
        {
            var announced = intents.Where(i => i is { By: null, Kind: GmIntent.Rest or GmIntent.Sleep }).ToList();
            bool sleeps = announced.Any(i => i.Kind == GmIntent.Sleep);
            if (sleeps && rests.Contains(false) && !rests.Contains(true))
                return MissedRest.NightTakenAsBreak;
            return announced.Count == 0 || actions.Any(a => a.Type is GmActionNames.Rest or GmActionNames.StartCombat)
                || announced.All(i => remaining.Any(r => Likeness.ComesFrom(i.Text, r))) || !sleeps && !recovers
                    ? MissedRest.None : MissedRest.Forgotten;
        }
        var words = TextKeys.Words(input).ToArray();
        if (words.Any(SleepWords.Contains) && rests.Contains(false) && !rests.Contains(true))
            return MissedRest.NightTakenAsBreak;
        if (!Announces(words) || actions.Any(a => a.Type is GmActionNames.Rest or GmActionNames.StartCombat) || remaining.Any(r => Announces([.. TextKeys.Words(r)])))
            return MissedRest.None;
        bool sleepsNow = AnnouncesSleep(words) && !words.Any(w => w is "avant" or "before");
        return sleepsNow || recovers ? MissedRest.Forgotten : MissedRest.None;
    }

    private static bool Announces(string[] words)
    {
        for (int i = 0; i < words.Length; i++)
        {
            var word = words[i];
            var before = i > 0 ? words[i - 1] : "";
            var after = i + 1 < words.Length ? words[i + 1] : "";
            if (word is "reposer" or "repose" or "reposes" or "reposons" or "reposez" && ReflexiveWords.Contains(before))
                return true;
            if (word == "repos" && (RestArticleWords.Contains(before) || after is "court" or "long"))
                return true;
            if (word is "pause" or "breather" or "resting" or "recuperate" or "panse" or "panser" or "pansons" or "pansez")
                return true;
            if (word == "rest" && before is "i" or "we" or "to" or "a" or "short" or "long" or "and" or "me")
                return true;
            // "I take a break", not "a break in the wall".
            if (word == "break" && words.Any(w => w is "take" or "takes" or "taking"))
                return true;
            if (word is "tend" or "bind" && words.Any(w => w is "wound" or "wounds"))
                return true;
        }
        return AnnouncesSleep(words) || words.Any(RecoverVerbs.Contains) && words.Any(StrengthWords.Contains);
    }

    /// <summary>Whether the character goes to sleep ("je vais me coucher", "I go to bed"; not a sleep spell, nor putting goblins to sleep).</summary>
    private static bool AnnouncesSleep(string[] words) => words.Select((word, i) => (word, before: i > 0 ? words[i - 1] : "")).Any(w =>
        w.word is "dors" or "dormir" or "dormons"
        || w.word is "coucher" or "couche" or "couchons" && ReflexiveWords.Contains(w.before)
        || w.word is "sleep" && w.before is "i" or "we" or "to" or "and"
        || w.word is "nuit" or "night" && w.before is "la" or "the" && words.Any(SpendVerbs.Contains)
        || w.word == "bed" && w.before == "to");
}
