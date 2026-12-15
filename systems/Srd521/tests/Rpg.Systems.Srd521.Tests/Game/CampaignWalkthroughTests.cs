using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// The shipped campaign played from its first scene to its last without a model: the walkthrough game master
/// (<see cref="WalkthroughGameMaster"/>) names every planned check, fight and reward of each scene and takes its way out, the
/// automatic player follows its suggestions, fights and makes the level choices. One scripted run per adventure, whatever
/// the content becomes: a scene that cannot be left, a planned roll the rules refuse or a fight that never ends fails here.
/// </summary>
public class CampaignWalkthroughTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    internal sealed record Walk(AutoPlayStop Stop, AutoPlayReport Report, GameEngine Engine)
    {
        public GameSession Session => Engine.Session;

        public string Describe() => $"{Stop.Reason} {Stop.Detail}\n" + AutoPlayReportWriter.Markdown(Report, Engine.Session);
    }

    /// <summary>A campaign (or one adventure) played by a pregenerated character, with its suggested companion or alone.</summary>
    internal static async Task<Walk> Play(string classId, ulong seed, string? campaign, string? adventure, bool companion, bool fights = true,
        Language language = Language.French, int maxInputs = 400)
    {
        var library = new SettingLibrary(Rules, new Rpg.Game.Storage.MemoryDocumentStore());
        var (setting, start) = library.Setup(null, campaign, adventure);
        // A campaign starts with its first adventure.
        int level = (start ?? setting!.Adventures[0]).Level;
        var hero = Builds.AtLevel(Pregenerated.OfClass(classId)!, level, Rules.Catalog);
        IReadOnlyList<NewCompanion> companions = companion
            ? [new NewCompanion(Rules.CreateCharacter(Builds.AtLevel(Pregenerated.CompanionFor(hero), level, Rules.Catalog)))]
            : [];
        var session = GameSession.Create("walk", "Walk", Rules, Rules.CreateCharacter(hero), language, seed, adventure: start, setting: setting,
            companions: companions);
        var save = GameRepository.Serialize(session);
        var gm = new WalkthroughGameMaster { Fights = fights };
        var report = new AutoPlayReport { GameId = session.Id, Language = language };
        var recorder = new AutoPlayRecorder(report);
        var recorded = recorder.Record(gm, "gm");
        var player = new AutoPlayer(
            () => gm.Engine = new GameEngine(GameRepository.Deserialize(save), Rules, recorded, options: new GameEngineOptions { NarrateEncounterHighlights = false }),
            s => save = GameRepository.Serialize(s), new SuggestionPolicy(seed), recorder, new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = maxInputs });
        var stop = await player.RunAsync();
        return new Walk(stop, report, gm.Engine!);
    }

    /// <summary>Without its fights, the campaign is walked through by every class: checks, hazards, rewards, levels, five adventures.</summary>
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
    public async Task TheCampaign_IsWalkedThrough_ByEveryClass(string classId)
    {
        var walk = await Play(classId, seed: 1, "willow-vale-chronicles", null, companion: true, fights: false);

        // A failed planned check may set off a trap that kills: the walk then stops there, which is the rules' doing.
        if (walk.Stop.Reason == AutoPlayStopReason.Died)
            return;
        Assert.True(walk.Stop.Reason == AutoPlayStopReason.Completed, walk.Describe());
        Assert.Equal(5, walk.Session.CompletedAdventures.Count);
        Assert.True(walk.Engine.Character.Level >= 4, walk.Describe());
        Assert.Null(walk.Engine.Character.PendingChoices);
        // Answers are only sent back by nets (a reward that needs an item put down, a request to a companion the walk ignores),
        // never for their format or their actions.
        Assert.All(walk.Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
    }

    /// <summary>The second campaign (levels 6 to 10), without its fights, walked through by every class.</summary>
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
    public async Task TheSlateReachCampaign_IsWalkedThrough_ByEveryClass(string classId)
    {
        var walk = await Play(classId, seed: 1, "slate-reach-chronicles", null, companion: true, fights: false);

        if (walk.Stop.Reason == AutoPlayStopReason.Died)
            return;
        Assert.True(walk.Stop.Reason == AutoPlayStopReason.Completed, walk.Describe());
        Assert.Equal(4, walk.Session.CompletedAdventures.Count);
        Assert.True(walk.Engine.Character.Level >= 8, walk.Describe());
        Assert.Null(walk.Engine.Character.PendingChoices is { } pending && pending.Title.English.Contains("replacement") ? null : walk.Engine.Character.PendingChoices);
        Assert.All(walk.Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
    }

    /// <summary>With its fights, a Fighter and his companion reach the end of the second campaign on some seed.</summary>
    [Fact]
    public async Task TheSlateReachCampaign_IsWon_FightsIncluded()
    {
        var stops = new List<string>();
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var walk = await Play("fighter", seed, "slate-reach-chronicles", null, companion: true);
            stops.Add($"{seed}: {walk.Stop.Reason} {walk.Stop.Adventure} / {walk.Stop.Scene} (level {walk.Engine.Character.Level})");
            if (walk.Stop.Reason is AutoPlayStopReason.Error or AutoPlayStopReason.Stuck or AutoPlayStopReason.MaxInputs)
                Assert.Fail(walk.Describe());
            if (walk.Stop.Reason != AutoPlayStopReason.Completed)
                continue;
            Assert.Equal(4, walk.Session.CompletedAdventures.Count);
            Assert.True(walk.Engine.Character.Level >= 9, walk.Describe());
            return;
        }
        Assert.Fail("No seed reached the end of the campaign: " + string.Join(" | ", stops));
    }

    /// <summary>The third campaign (levels 11 to 15), without its fights, walked through by every class.</summary>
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
    public async Task TheDrownedMarchesCampaign_IsWalkedThrough_ByEveryClass(string classId)
    {
        var walk = await Play(classId, seed: 1, "drowned-marches-chronicles", null, companion: true, fights: false);

        if (walk.Stop.Reason == AutoPlayStopReason.Died)
            return;
        Assert.True(walk.Stop.Reason == AutoPlayStopReason.Completed, walk.Describe());
        Assert.Equal(4, walk.Session.CompletedAdventures.Count);
        Assert.True(walk.Engine.Character.Level >= 12, walk.Describe());
        Assert.Null(walk.Engine.Character.PendingChoices is { } pending && pending.Title.English.Contains("replacement") ? null : walk.Engine.Character.PendingChoices);
        Assert.All(walk.Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
    }

    /// <summary>With its fights, a Fighter and his companion reach the end of the third campaign on some seed.</summary>
    [Fact]
    public async Task TheDrownedMarchesCampaign_IsWon_FightsIncluded()
    {
        var stops = new List<string>();
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var walk = await Play("fighter", seed, "drowned-marches-chronicles", null, companion: true);
            stops.Add($"{seed}: {walk.Stop.Reason} {walk.Stop.Adventure} / {walk.Stop.Scene} (level {walk.Engine.Character.Level})");
            if (walk.Stop.Reason is AutoPlayStopReason.Error or AutoPlayStopReason.Stuck or AutoPlayStopReason.MaxInputs)
                Assert.Fail(walk.Describe());
            if (walk.Stop.Reason != AutoPlayStopReason.Completed)
                continue;
            Assert.Equal(4, walk.Session.CompletedAdventures.Count);
            Assert.True(walk.Engine.Character.Level >= 14, walk.Describe());
            return;
        }
        Assert.Fail("No seed reached the end of the campaign: " + string.Join(" | ", stops));
    }

    /// <summary>With its fights, a Fighter and his companion reach the end on some seed, in French and in English.</summary>
    [Theory]
    [InlineData(Language.French)]
    [InlineData(Language.English)]
    public async Task TheCampaign_IsWon_FightsIncluded(Language language)
    {
        var stops = new List<string>();
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var walk = await Play("fighter", seed, "willow-vale-chronicles", null, companion: true, language: language);
            stops.Add($"{seed}: {walk.Stop.Reason} {walk.Stop.Adventure} / {walk.Stop.Scene}");
            if (walk.Stop.Reason is AutoPlayStopReason.Error or AutoPlayStopReason.Stuck or AutoPlayStopReason.MaxInputs)
                Assert.Fail(walk.Describe());
            if (walk.Stop.Reason != AutoPlayStopReason.Completed)
                continue;
            Assert.Equal(5, walk.Session.CompletedAdventures.Count);
            Assert.Equal(5, walk.Engine.Character.Level);
            Assert.True(walk.Session.Log.OfType<EncounterEnded>().Count() >= 15, walk.Describe());
            // The report follows the party: the companion gained the levels too, and its state is noted after each fight.
            var summary = AutoPlaySummary.Of(walk.Report);
            Assert.Equal(1, summary.Companions);
            Assert.Equal(2, walk.Report.Party.Count);
            Assert.True(walk.Report.Party[1].Companion);
            Assert.Contains(language == Language.French ? "niveau 5" : "level 5", walk.Report.Party[1].Summary);
            Assert.Contains(walk.Report.Events, e => e.Kind == AutoPlayEventKind.Party);
            Assert.Contains(language == Language.French ? "### Groupe" : "### Party", walk.Describe());
            return;
        }
        Assert.Fail("No seed reached the end of the campaign:\n" + string.Join("\n", stops));
    }

    /// <summary>Each adventure alone, from its level, with every planned fight: no engine error, whatever the outcome.</summary>
    [Theory]
    [InlineData("willowford-shrine")]
    [InlineData("mistmere-relics")]
    [InlineData("marsh-drowned-rite")]
    [InlineData("tour-du-guet-nord")]
    [InlineData("harvest-requiem")]
    [InlineData("wreckers-of-black-point")]
    [InlineData("drowned-abbey")]
    [InlineData("giants-pass")]
    [InlineData("mount-cinder")]
    [InlineData("what-the-mire-keeps")]
    [InlineData("shelf-toll")]
    [InlineData("brimstone-pit")]
    [InlineData("the-drowned-sovereign")]
    public async Task EachAdventure_IsPlayedAlone(string adventure)
    {
        foreach (var classId in new[] { "paladin", "sorcerer" })
        {
            var walk = await Play(classId, seed: 2, null, adventure, companion: true);

            Assert.True(walk.Stop.Reason is AutoPlayStopReason.Completed or AutoPlayStopReason.Died, walk.Describe());
            Assert.All(walk.Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
        }
    }

    /// <summary>The third campaign (levels 16 to 20), without its fights, walked through by every class.</summary>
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
    public async Task TheRivenVeilCampaign_IsWalkedThrough_ByEveryClass(string classId)
    {
        var walk = await Play(classId, seed: 1, "riven-veil-chronicles", null, companion: true, fights: false);

        if (walk.Stop.Reason == AutoPlayStopReason.Died)
            return;
        Assert.True(walk.Stop.Reason == AutoPlayStopReason.Completed, walk.Describe());
        Assert.Equal(5, walk.Session.CompletedAdventures.Count);
        Assert.True(walk.Engine.Character.Level >= 18, walk.Describe());
        Assert.All(walk.Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
    }

    /// <summary>With its fights, a Fighter and his companion reach the end of the third campaign on some seed.</summary>
    [Fact]
    public async Task TheRivenVeilCampaign_IsWon_FightsIncluded()
    {
        var stops = new List<string>();
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var walk = await Play("fighter", seed, "riven-veil-chronicles", null, companion: true);
            stops.Add($"{seed}: {walk.Stop.Reason} {walk.Stop.Adventure} / {walk.Stop.Scene} (level {walk.Engine.Character.Level})");
            if (walk.Stop.Reason is AutoPlayStopReason.Error or AutoPlayStopReason.Stuck or AutoPlayStopReason.MaxInputs)
                Assert.Fail(walk.Describe());
            if (walk.Stop.Reason != AutoPlayStopReason.Completed)
                continue;
            Assert.Equal(5, walk.Session.CompletedAdventures.Count);
            Assert.True(walk.Engine.Character.Level >= 19, walk.Describe());
            return;
        }
        Assert.Fail("No seed reached the end of the campaign: " + string.Join(" | ", stops));
    }

    /// <summary>Each of the third campaign's adventures alone, from its level, with every planned fight.</summary>
    [Theory]
    [InlineData("glass-spire")]
    [InlineData("blackmire-vault")]
    [InlineData("veiled-wood")]
    [InlineData("stormwall-bastion")]
    [InlineData("hollow-throne")]
    public async Task EachAdventure_IsPlayedAlone_RivenVeil(string adventure)
    {
        foreach (var classId in new[] { "paladin", "sorcerer" })
        {
            var walk = await Play(classId, seed: 2, null, adventure, companion: true);

            Assert.True(walk.Stop.Reason is AutoPlayStopReason.Completed or AutoPlayStopReason.Died, walk.Describe());
            Assert.All(walk.Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
        }
    }
    /// <summary>
    /// The open world of Highcairn, without its fights, walked through by every class: in town the walkthrough takes the dungeon's
    /// floor of the hero's level, else a quest of the board, until the last floor is delved.
    /// </summary>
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
    public async Task TheHighcairnOpenWorld_IsWalkedThrough_ByEveryClass(string classId)
    {
        var walk = await Play(classId, seed: 1, "highcairn-guild", null, companion: true, fights: false, maxInputs: 1000);

        if (walk.Stop.Reason == AutoPlayStopReason.Died)
            return;
        Assert.True(walk.Stop.Reason == AutoPlayStopReason.Completed, walk.Describe());
        Assert.True(walk.Engine.InTown, walk.Describe());
        var floors = walk.Session.Setting!.Campaign!.OpenWorld!.Floors;
        Assert.All(floors, f => Assert.Contains(f, walk.Session.CompletedAdventures));
        // The floors are taken at the hero's level: quests fill the gaps.
        Assert.True(walk.Session.CompletedAdventures.Count > floors.Count, walk.Describe());
        Assert.True(walk.Engine.Character.Level >= 5, walk.Describe());
        Assert.All(walk.Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
    }

    /// <summary>Each adventure of the Highcairn open world alone, from its level, with every planned fight.</summary>
    [Theory]
    [InlineData("undercairn-1")]
    [InlineData("rats-in-the-granary")]
    [InlineData("the-missing-shepherdess")]
    [InlineData("the-bridge-toll")]
    [InlineData("stirges-in-the-belfry")]
    [InlineData("the-mushroom-cave")]
    [InlineData("undercairn-2")]
    [InlineData("the-hollow-pack")]
    [InlineData("escort-to-mistmere")]
    [InlineData("the-drowned-well")]
    [InlineData("the-standing-stones")]
    [InlineData("undercairn-3")]
    [InlineData("the-ogre-of-the-mill")]
    [InlineData("the-gnoll-raids")]
    [InlineData("the-false-coin")]
    [InlineData("the-spider-wood")]
    [InlineData("undercairn-4")]
    [InlineData("the-harpy-cliffs")]
    [InlineData("the-rat-king")]
    [InlineData("ravens-band")]
    [InlineData("the-cursed-orchard")]
    [InlineData("undercairn-5")]
    [InlineData("the-quarry-ettin")]
    [InlineData("the-haunted-manor")]
    [InlineData("the-wolf-moon")]
    [InlineData("the-abbey-gargoyles")]
    public async Task EachAdventure_IsPlayedAlone_Highcairn(string adventure)
    {
        foreach (var classId in new[] { "paladin", "sorcerer" })
        {
            var walk = await Play(classId, seed: 2, null, adventure, companion: true);

            Assert.True(walk.Stop.Reason is AutoPlayStopReason.Completed or AutoPlayStopReason.Died, walk.Describe());
            Assert.All(walk.Session.Log.OfType<GmAnswerRejected>(), r => Assert.NotEmpty(r.Nets));
        }
    }
    /// <summary>A hero alone in Highcairn is offered easier quests, and still delves every floor.</summary>
    [Theory]
    [InlineData("fighter")]
    [InlineData("wizard")]
    [InlineData("cleric")]
    public async Task TheHighcairnOpenWorld_IsWalkedThrough_Alone(string classId)
    {
        var walk = await Play(classId, seed: 1, "highcairn-guild", null, companion: false, fights: false, maxInputs: 1000);

        Assert.True(walk.Stop.Reason == AutoPlayStopReason.Completed, walk.Describe());
        Assert.All(walk.Session.Setting!.Campaign!.OpenWorld!.Floors, f => Assert.Contains(f, walk.Session.CompletedAdventures));
        Assert.True(walk.Engine.Character.Level >= 5, walk.Describe());
    }
}
