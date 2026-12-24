using Rpg.Game.Quests;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>The fights the engine sizes for a generic quest are mostly won, by a hero alone as by a party of four, at every level. One class per party size: they run at the same time.</summary>
public abstract class GenericQuestFightsTests(int party)
{
    private static readonly string[] Classes = ["fighter", "cleric", "wizard", "rogue"];

    public static TheoryData<string> Frames() => [.. Srd521GameRules.Instance.Quests.Frames.Select(f => f.Id)];

    [Theory]
    [MemberData(nameof(Frames))]
    public void AreMostlyWon(string id)
    {
        var catalog = ContentLoader.LoadSrd();
        var rules = Srd521GameRules.Instance;
        var frame = rules.Quests.Frames.First(f => f.Id == id);
        var setting = new ResolvedSetting(rules.Worlds.First(w => w.Id == "sunreach-lands"), null);
        var world = WorldState.From(setting, Language.English);
        var lost = new System.Collections.Concurrent.ConcurrentBag<string>();
        // Each level has its own seeds and characters: played at the same time, they give the same results.
        Parallel.ForEach(new[] { 1, 2, 3, 5, 8, 12, 16 }.Where(l => l >= frame.MinLevel && l <= frame.MaxLevel), new ParallelOptions { MaxDegreeOfParallelism = 4 }, level =>
        {
            // Each draw meets other foes: the rate is taken over all of them.
            var rates = new List<double>();
            string foes = "";
            for (ulong seed = 1; seed <= 6; seed++)
            {
                var adventure = QuestFiller.Fill(frame, rules, new QuestRequest(setting, world, "mistmere", [.. Enumerable.Repeat(level, party)], seed, "quest-test-1"))!.Adventure;
                var hero = Builds.AtLevel(Pregenerated.OfClass(Classes[(int)(seed % 2) * (party == 1 ? 3 : 2)])!, level, catalog);
                var companions = Classes.Where(c => c != hero.ClassId).Take(party - 1)
                    .Select(c => new FightCompanion(c, Builds.AtLevel(Pregenerated.OfClass(c)!, level, catalog), CompanionTactics.Default)).ToList();
                foreach (var fight in FightSimulation.Run(catalog, hero, companions, adventure, runs: party > 2 ? 5 : 8))
                    rates.Add(fight.WinRate);
                foes += " | " + string.Join(" + ", adventure.Scenes.SelectMany(s => s.Encounters).SelectMany(e => e.Foes).Select(f => $"{f.Count} {f.Creature}"));
            }
            // At level 1 a hero alone has little but luck against two foes: the quest also lets them talk.
            if (rates.Average() < (party == 1 && level == 1 ? 0.5 : 0.6))
                lost.Add($"{id}, party of {party}, level {level}: {rates.Average():P0}{foes}");
        });
        Assert.True(lost.IsEmpty, string.Join("\n", lost));
    }
}

public sealed class GenericQuestFightsAloneTests() : GenericQuestFightsTests(1);

public sealed class GenericQuestFightsOfAPairTests() : GenericQuestFightsTests(2);

public sealed class GenericQuestFightsOfThreeTests() : GenericQuestFightsTests(3);

public sealed class GenericQuestFightsOfFourTests() : GenericQuestFightsTests(4);
