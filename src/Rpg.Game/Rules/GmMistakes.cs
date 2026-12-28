using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// XP given twice: until the next applied action, an award_xp worth the fight that just ended is the GM granting what the engine
/// already gave, or rewarding foes "avoided" by a fight the party lost (small models do both, despite the report). Refused once:
/// if the GM insists, the award is deliberate.
/// </summary>
public sealed class FightExperienceGuard
{
    private HashSet<int>? _won, _lost;

    /// <param name="given">The amounts the GM may repeat: what the fight was worth, each member's share when it differs.</param>
    public void Won(params IEnumerable<int> given) => _won = [.. given.Where(g => g > 0)];

    /// <param name="standing">The XP of each foe still standing; their total counts too.</param>
    public void Lost(IReadOnlyList<int> standing) => _lost = standing.Count == 0 ? null : [.. standing, standing.Sum()];

    /// <summary>An action was applied: what follows is about something else.</summary>
    public void Clear() => _won = _lost = null;

    /// <summary>Why an award of <paramref name="amount"/> is refused, null when it is fine.</summary>
    /// <param name="name">Name of the hero.</param>
    public LocalizedText? Refuses(int amount, string name)
    {
        if (_won?.Contains(amount) == true)
        {
            _won = null;
            return new($"Les {amount} PX de ce combat ont déjà été attribués par le moteur : retire cette action {GmActionNames.AwardXp}.",
                $"The {amount} XP of this fight were already awarded by the engine: remove this {GmActionNames.AwardXp} action.");
        }
        if (_lost?.Contains(amount) == true)
        {
            _lost = null;
            return new($"{name} vient de perdre ce combat : ses adversaires n'ont été ni vaincus ni évités, pas de PX pour eux. Retire cette action {GmActionNames.AwardXp} (si ces PX récompensent autre chose, renvoie ta réponse telle quelle).",
                $"{name} just lost this fight: the foes were neither defeated nor avoided, no XP for them. Remove this {GmActionNames.AwardXp} action (if these XP reward something else, send your answer again unchanged).");
        }
        return null;
    }
}

/// <summary>
/// Names that are experience or money, not an item: a give_item "XP" ×25 handed to a companion besides award_xp (Gemma 4 12B,
/// 2026-12-04) put an item "XP" in their inventory. Only the bare name is refused, counted or not (« Dix pièces d'argent » ×10,
/// 2026-12-27, which also slipped past the net on rewards paid in advance); "Gold Ring" is an item.
/// </summary>
public static class NotAnItem
{
    private static readonly HashSet<string> Experience =
        ["xp", "px", "exp", "experience", "experiencepoint", "experiencepoints", "pointdexperience", "pointsdexperience", "pointsexperience"];

    private static readonly HashSet<string> Money = ["coin", "coins", "money", "piece", "pieces", "argent"];

    /// <summary>Words that count or introduce what follows, left out before the name is read (digits are never part of it).</summary>
    private static readonly HashSet<string> Counts =
    [
        "un", "une", "deux", "trois", "quatre", "cinq", "six", "sept", "huit", "neuf", "dix", "onze", "douze", "quinze", "vingt", "trente", "quarante",
        "cinquante", "soixante", "cent", "cents", "mille", "quelques", "plusieurs", "les", "des", "vos", "ses",
        "a", "an", "one", "two", "three", "four", "five", "seven", "eight", "nine", "ten", "eleven", "twelve", "fifteen", "twenty", "thirty", "forty",
        "fifty", "sixty", "hundred", "thousand", "few", "some", "several", "the", "your",
    ];

    /// <summary>Why <paramref name="name"/> cannot be given as an item, null when it can.</summary>
    /// <param name="coins">The system's coins, normalized (<see cref="Coin"/>, abbreviations).</param>
    public static LocalizedText? Check(string name, IReadOnlySet<string> coins)
    {
        var words = TextKeys.Words(name).ToList();
        var key = new string(string.Concat(words.SkipWhile(w => Counts.Contains(w) || w.All(char.IsDigit))).Where(char.IsLetter).ToArray());
        // "XP" said anywhere is experience too: "Award: 25 XP (Toby's trail found)", "XP (trail reward)" ×25 (2026-12-28).
        if (Experience.Contains(key) || words.Any(w => w is "xp" or "px"))
            return new($"« {name} » est de l'expérience, pas un objet : utilise {GmActionNames.AwardXp} (le moteur partage l'XP avec les compagnons), ou retire cette action si l'XP est déjà accordée.",
                $"\"{name}\" is experience, not an item: use {GmActionNames.AwardXp} (the engine shares XP with the companions), or remove this action if the XP is already granted.");
        return Money.Contains(key) || coins.Contains(key)
            ? new($"« {name} » est de l'argent, pas un objet : utilise {GmActionNames.GiveMoney} (montant et monnaie).",
                $"\"{name}\" is money, not an item: use {GmActionNames.GiveMoney} (amount and currency).")
            : null;
    }

    /// <summary>The names of a coin made of <paramref name="metal"/>: "gold", "gold piece(s)", "gold coin(s)", "pièce(s) d'or", « d'or » (« 10 d'or »).</summary>
    public static IEnumerable<string> Coin(LocalizedText metal)
    {
        var (fr, en) = (TextKeys.Normalize(metal.French), TextKeys.Normalize(metal.English));
        var of = fr.Length > 0 && "aeiou".Contains(fr[0]) ? "d" : "de";
        return [fr, en, en + "piece", en + "pieces", en + "coin", en + "coins", of + fr, $"piece{of}{fr}", $"pieces{of}{fr}"];
    }
}
