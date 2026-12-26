using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Game.World;
using Xunit.Abstractions;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// The pace of the Highcairn campaign and its dead ends, without a model nor its fights: how far the garrison's march goes for a hero who
/// goes about their business, and whether the final goal stays within reach once everything went wrong. Each walk writes its figures.
/// </summary>
public abstract class HighcairnPaceBase(ITestOutputHelper output)
{
    private protected async Task<Walkthrough> Play(string classId, int seed, Action<GameSession>? prepare = null)
    {
        var walk = await Walkthrough.Play(classId, (ulong)seed, "highcairn-guild", null, companion: true, fights: false, maxInputs: 1500, prepare: prepare);
        var s = walk.Session;
        output.WriteLine($"{classId} {seed}: {walk.Stop.Reason}, day {s.Story.Time / GameTime.MinutesPerDay + 1}, {s.CompletedAdventures.Count} adventures, "
            + $"renown {s.World.Standings.Single().Value}, garrison at most {Furthest(s)}, {s.Log.OfType<RollResolved>().Count(r => r.Success == false)} failed rolls, "
            + $"setbacks {s.Goals.Setbacks.Count}, events {string.Join(" ", s.Log.OfType<StoryEventBegun>().Select(e => $"{e.EventId}@{e.Time / GameTime.MinutesPerDay + 1}"))}");
        Assert.True(walk.Stop.Reason == AutoPlayStopReason.Completed, walk.Describe());
        Assert.Contains("quiet-the-undercairn", s.Goals.Reached);
        Assert.True(s.Goals.Told);
        // There was always something to do in town.
        Assert.All(s.Log.OfType<TownStarted>(), t => Assert.NotEmpty(t.Board));
        Assert.True(s.World.Factions.Single(f => f.SourceId == "highward-garrison").Threat!.Ended);
        return walk;
    }

    private protected static int Furthest(GameSession session) => session.Log.OfType<ThreatAdvanced>().Select(t => t.Reached).DefaultIfEmpty(0).Max();
}

public sealed class HighcairnPaceTests(ITestOutputHelper output) : HighcairnPaceBase(output)
{
    /// <summary>The march is felt, but a hero who does not dawdle keeps it from its end.</summary>
    [Theory]
    [InlineData("fighter", 1)]
    [InlineData("wizard", 2)]
    [InlineData("rogue", 3)]
    [InlineData("cleric", 4)]
    public async Task TheGarrison_IsFelt_ButStopped(string classId, int seed)
    {
        var walk = await Play(classId, seed);
        Assert.InRange(Furthest(walk.Session), 1, 3);
        Assert.Empty(walk.Session.Goals.Setbacks);
        Assert.Contains(walk.Session.Log.OfType<StoryEventBegun>(), e => e.EventId == "guild-duty");
    }
}

public sealed class HighcairnDeadEndTests(ITestOutputHelper output) : HighcairnPaceBase(output)
{
    /// <summary>
    /// The garrison came out at the very start, every written quest was lost and nobody knows the hero: the floors and the generic quests still
    /// bring the levels and the renown the goal asks for.
    /// </summary>
    [Theory]
    [InlineData("fighter", 1)]
    [InlineData("wizard", 2)]
    public async Task TheGoal_StaysWithinReach_WhenEverythingWentWrong(string classId, int seed)
    {
        var walk = await Play(classId, seed, session =>
        {
            session.World.Factions.Single(f => f.SourceId == "highward-garrison").Threat!.Reached = 4;
            session.FailedAdventures.AddRange(session.Setting!.Campaign!.OpenWorld!.Quests!);
        });
        Assert.Equal(["quiet-the-undercairn/0"], walk.Session.Goals.Setbacks);
        Assert.True(walk.Session.World.Standings.Single().Value >= 13);
        Assert.All(walk.Session.CompletedAdventures, id => Assert.True(id.StartsWith("undercairn-") || id.StartsWith("quest-"), id));
    }
}
