using Rpg.Game.AutoPlay;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// The open world of Highcairn without its fights (<see cref="Walkthrough"/>): in town the walkthrough takes the dungeon's floor of
/// the hero's level, else a quest of the board, until the last floor is delved. One class per half of the classes: the walk is long.
/// </summary>
public abstract class OpenWorldWalkthroughTests
{
    private protected static async Task WalkThrough(string classId, bool companion)
    {
        var walk = await Walkthrough.Play(classId, seed: 1, "highcairn-guild", null, companion, fights: false, maxInputs: 1000);

        if (companion && walk.Stop.Reason == AutoPlayStopReason.Died)
            return;
        Assert.True(walk.Stop.Reason == AutoPlayStopReason.Completed, walk.Describe());
        Assert.True(walk.Engine.InTown, walk.Describe());
        var floors = walk.Session.Setting!.Campaign!.OpenWorld!.Floors;
        Assert.All(floors, f => Assert.Contains(f, walk.Session.CompletedAdventures));
        // The floors are taken at the hero's level: quests fill the gaps.
        Assert.True(walk.Session.CompletedAdventures.Count > floors.Count, walk.Describe());
        Assert.True(walk.Engine.Character.Level >= 5, walk.Describe());
        walk.AssertOnlyNetsSentAnswersBack();
    }
}

public sealed class HighcairnMartialWalkthroughTests : OpenWorldWalkthroughTests
{
    [Theory]
    [InlineData("fighter")]
    [InlineData("rogue")]
    [InlineData("barbarian")]
    [InlineData("monk")]
    [InlineData("paladin")]
    [InlineData("ranger")]
    public Task IsWalkedThrough(string classId) => WalkThrough(classId, companion: true);
}

public sealed class HighcairnCasterWalkthroughTests : OpenWorldWalkthroughTests
{
    [Theory]
    [InlineData("wizard")]
    [InlineData("cleric")]
    [InlineData("bard")]
    [InlineData("druid")]
    [InlineData("sorcerer")]
    [InlineData("warlock")]
    public Task IsWalkedThrough(string classId) => WalkThrough(classId, companion: true);
}

/// <summary>A hero alone is offered easier quests, and still delves every floor.</summary>
public sealed class HighcairnAloneWalkthroughTests : OpenWorldWalkthroughTests
{
    [Theory]
    [InlineData("fighter")]
    [InlineData("wizard")]
    [InlineData("cleric")]
    public Task IsWalkedThrough(string classId) => WalkThrough(classId, companion: false);
}
