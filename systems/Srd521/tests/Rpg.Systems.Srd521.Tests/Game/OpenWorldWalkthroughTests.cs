using Rpg.Localization;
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

/// <summary>A hero alone at the start, with the campaign's own events: one of them gives them a companion before long.</summary>
public sealed class HighcairnFirstCompanionTests
{
    [Theory]
    [InlineData("fighter", 1)]
    [InlineData("wizard", 2)]
    [InlineData("cleric", 3)]
    [InlineData("rogue", 4)]
    [InlineData("bard", 5)]
    [InlineData("ranger", 6)]
    public async Task AnEvent_GivesALoneHeroACompanion(string classId, int seed)
    {
        var walk = await Walkthrough.Play(classId, (ulong)seed, "highcairn-guild", null, companion: false, fights: false, maxInputs: 120, until: s => s.Party.Count > 1);

        Assert.True(walk.Session.Party.Count > 1, walk.Describe());
        Assert.True(walk.Session.CompletedAdventures.Count <= 6, walk.Describe());
        var progress = walk.Session.Events.Begun[^1];
        Assert.True(progress.Ended);
        Assert.Contains(walk.Session.Setting!.Campaign!.Npcs, n => n.Name.French == walk.Engine.Party.Members[1].Name);
        walk.AssertOnlyNetsSentAnswersBack();
    }

    /// <summary>The adventure an event offers, by a pregenerated character and their companion, fights included.</summary>
    [Theory]
    [InlineData("fighter", Language.French)]
    [InlineData("wizard", Language.English)]
    public async Task TheQuestOfAnEvent_IsPlayedToItsEnd(string classId, Language language)
    {
        var walk = await Walkthrough.Play(classId, 3, null, "the-hawthorn-chapel", companion: true, language: language);
        Assert.True(walk.Stop.Reason == AutoPlayStopReason.Completed, walk.Describe());
    }
}
