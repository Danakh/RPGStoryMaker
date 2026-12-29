using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Quests;

/// <summary>
/// The quests written for the open worlds of a rule system (<see cref="OpenWorldDefinition.BoardQuests"/>), offered in a free game of
/// the same world as well. Never the adventures of an ordered campaign, which lean on one another, nor what an event or a goal brings.
/// </summary>
public static class WrittenQuests
{
    /// <summary>
    /// The quests that begin in <paramref name="settlement"/> and suit the game as it stands, the best first: a level away from the hero's
    /// at most, never deadly for the party, their people alive and well disposed, everything they refer to being in the world itself.
    /// </summary>
    /// <param name="setting">The game's copy of the world, against which the quests are checked: they are the system's current ones.</param>
    /// <param name="taken">Ids of the quests this game already has: played, given up…</param>
    /// <param name="standing">Ids of those offered until now, kept before any other.</param>
    /// <param name="challenge">How hard a quest is for the party (<see cref="IPartyRules.ChallengeOf"/>); null: not known.</param>
    public static IEnumerable<Adventure> Suiting(IGameRules rules, ResolvedSetting setting, WorldState world, string settlement, int level,
        IReadOnlyCollection<string> taken, IReadOnlyCollection<string> standing, Func<Adventure, Challenge?> challenge, IRandomSource random)
    {
        var alone = new ResolvedSetting(setting.World, null);
        return Of(rules, setting.World.Id)
            .Where(q => !taken.Contains(q.Id) && Math.Abs(q.Level - level) <= 1 && BeginsIn(q, world, settlement) && PeopleReady(q, setting, world))
            .Select(q => (Quest: q, Fit: challenge(q) ?? (q.Level > level ? Challenge.High : Challenge.Moderate), Draw: random.NextInt(0, 1_000_000)))
            .Where(q => q.Fit != Challenge.Deadly)
            .OrderByDescending(q => standing.Contains(q.Quest.Id)).ThenBy(q => q.Fit == Challenge.High).ThenByDescending(q => q.Quest.Level).ThenBy(q => q.Draw)
            .Select(q => q.Quest)
            // Last, and only for those the caller takes: the longest check. A quest that needs its campaign does not stand alone.
            .Where(q => q.Validate(rules, alone).Count == 0);
    }

    /// <summary>The quests the open worlds of <paramref name="world"/> post without a condition, which only the campaign could tell.</summary>
    private static IEnumerable<Adventure> Of(IGameRules rules, string world) => rules.Campaigns
        .Where(c => c.World == world && c.OpenWorld is not null)
        .SelectMany(c => c.OpenWorld!.BoardQuests(c).Where(id => c.RuleOf(id) is not { When.Count: > 0 }))
        .Distinct().Select(id => rules.Adventures.FirstOrDefault(a => a.Id == id)).OfType<Adventure>()
        // A quest that asks for game options was written for games that have them; adult content is chosen when a game is created.
        .Where(a => a.Options.Count == 0 && !a.Adult);

    private static bool BeginsIn(Adventure quest, WorldState world, string settlement) =>
        quest.Scenes[0].Place is { } id && world.LocationById(id) is { } place && QuestFiller.SettlementOf(world, place)?.Id == settlement;

    /// <summary>
    /// The world's people the quest counts on are there, not turned against the character nor members of the party, and nobody
    /// the game already knows would be taken for one of the quest's own.
    /// </summary>
    private static bool PeopleReady(Adventure quest, ResolvedSetting setting, WorldState world) =>
        quest.Scenes.SelectMany(s => s.Npcs).Distinct().Where(id => setting.FindNpc(id) is not null)
            .All(id => world.Npcs.FirstOrDefault(n => n.SourceId == id) is not { } npc
                || npc is { Status: NpcStatus.Alive, Companion: false } && (npc.Attitude != NpcAttitude.Hostile || setting.FindNpc(id)!.Attitude == NpcAttitude.Hostile))
        && !quest.Npcs.Any(own => world.Npcs.Any(n => n.SourceId == own.Id || Languages.All.Any(l => WorldState.SameName(n.Name, own.Name[l]))));
}
