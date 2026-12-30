using System.Text.RegularExpressions;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Quests;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The generic quests (<c>Content/Quests</c>) filled for every settlement of the shipped world, at every level, for every party.</summary>
public sealed partial class GenericQuestTests
{
    private static readonly Srd521GameRules Rules = new(ContentLoader.LoadSrd());
    private static readonly ResolvedSetting Setting = new(Rules.Worlds.First(w => w.Id == "sunreach-lands"), null);

    private static QuestRequest Request(string settlement, IReadOnlyList<int> levels, ulong seed, IReadOnlyCollection<string>? played = null) =>
        new(Setting, WorldState.From(Setting, Language.English), settlement, levels, seed, "quest-test-1", played);

    public static TheoryData<string> Frames() => [.. Rules.Quests.Frames.Select(f => f.Id)];

    private static QuestFrame Frame(string id) => Rules.Quests.Frames.First(f => f.Id == id);

    [Theory]
    [MemberData(nameof(Frames))]
    public void EveryFrame_GivesAValidAdventure_WhateverThePlaceThePartyAndTheLevel(string id)
    {
        var frame = Frame(id);
        var world = WorldState.From(Setting, Language.English);
        int filled = 0;
        foreach (var town in Setting.Locations.Where(l => l.Kind == LocationKind.Settlement))
            for (int level = frame.MinLevel; level <= frame.MaxLevel; level++)
                for (int party = 1; party <= 4; party++)
                {
                    // Fill checks the adventure itself (creatures, rolls, rewards, references).
                    if (QuestFiller.Fill(frame, Rules, new QuestRequest(Setting, world, town.Id, [.. Enumerable.Repeat(level, party)], (ulong)(level * 10 + party), "quest-test-1")) is not { } quest)
                        continue;
                    filled++;
                    Assert.Equal(level, quest.Adventure.Level);
                    Assert.Equal(party, quest.Adventure.PartySize);
                    Assert.DoesNotMatch(Leftover(), System.Text.Json.JsonSerializer.Serialize(quest.Adventure.Summary[Language.French] + quest.Adventure.Background[Language.English]
                        + string.Join(" ", quest.Adventure.Scenes.Select(s => s.Notes.French + s.Notes.English))));
                    foreach (var fight in quest.Adventure.Scenes.SelectMany(s => s.Encounters))
                    {
                        var foes = fight.Foes.SelectMany(f => Enumerable.Repeat(Rules.Catalog.Monsters[f.Creature], f.Count)).ToList();
                        Assert.True(EncounterDifficulty.Evaluate([.. Enumerable.Repeat(level, party)], foes).Level <= EncounterDifficultyLevel.High,
                            $"{id}, level {level}, party of {party}: {string.Join(", ", foes.Select(f => f.Id))}");
                        Assert.True(foes.Count <= Srd521Quests.MostFoes(party));
                    }
                }
        Assert.True(filled > 50, $"{id}: filled {filled} times.");
    }

    [GeneratedRegex(@"\{[a-zA-Z.:-]+\}|\b(de|à) (Le |La |Les |[AEIOU])")]
    private static partial Regex Leftover();

    [Theory]
    [MemberData(nameof(Frames))]
    public void EveryPoolEntry_CanBePlayed(string id)
    {
        var frame = Frame(id);
        var drawn = new HashSet<string>();
        foreach (var town in Setting.Locations.Where(l => l.Kind == LocationKind.Settlement))
            for (ulong seed = 1; seed <= 60; seed++)
                if (QuestFiller.Fill(frame, Rules, Request(town.Id, [2, 2], seed)) is { } quest)
                    drawn.UnionWith(quest.Drawn);
        foreach (var (pool, entries) in frame.Pools)
            for (int i = 0; i < entries.Count; i++)
                // Lands no road of this world crosses are allowed to stay unseen.
                Assert.True(drawn.Contains($"{id}/{pool}/{i}") || entries[i]["terrains"] is not null, $"{id}/{pool}/{i} is never drawn.");
    }

    /// <summary>An outcome that reaches two rewards says so to the GM only: the fact kept of it, which the player reads, does not (played with Haiku, 2026-12-30).</summary>
    [Fact]
    public void TheFactOfASuccess_NamesNoReward()
    {
        var quest = QuestFiller.Fill(Frame("captive"), Rules, Request("highcairn", [3], 3))!.Adventure;
        var progress = AdventureProgress.Start(quest);
        progress.SceneId = "gate";
        foreach (var l in Languages.All)
            Assert.DoesNotContain("(", AdventureActions.SuccessFact(quest, progress, quest.FindScene("gate")!.Checks[0].Action[l], l)!);
    }

    /// <summary>Played with their fights avoided: every task done, one way only, or two voices out of three before the third is offered no more.</summary>
    [Theory]
    [InlineData("keys", 3, 5)]
    [InlineData("captive", 1, 4)]
    [InlineData("favors", 2, 6)]
    public async Task AQuestWithTasks_IsPlayedToItsEnd(string id, int least, int scenes)
    {
        var quest = QuestFiller.Fill(Frame(id), Rules, Request("highcairn", [3], 3))!.Adventure;
        var session = GameSession.Create("tasks", "Tasks", Rules, Rules.CreateCharacter(Builds.AtLevel(Pregenerated.OfClass("fighter")!, 3, Rules.Catalog)),
            Language.French, 4, setting: new GameSetting { World = Setting.World }, adventure: quest);
        var games = new GameRepository(new MemoryDocumentStore());
        games.Save(session);
        var gm = new WalkthroughGameMaster { Fights = false };
        var recorder = new AutoPlayRecorder(new AutoPlayReport { GameId = session.Id, Language = Language.French });
        // Once over, the quest gives way to free play: its last state is the one saved before.
        AdventureProgress? last = null;
        var player = new AutoPlayer(() => gm.Engine = new GameEngine(games.Find(session.Id), Rules, gm), s => { last = s.Adventure ?? last; games.Save(s); }, new SuggestionPolicy(4), recorder,
            new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 80 });
        var stop = await player.RunAsync();
        var played = gm.Engine!.Session;
        Assert.True(stop.Reason == AutoPlayStopReason.Completed, AutoPlayReportWriter.Markdown(recorder.Report, played));
        Assert.True(AdventureTasks.Done(quest, last!).Count >= least);
        Assert.True(last!.Visited.Count >= scenes, string.Join(", ", last.Visited));
    }

    [Fact]
    public void TheSameRequest_GivesTheSameQuest_AndPlayedVariantsAreAvoided()
    {
        var first = QuestFiller.Fill(Frame("escort"), Rules, Request("highcairn", [3], 7))!;
        var again = QuestFiller.Fill(Frame("escort"), Rules, Request("highcairn", [3], 7))!;
        Assert.Equal(first.Drawn, again.Drawn);
        Assert.Equal(first.Adventure.Background, again.Adventure.Background);
        var next = QuestFiller.Fill(Frame("escort"), Rules, Request("highcairn", [3], 7, first.Drawn))!;
        Assert.NotEqual(first.Drawn.First(d => d.Contains("/twist/")), next.Drawn.First(d => d.Contains("/twist/")));
        Assert.NotEqual(first.Adventure.Title, next.Adventure.Title);
    }

    [Fact]
    public void TheEscort_GetsHarderWithThePartyAndTheLevel_AndUsesThePeopleOfTheWorld()
    {
        int Worth(params int[] levels) => QuestFiller.Fill(Frame("escort"), Rules, Request("highcairn", levels, 3))!.Adventure.Scenes
            .SelectMany(s => s.Encounters).SelectMany(e => e.Foes).Sum(f => f.Count * Rules.Catalog.Monsters[f.Creature].Experience);
        Assert.True(Worth(1) < Worth(3));
        Assert.True(Worth(3) < Worth(3, 3, 3));
        var quest = QuestFiller.Fill(Frame("escort"), Rules, Request("highcairn", [3], 3))!.Adventure;
        Assert.Contains(quest.Scenes[0].Npcs, n => Setting.FindNpc(n) is not null);
        // Nobody lives in Mudbridge for the world: the frame brings its own.
        Assert.DoesNotContain(QuestFiller.Fill(Frame("escort"), Rules, Request("mudbridge", [3], 3))!.Adventure.Scenes[0].Npcs, n => Setting.FindNpc(n) is not null);
    }

    /// <summary>A villain of a campaign, a mage, gave a quest and won its fight alone.</summary>
    [Fact]
    public void WhoeverCanFight_GivesNoQuest()
    {
        var fighters = Setting.Npcs.Where(n => n.Creature is not null).Select(n => n.Id).ToHashSet();
        Assert.Contains("dame-ysmerelde", fighters);
        foreach (var frame in Rules.Quests!.Frames)
            for (ulong seed = 1; seed <= 10; seed++)
                if (QuestFiller.Fill(frame, Rules, Request("slateport", [6], seed)) is { } quest)
                    Assert.DoesNotContain(quest.Adventure.Scenes.SelectMany(s => s.Npcs), fighters.Contains);
    }

    /// <summary>The carter goes along from the road on, without the GM having to say so.</summary>
    [Fact]
    public async Task TheCarterOfAnEscort_GoesAlongWithTheCharacter()
    {
        var quest = QuestFiller.Fill(Frame("escort"), Rules, Request("highcairn", [3], 3))!.Adventure;
        var carter = quest.FindNpc("quest-test-1-merchant")!.Name.English;
        var session = GameSession.Create("escort", "Escort", Rules, Rules.CreateCharacter(Builds.AtLevel(Pregenerated.OfClass("fighter")!, 3, Rules.Catalog)),
            Language.English, 4, setting: new GameSetting { World = Setting.World }, adventure: quest);
        var games = new GameRepository(new MemoryDocumentStore());
        games.Save(session);
        var gm = new WalkthroughGameMaster { Fights = false };
        var recorder = new AutoPlayRecorder(new AutoPlayReport { GameId = session.Id, Language = Language.English });
        var recorded = recorder.Record(gm, "gm");
        var along = new List<string>();
        var player = new AutoPlayer(() => gm.Engine = new GameEngine(games.Find(session.Id), Rules, recorded), s =>
        {
            if (s.World.Party.Any(n => n.Name == carter) && s.Adventure is { } progress && !along.Contains(progress.SceneId))
                along.Add(progress.SceneId);
            games.Save(s);
        }, new SuggestionPolicy(4), recorder, new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 120 });
        await player.RunAsync();
        Assert.Equal(quest.Scenes.Skip(1).Select(s => s.Id), along);
    }

    /// <summary>A free game in the world, from a town: quests are there before the GM speaks, the player takes one, plays it, and free play resumes with others.</summary>
    [Theory]
    [InlineData("highcairn", 1, true, Language.English)]
    [InlineData("slateport", 5, false, Language.French)]
    public async Task AFreeGame_OffersQuests_PlaysOne_AndResumes(string town, int level, bool companion, Language language)
    {
        var hero = Builds.AtLevel(Pregenerated.OfClass("fighter")!, level, Rules.Catalog);
        var setting = new GameSetting { World = Setting.World };
        IReadOnlyList<NewCompanion> companions = companion
            ? [new NewCompanion(Rules.CreateCharacter(Builds.AtLevel(Pregenerated.CompanionFor(hero), level, Rules.Catalog)))] : [];
        var session = GameSession.Create("free", "Free", Rules, Rules.CreateCharacter(hero), language, 4, setting: setting, companions: companions);
        // Where the GM's opening puts the character.
        session.World.CurrentLocationId = town;
        var games = new GameRepository(new MemoryDocumentStore());
        games.Save(session);
        // Without the fights: what is tested is the way in and out of the quest.
        var gm = new WalkthroughGameMaster { Fights = false };
        var recorder = new AutoPlayRecorder(new AutoPlayReport { GameId = session.Id, Language = language });
        var recorded = recorder.Record(gm, "gm");
        var player = new AutoPlayer(() => gm.Engine = new GameEngine(games.Find(session.Id), Rules, recorded, options: new GameEngineOptions { RewriteQuests = false }), games.Save, new SuggestionPolicy(4), recorder,
            new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 120, Quests = 2 });
        var stop = await player.RunAsync();
        var played = gm.Engine!.Session;
        Assert.True(stop.Reason == AutoPlayStopReason.Completed, AutoPlayReportWriter.Markdown(recorder.Report, played));
        Assert.Null(played.Adventure);
        Assert.Equal(2, gm.Engine.QuestsCompleted);
        Assert.Equal(2, played.Quests.Taken.Distinct().Count());
        Assert.DoesNotContain(played.World.Party, n => !n.Companion);
        Assert.NotEmpty(gm.Engine.QuestOffers);
        Assert.All(gm.Engine.QuestOffers, o => Assert.DoesNotContain(o.Id, played.CompletedAdventures));
        // Only what was played, and what is offered now, stays in the save.
        Assert.Equal(2 + gm.Engine.QuestOffers.Count, played.Setting!.Adventures.Count);
        Assert.Equal(played.Setting.Adventures.Count, games.Find(session.Id).Setting!.Adventures.Count);
    }
}
