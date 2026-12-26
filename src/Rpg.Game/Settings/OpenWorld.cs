using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>Another place the hero may live in during an open-world campaign.</summary>
/// <param name="Guild">Id of the place where quests are taken there; null: anywhere.</param>
/// <param name="Life">For the GM: what it offers between two adventures.</param>
public sealed record OtherHub(string Place, string? Guild = null, LocalizedText? Life = null);

/// <summary>
/// An open-world campaign (<see cref="CampaignDefinition.OpenWorld"/>): instead of playing its adventures in order, the
/// character lives in a town (the hub) and chooses what to do next among a few quests posted on a guild's board and the next
/// floor of a dungeon. Between two adventures there is always a slice-of-life scene in the town (shopping, the inn, rumors),
/// which the player may skip by taking a quest or going to the dungeon at once.
/// </summary>
/// <param name="Hub">Id of the town the character comes back to between two adventures (a place of the campaign or its world).</param>
/// <param name="Guild">Id of the place where quests are taken (the Adventurers' Guild), inside the hub; null: anywhere in town.</param>
/// <param name="Dungeon">Ids of the adventures that are the floors of the dungeon, in the order they are delved (each one of the
/// campaign's <see cref="CampaignDefinition.Adventures"/>).</param>
/// <param name="Quests">Ids of the independent adventures of the world it offers: on the board, or by an event. They do not follow
/// one another and stay outside <see cref="CampaignDefinition.Adventures"/>, which holds a sequence only.</param>
/// <param name="DungeonPlace">Id of the place of the dungeon's entrance; null: none named.</param>
/// <param name="Board">How many quests are posted at once.</param>
/// <param name="Life">For the GM: what the town offers between two adventures (shops, inn, temple, rumors, people to meet).</param>
/// <param name="Generic">Generic quests posted among the written ones; null: none.</param>
/// <param name="OtherHubs">Where the hero may live later in the campaign (a ship, new headquarters), once an effect moves them there (<see cref="WorldEffect.Hub"/>).</param>
/// <param name="Respite">Days of the game without a new imposed quest once one is over (<see cref="ImposedQuest"/>).</param>
public sealed record OpenWorldDefinition(string Hub, string? Guild = null, IReadOnlyList<string>? Dungeon = null, string? DungeonPlace = null,
    int Board = 3, LocalizedText? Life = null, IReadOnlyList<string>? Quests = null, GenericQuests? Generic = null, int Respite = OpenWorldDefinition.DefaultRespite,
    IReadOnlyList<OtherHub>? OtherHubs = null)
{
    public const int DefaultRespite = 5;

    /// <summary>Most quests posted at once.</summary>
    public const int MaxBoard = 8;

    /// <summary>Every place that is, or may become, the hub.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<string> Hubs => (OtherHubs ?? []).Select(h => h.Place).Prepend(Hub);

    /// <summary>The dungeon's floors, in order (never null).</summary>
    public IReadOnlyList<string> Floors => Dungeon ?? [];

    /// <summary>
    /// The quests of the board: neither floors of the dungeon nor offered by an event or a goal. In the campaigns copied by older saves
    /// and written before <see cref="Quests"/>, they are among the campaign's adventures.
    /// </summary>
    public IEnumerable<string> BoardQuests(CampaignDefinition campaign) => campaign.AllAdventures().Where(id => !Floors.Contains(id) && !campaign.Events.Any(e => e.Quests.Contains(id))
        && !campaign.Goals.Any(g => g.Quests.Contains(id)));

    /// <summary>Errors (developer-facing, in English) of the open world of <paramref name="campaign"/>.</summary>
    public IEnumerable<string> Errors(CampaignDefinition campaign, ResolvedSetting setting, IGameRules? rules = null)
    {
        var where = $"{campaign.Id}: openWorld";
        foreach (var (id, what) in new[] { (Hub, "hub"), (Guild, "guild"), (DungeonPlace, "dungeonPlace") }
            .Concat((OtherHubs ?? []).SelectMany(h => new[] { (h.Place, "other hub"), (h.Guild, "guild") })))
            if (id is not null && setting.FindLocation(id) is null)
                yield return $"{where}: unknown {what} place \"{id}\".";
        foreach (var floor in Floors.Where(f => !campaign.Adventures.Contains(f)))
            yield return $"{where}: dungeon floor \"{floor}\" is not one of the campaign's adventures.";
        foreach (var floor in Floors.GroupBy(f => f).Where(g => g.Count() > 1))
            yield return $"{where}: dungeon floor \"{floor.Key}\" listed twice.";
        if (Board is < 1 or > MaxBoard)
            yield return $"{where}: board {Board} must be between 1 and {MaxBoard}.";
        if (!campaign.AllAdventures().Any() && Generic is null)
            yield return $"{where}: an open world needs \"quests\", \"generic\" quests or dungeon floors.";
        if (Respite < 0)
            yield return $"{where}: respite {Respite} cannot be negative.";
        foreach (var error in Generic?.Errors(where, this, setting, rules) ?? [])
            yield return error;
        if (campaign.Start is { } start && start != Hub && !Within(setting, start, Hub))
            yield return $"{where}: the starting place \"{start}\" must be the hub or a place inside it.";
    }

    /// <summary>Whether the place <paramref name="id"/> is inside <paramref name="ancestor"/> (through its parents).</summary>
    private static bool Within(ResolvedSetting setting, string id, string ancestor)
    {
        var seen = new HashSet<string>();
        for (var current = setting.FindLocation(id)?.Parent; current is not null && seen.Add(current); current = setting.FindLocation(current)?.Parent)
            if (current == ancestor)
                return true;
        return false;
    }

    /// <summary>
    /// The quests posted on the board for a hero of <paramref name="level"/> once <paramref name="completed"/> adventures are
    /// over, at most <see cref="Board"/>, among the quests up to the next level. With <paramref name="challenge"/> (how hard a
    /// quest is for the party as it stands, <see cref="IPartyRules.ChallengeOf"/>) the quests that suit the party come first —
    /// easy or moderate, then hard, then deadly —, so that a hero alone is offered easier quests than a full party; the next
    /// level's quests come after those of the hero's level unless they are easy for the party (a strong party is offered them).
    /// Without it, a quest above the hero's level counts as hard. Within that, the highest level first, each group in an order
    /// drawn from <paramref name="random"/>. The places of the generic quests (<see cref="Generic"/>) are left empty.
    /// </summary>
    /// <param name="posted">Whether a quest may be posted now (<see cref="QuestRule.When"/>); null: any.</param>
    public IReadOnlyList<Adventure> DrawBoard(GameSetting setting, int level, IEnumerable<string> completed, IRandomSource random,
        Func<Adventure, Challenge?>? challenge = null, Func<string, bool>? posted = null)
    {
        if (setting.Campaign is not { } campaign)
            return [];
        var done = completed.ToHashSet(StringComparer.Ordinal);
        var open = BoardQuests(campaign).Where(id => !done.Contains(id) && posted?.Invoke(id) != false).Select(setting.FindAdventure).OfType<Adventure>()
            .ToList();
        int places = Board - (Generic?.Posted ?? 0);
        // A beginner whose world is harder than them: the easiest quests left, rather than an empty board.
        int reach = open.Count == 0 ? 0 : Math.Max(level + 1, open.Min(a => a.Level));
        open.RemoveAll(a => a.Level > reach);
        var board = new List<Adventure>();
        Challenge Of(Adventure a) => challenge?.Invoke(a) ?? (a.Level > level ? Challenge.High : Challenge.Moderate);
        int Fit(Adventure a) => Of(a) switch { Challenge.Low or Challenge.Moderate => 0, Challenge.High => 1, _ => 2 };
        int Above(Adventure a) => a.Level > level && Of(a) != Challenge.Low ? 1 : 0;
        foreach (var group in open.GroupBy(a => (Fit: Fit(a), Above: Above(a), a.Level))
            .OrderBy(g => g.Key.Fit).ThenBy(g => g.Key.Above).ThenByDescending(g => g.Key.Level))
        {
            var shuffled = group.OrderBy(a => a.Id, StringComparer.Ordinal).ToList();
            for (int i = shuffled.Count - 1; i > 0; i--)
            {
                int j = random.NextInt(0, i);
                (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
            }
            board.AddRange(shuffled.Take(places - board.Count));
            if (board.Count >= places)
                break;
        }
        return board;
    }

    /// <summary>The next floor of the dungeon not delved yet; null once the last one is done (or without a dungeon).</summary>
    public Adventure? NextFloor(GameSetting setting, IEnumerable<string> completed)
    {
        var done = completed.ToHashSet(StringComparer.Ordinal);
        return Floors.Where(id => !done.Contains(id)).Select(setting.FindAdventure).OfType<Adventure>().FirstOrDefault();
    }

    /// <summary>Number (from 1) of a floor of the dungeon; null for a quest.</summary>
    public int? FloorNumber(string adventureId) => Floors.ToList().IndexOf(adventureId) is >= 0 and var index ? index + 1 : null;

    /// <summary>
    /// The random source the board of a game is drawn from: its seed and the number of adventures completed, so that the board
    /// is the same every time the hub is shown again, without touching the game's dice.
    /// </summary>
    public static IRandomSource BoardRandom(ulong seed, int completed) => new SeededRandomSource(seed ^ (0x9E3779B97F4A7C15UL * (ulong)(completed + 1)));
}
