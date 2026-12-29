using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Quests;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The quests written for the open world of <c>highcairn-guild</c>, offered in a free game of its world too.</summary>
public sealed class WrittenQuestTests
{
    private static readonly Srd521GameRules Rules = new(ContentLoader.LoadSrd());
    private static readonly ResolvedSetting Setting = new(Rules.Worlds.First(w => w.Id == "sunreach-lands"), null);
    private static readonly CampaignDefinition Guild = Rules.Campaigns.First(c => c.Id == "highcairn-guild");

    public static TheoryData<string> Board() => [.. Guild.OpenWorld!.BoardQuests(Guild)];

    private static List<string> Suiting(int level, WorldState? world = null, string town = "highcairn", IReadOnlyCollection<string>? taken = null,
        IReadOnlyCollection<string>? standing = null, Challenge? challenge = Challenge.Moderate, ulong seed = 1) =>
        [.. WrittenQuests.Suiting(Rules, Setting, world ?? WorldState.From(Setting, Language.English), town, level, taken ?? [], standing ?? [], _ => challenge, new SeededRandomSource(seed)).Select(q => q.Id)];

    [Fact]
    public void ThePool_IsTheGuildsBoard_AndNothingThatNeedsItsCampaign()
    {
        var pool = Enumerable.Range(1, 6).SelectMany(level => Suiting(level)).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.Equal(Guild.OpenWorld!.BoardQuests(Guild).Order(StringComparer.Ordinal), pool);
        Assert.Equal(21, pool.Count);
        // Given by an event, it is the wish of someone only the campaign knows; the others follow one another.
        Assert.DoesNotContain("the-hawthorn-chapel", pool);
        Assert.DoesNotContain("undercairn-1", pool);
        Assert.DoesNotContain("willowford-shrine", pool);
    }

    [Fact]
    public void AQuest_IsOfferedOnlyWhereItBegins_AtItsLevel_AndNeverWhenDeadly()
    {
        foreach (var town in Setting.Locations.Where(l => l.Kind == LocationKind.Settlement && l.Id != "highcairn"))
            Assert.Empty(Suiting(3, town: town.Id));
        Assert.All(Suiting(3), id => Assert.InRange(Rules.Adventures.First(a => a.Id == id).Level, 2, 4));
        Assert.Empty(Suiting(12));
        Assert.Empty(Suiting(3, challenge: Challenge.Deadly));
    }

    [Fact]
    public void WhatTheGameKnows_IsRespected()
    {
        var world = WorldState.From(Setting, Language.English);
        Assert.Contains("rats-in-the-granary", Suiting(1, world));
        Assert.DoesNotContain("rats-in-the-granary", Suiting(1, world, taken: ["rats-in-the-granary"]));
        // The GM already has a Warden Godric of their own.
        var godric = Rules.Adventures.First(a => a.Id == "rats-in-the-granary").FindNpc("godric")!;
        world.Npcs.Add(new Npc { Id = "someone", Name = godric.Name.English, Description = "A beggar." });
        Assert.DoesNotContain("rats-in-the-granary", Suiting(1, world));
        Assert.Contains("the-missing-shepherdess", Suiting(1, world));
        world.Npcs.First(n => n.SourceId == "orla-ironbreak").Status = NpcStatus.Dead;
        Assert.DoesNotContain("the-missing-shepherdess", Suiting(1, world));
    }

    [Fact]
    public void WhatWasAlreadyOffered_StaysFirst()
    {
        for (ulong seed = 1; seed <= 5; seed++)
            Assert.Equal("the-hollow-pack", Suiting(3, standing: ["the-hollow-pack"], seed: seed)[0]);
        Assert.NotEqual("the-hollow-pack", Suiting(3)[0]);
    }

    /// <summary>The engine finds people by their source id: the shepherd Jory was taken for the carter Jory met in another quest.</summary>
    [Fact]
    public void TwoQuestsOfAnOpenWorld_NeverShareThePeopleOfOne()
    {
        var shared = Guild.AllAdventures().SelectMany(id => Rules.Adventures.First(a => a.Id == id).Npcs.Select(n => (n.Id, Adventure: id)))
            .GroupBy(n => n.Id).Where(g => g.Count() > 1).Select(g => $"{g.Key}: {string.Join(", ", g.Select(n => n.Adventure))}");
        Assert.Empty(shared);
    }

    /// <summary>Taken in a free game, each one is played to its end without its campaign, and free play resumes with others.</summary>
    [Theory]
    [MemberData(nameof(Board))]
    public async Task EachQuest_IsPlayedOutsideItsCampaign(string id)
    {
        var quest = Rules.Adventures.First(a => a.Id == id);
        var hero = Builds.AtLevel(Pregenerated.OfClass("fighter")!, quest.Level, Rules.Catalog);
        var session = GameSession.Create("free", "Free", Rules, Rules.CreateCharacter(hero), Language.English, 4, setting: new GameSetting { World = Setting.World },
            companions: [new NewCompanion(Rules.CreateCharacter(Builds.AtLevel(Pregenerated.CompanionFor(hero), quest.Level, Rules.Catalog)))]);
        // As if it had been offered to the hero alone: the party has changed since.
        session.World.CurrentLocationId = "highcairn";
        session.Quests.Settlement = "highcairn";
        session.Quests.Offers.Add(id);
        session.Setting!.Adventures.Add(quest);
        var games = new GameRepository(new MemoryDocumentStore());
        games.Save(session);
        var gm = new WalkthroughGameMaster { Fights = false };
        var recorder = new AutoPlayRecorder(new AutoPlayReport { GameId = session.Id, Language = Language.English });
        var recorded = recorder.Record(gm, "gm");
        // The texts of a written quest are its own: no author model is asked, though the option is on.
        var player = new AutoPlayer(() => gm.Engine = new GameEngine(games.Find(session.Id), Rules, recorded), games.Save, new SuggestionPolicy(4), recorder,
            new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 120, Quests = 1 });
        var stop = await player.RunAsync();

        var played = gm.Engine!.Session;
        Assert.True(stop.Reason == AutoPlayStopReason.Completed, AutoPlayReportWriter.Markdown(recorder.Report, played));
        Assert.Equal([id], played.Quests.Taken);
        Assert.Contains(id, played.CompletedAdventures);
        Assert.Null(played.Adventure);
        Assert.DoesNotContain(played.Log, e => e is QuestRewritten);
        Assert.DoesNotContain(gm.Engine.QuestOffers, o => o.Id == id);
        // Written ones and at least one the engine fills.
        Assert.Contains(gm.Engine.QuestOffers, o => o.Id.StartsWith("quest-", StringComparison.Ordinal));
        Assert.Equal(1 + gm.Engine.QuestOffers.Count, played.Setting!.Adventures.Count);
    }

    [Fact]
    public void TheGm_IsToldWhoAsks_AndWhatTheyPay()
    {
        var quest = Rules.Adventures.First(a => a.Id == "rats-in-the-granary");
        foreach (var language in Languages.All)
            Assert.Contains(quest.Hook[language], QuestPrompts.Reminder(language, "Highcairn", [quest]));
    }
}
