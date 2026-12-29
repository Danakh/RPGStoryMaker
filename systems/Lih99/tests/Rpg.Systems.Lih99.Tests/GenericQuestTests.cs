using System.Text.RegularExpressions;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.AutoPlay;
using Rpg.Game.GameMaster;
using Rpg.Game.Quests;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Lih99.Characters;
using Rpg.Systems.Lih99.Cli;
using Rpg.Systems.Lih99.Combat;
using Rpg.Systems.Lih99.Definitions;
using Rpg.Systems.Lih99.Game;

namespace Rpg.Systems.Lih99.Tests;

/// <summary>The generic quests (<c>Content/Quests</c>) filled for every settlement of Arvance, at every level, for every party.</summary>
public sealed partial class GenericQuestTests
{
    private static readonly Lih99GameRules Rules = Lih99GameRules.Instance;
    private static readonly ResolvedSetting Setting = new(Rules.Worlds.First(w => w.Id == "arvance"), null);
    private static readonly WorldState World = WorldState.From(Setting, Language.English);
    private static IEnumerable<string> Settlements => Setting.Locations.Where(l => l.Kind == LocationKind.Settlement).Select(l => l.Id);

    public static TheoryData<string> Frames() => [.. Rules.Quests!.Frames.Select(f => f.Id)];

    private static QuestFrame Frame(string id) => Rules.Quests!.Frames.First(f => f.Id == id);

    private static FilledQuest? Fill(string id, string settlement, int level, int party, ulong seed) =>
        QuestFiller.Fill(Frame(id), Rules, new QuestRequest(Setting, World, settlement, [.. Enumerable.Repeat(level, party)], seed, "quest-test-1"));

    /// <summary>
    /// The quests of the open campaign are offered in a free game of Arvance too, but for those that depend on it (a condition, an
    /// event, a goal) and the labyrinths whose gate is in no settlement.
    /// </summary>
    [Fact]
    public void TheQuestsOfTheOpenCampaign_AreOfferedInAFreeGame_WhenTheyStandAlone()
    {
        var pool = Settlements.SelectMany(town => Enumerable.Range(1, 20).SelectMany(level => WrittenQuests.Suiting(Rules, Setting, World, town, level, [], [], _ => null, new SeededRandomSource(1))))
            .Select(q => q.Id).Distinct().Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["the-pilgrims-road", "the-saltgrave", "the-thousand-steps", "the-well-of-threewells", "the-winter-ledger"], pool);
    }

    [Theory]
    [MemberData(nameof(Frames))]
    public void EveryFrame_GivesAValidAdventure_WhateverThePlaceThePartyAndTheLevel(string id)
    {
        int filled = 0;
        foreach (var town in Settlements)
            for (int level = 1; level <= 20; level++)
                for (int party = 1; party <= 4; party++)
                {
                    // Fill checks the adventure itself (creatures, rolls, rewards, references).
                    if (Fill(id, town, level, party, (ulong)(level * 10 + party)) is not { } quest)
                        continue;
                    filled++;
                    var json = System.Text.Json.JsonSerializer.Serialize(quest.Adventure, Rpg.Game.Adventures.Adventure.JsonOptions);
                    Assert.DoesNotMatch(Leftover(), json);
                    var foes = Assert.Single(quest.Adventure.Scenes.SelectMany(s => s.Encounters)).Foes;
                    Assert.True(foes.Sum(f => f.Count) <= Math.Max(1, party - 1));
                    // A fight against people is never the only way.
                    Assert.True(quest.Adventure.Scenes.Single(s => s.Encounters.Count > 0).Checks.Count >= 2);
                }
        Assert.True(filled >= 160, $"{id}: filled {filled} times.");
    }

    [GeneratedRegex(@"\{(de:|a:)?[a-z]+(\.[a-zA-Z.-]+)?\}|\b(de|à) (Le |Les )|\b[Dd]e [AEIOUÉ][a-z]|""fr"": ""à \p{Lu}")]
    private static partial Regex Leftover();

    [Theory]
    [MemberData(nameof(Frames))]
    public void EveryPoolEntry_CanBePlayed(string id)
    {
        var drawn = new HashSet<string>();
        foreach (var town in Settlements)
            for (ulong seed = 1; seed <= 60; seed++)
                if (Fill(id, town, 5, 2, seed) is { } quest)
                    drawn.UnionWith(quest.Drawn);
        foreach (var (pool, entries) in Frame(id).Pools)
            for (int i = 0; i < entries.Count; i++)
                Assert.True(drawn.Contains($"{id}/{pool}/{i}") || entries[i]["terrains"] is not null, $"{id}/{pool}/{i} is never drawn.");
    }

    /// <summary>The frames say of whoever gives a quest things nobody of the world should inherit (a fraud, an office).</summary>
    [Theory]
    [MemberData(nameof(Frames))]
    public void WhoeverGivesAQuest_IsNobodyOfTheWorld(string id)
    {
        for (ulong seed = 1; seed <= 10; seed++)
            Assert.DoesNotContain(Fill(id, "corvelle", 5, 2, seed)!.Adventure.Scenes[0].Npcs, n => Setting.FindNpc(n) is not null);
    }

    /// <summary>A game plays several generic quests: the people of one are never taken for those of another.</summary>
    [Fact]
    public void ThePeopleOfTwoQuests_NeverShareAnId()
    {
        var ids = Rules.Quests!.Frames.SelectMany((f, i) => QuestFiller.Fill(f, Rules, new QuestRequest(Setting, World, "corvelle", [5, 5], 7, $"quest-{f.Id}-{i}"))!
            .Adventure.Npcs.Select(n => n.Id)).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    /// <summary>
    /// The world is harsh: a hero alone against an armed Outlaw mostly had better talk, but is not lost beforehand; from two on, the party has
    /// the upper hand.
    /// </summary>
    [Theory]
    [InlineData(1, 0.2)]
    [InlineData(2, 0.75)]
    [InlineData(3, 0.6)]
    [InlineData(4, 0.6)]
    public void TheFights_AreMostlyWon_ByAParty(int party, double atLeast)
    {
        var lost = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(new[] { 1, 5, 8, 12, 18 }, new ParallelOptions { MaxDegreeOfParallelism = 4 }, level =>
        {
            foreach (var frame in new[] { "escort", "theft" })
            {
                var foes = Fill(frame, "corvelle", level, party, 3)!.Adventure.Scenes.SelectMany(s => s.Encounters).Single().Foes
                    .Select(f => new FoeGroup(Catalog.Instance.FindCreature(f.Creature)!, f.Count)).ToList();
                double rate = Pregenerated.All.Average(hero => Simulation.Run(
                    [.. Pregenerated.All.Where(c => c != hero).Take(party - 1).Prepend(hero).Select(c => WalkthroughTests.AtLevel(c, level))], foes, 25).WinRate);
                if (rate < atLeast)
                    lost.Add($"{frame}, party of {party}, level {level}: {rate:P0} against {string.Join(" + ", foes.Select(f => $"{f.Count} {f.Foe.Id}"))}");
            }
        });
        Assert.True(lost.IsEmpty, string.Join("\n", lost.Order()));
    }

    /// <summary>Every frame played from its first scene to its last, fights included, by a party of two; whoever goes along does.</summary>
    [Theory]
    [MemberData(nameof(Frames))]
    public async Task EveryFrame_IsPlayedToItsEnd(string id)
    {
        foreach (var (language, seed) in new[] { (Language.French, 5UL), (Language.English, 6UL) })
        {
            var quest = Fill(id, "corvelle", 5, 2, seed)!.Adventure;
            var (hero, others) = WalkthroughTests.PartyFor(quest, Pregenerated.All[0]);
            var session = GameSession.Create("generic", "Generic", Rules, new Lih99Character(hero), language, seed, adventure: quest,
                setting: new GameSetting { World = Setting.World }, companions: [.. others.Select(c => new NewCompanion(new Lih99Character(c)))]);
            var save = GameRepository.Serialize(session);
            var gm = new WalkthroughGameMaster();
            var recorder = new AutoPlayRecorder(new AutoPlayReport { GameId = session.Id, Language = language });
            var recorded = recorder.Record(gm, "gm");
            var player = new AutoPlayer(() => gm.Engine = new GameEngine(GameRepository.Deserialize(save), Rules, recorded, options: new GameEngineOptions { NarrateEncounterHighlights = false }),
                s => save = GameRepository.Serialize(s), new SuggestionPolicy(seed), recorder, new AutoPlayerOptions { MaxConsecutiveFailures = 1, MaxInputs = 200 });
            var stop = await player.RunAsync();
            Assert.True(stop.Reason == AutoPlayStopReason.Completed, $"{stop.Reason} {stop.Detail}\n" + AutoPlayReportWriter.Markdown(recorder.Report, gm.Engine!.Session));
        }
    }
}
