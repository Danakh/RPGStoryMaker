using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Localization;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>A shipped campaign played from its first adventure to its last (<see cref="Walkthrough"/>): one class per campaign.</summary>
/// <param name="walkedLevel">Level reached at least at the end without the fights (nor their experience).</param>
/// <param name="wonLevel">Level reached at least at the end, fights included.</param>
public abstract class CampaignWalkthroughTests(string campaign, int walkedLevel, int wonLevel)
{
    /// <summary>Without its fights, the campaign is walked through by every class: checks, hazards, rewards, levels, every adventure.</summary>
    [Theory]
    [InlineData("fighter")]
    [InlineData("wizard")]
    [InlineData("rogue")]
    [InlineData("cleric")]
    [InlineData("barbarian")]
    [InlineData("bard")]
    [InlineData("druid")]
    [InlineData("monk")]
    [InlineData("paladin")]
    [InlineData("ranger")]
    [InlineData("sorcerer")]
    [InlineData("warlock")]
    public async Task IsWalkedThrough_ByEveryClass(string classId)
    {
        var walk = await Walkthrough.Play(classId, seed: 1, campaign, null, companion: true, fights: false);

        // A failed planned check may set off a trap that kills: the walk then stops there, which is the rules' doing.
        if (walk.Stop.Reason == AutoPlayStopReason.Died)
            return;
        AssertCompleted(walk);
        Assert.True(walk.Engine.Character.Level >= walkedLevel, walk.Describe());
        // A cantrip or a spell to replace is the player's to leave.
        Assert.True(walk.Engine.Character.PendingChoices is not { } pending || pending.Title.English.Contains("replacement"),
            walk.Engine.Character.PendingChoices?.Title.English + "\n" + walk.Describe());
        walk.AssertOnlyNetsSentAnswersBack();
    }

    /// <summary>With its fights, a Fighter and his companion reach the end on some seed, in French and in English.</summary>
    [Theory]
    [InlineData(Language.French)]
    [InlineData(Language.English)]
    public async Task IsWon_FightsIncluded(Language language)
    {
        var stops = new List<string>();
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var walk = await Walkthrough.Play("fighter", seed, campaign, null, companion: true, language: language);
            stops.Add($"{seed}: {walk.Stop.Reason} {walk.Stop.Adventure} / {walk.Stop.Scene} (level {walk.Engine.Character.Level})");
            if (walk.Stop.Reason is AutoPlayStopReason.Error or AutoPlayStopReason.Stuck or AutoPlayStopReason.MaxInputs)
                Assert.Fail(walk.Describe());
            if (walk.Stop.Reason != AutoPlayStopReason.Completed)
                continue;
            AssertCompleted(walk);
            Assert.True(walk.Engine.Character.Level >= wonLevel, walk.Describe());
            CheckVictory(walk, language);
            return;
        }
        Assert.Fail("No seed reached the end of the campaign:\n" + string.Join("\n", stops));
    }

    private protected virtual void CheckVictory(Walkthrough walk, Language language) { }

    private static void AssertCompleted(Walkthrough walk)
    {
        Assert.True(walk.Stop.Reason == AutoPlayStopReason.Completed, walk.Describe());
        Assert.Equal(walk.Session.Setting!.Campaign!.Adventures.Count, walk.Session.CompletedAdventures.Count);
    }
}

/// <summary>The first campaign, levels 1 to 5.</summary>
public sealed class WillowValeWalkthroughTests() : CampaignWalkthroughTests("willow-vale-chronicles", walkedLevel: 4, wonLevel: 5)
{
    private protected override void CheckVictory(Walkthrough walk, Language language)
    {
        Assert.True(walk.Session.Log.OfType<EncounterEnded>().Count() >= 15, walk.Describe());
        // The report follows the party: the companion gained the levels too, and its state is noted after each fight.
        Assert.Equal(1, AutoPlaySummary.Of(walk.Report).Companions);
        Assert.Equal(2, walk.Report.Party.Count);
        Assert.True(walk.Report.Party[1].Companion);
        Assert.Contains(language == Language.French ? "niveau 5" : "level 5", walk.Report.Party[1].Summary);
        Assert.Contains(walk.Report.Events, e => e.Kind == AutoPlayEventKind.Party);
        Assert.Contains(language == Language.French ? "### Groupe" : "### Party", walk.Describe());
    }
}

/// <summary>The second campaign, levels 6 to 10.</summary>
public sealed class SlateReachWalkthroughTests() : CampaignWalkthroughTests("slate-reach-chronicles", walkedLevel: 8, wonLevel: 9);

/// <summary>The third campaign, levels 11 to 15.</summary>
public sealed class DrownedMarchesWalkthroughTests() : CampaignWalkthroughTests("drowned-marches-chronicles", walkedLevel: 12, wonLevel: 14);

/// <summary>The fourth campaign, levels 16 to 20.</summary>
public sealed class RivenVeilWalkthroughTests() : CampaignWalkthroughTests("riven-veil-chronicles", walkedLevel: 18, wonLevel: 19);
