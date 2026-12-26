using Rpg.Game.AutoPlay;
using Rpg.Game.Settings;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// Each shipped adventure alone, from its level, with every planned fight (<see cref="Walkthrough"/>): no engine error, whatever
/// the outcome. The adventures come from the content, so that a new one is played here as soon as it ships.
/// </summary>
public abstract class AdventureWalkthroughTests
{
    private protected static bool IsOfOpenWorld(string adventure) =>
        Srd521GameRules.Instance.Campaigns.Any(c => c.OpenWorld is not null && c.AllAdventures().Contains(adventure));

    private protected static TheoryData<string> Adventures(Func<string, bool> where) =>
        [.. Srd521GameRules.Instance.Adventures.Select(a => a.Id).Where(where)];

    private protected static async Task PlayAlone(string adventure)
    {
        foreach (var classId in new[] { "paladin", "sorcerer" })
        {
            var walk = await Walkthrough.Play(classId, seed: 2, null, adventure, companion: true);

            Assert.True(walk.Stop.Reason is AutoPlayStopReason.Completed or AutoPlayStopReason.Died, walk.Describe());
            walk.AssertOnlyNetsSentAnswersBack();
        }
    }
}

/// <summary>The adventures of the campaigns, and those of none.</summary>
public sealed class CampaignAdventureWalkthroughTests : AdventureWalkthroughTests
{
    public static TheoryData<string> Shipped => Adventures(a => !IsOfOpenWorld(a));

    [Theory]
    [MemberData(nameof(Shipped))]
    public Task IsPlayedAlone(string adventure) => PlayAlone(adventure);
}

/// <summary>The dungeon floors and quests of the open world.</summary>
public sealed class OpenWorldAdventureWalkthroughTests : AdventureWalkthroughTests
{
    public static TheoryData<string> Shipped => Adventures(IsOfOpenWorld);

    [Theory]
    [MemberData(nameof(Shipped))]
    public Task IsPlayedAlone(string adventure) => PlayAlone(adventure);
}
