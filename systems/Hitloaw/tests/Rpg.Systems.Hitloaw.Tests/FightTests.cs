using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Cli;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

public class FightTests
{
    private static CharacterSheet Sheet(string name) => Pregenerated.All.Single(c => c.Name == name);

    private static FoeGroup Foes(string id, int count = 1) => new(Catalog.Instance.FindCreature(id)!, count);

    private static CharacterSheet Bare(CharacterSheet sheet) => sheet.Remove("copper-short-sword", 1).Remove("leather-jacket", 1).Equip(Catalog.Instance.Item("club"));

    private static CharacterSheet As(string job, int level) =>
        CharacterBuilder.Recruit("Test", Catalog.Instance.FindSpecies("human"), Catalog.Instance.Job(job), level);

    // ───── Balance against the paper figures of RULES.md, 11 (margins of 400 seeds) ─────

    [Fact]
    public void APeasantWithAClub_BeatsAFloor1Monster_TwoTimesOutOfThree() =>
        Assert.InRange(Simulation.Run([Bare(Sheet("Maren"))], [Foes("walking-bramble-1")], 400).WinRate, 0.55, 0.9);

    [Fact]
    public void AnEquippedPeasant_AlmostAlwaysBeatsOne_AndLosesToSeveral()
    {
        Assert.True(Simulation.Run([Sheet("Maren")], [Foes("walking-bramble-1")], 400).WinRate > 0.9);
        Assert.True(Simulation.Run([Sheet("Maren")], [Foes("walking-bramble-1", 3)], 400).WinRate < 0.3);
    }

    /// <summary>
    /// The planned fights outside labyrinths, by the party each adventure advises. Labyrinths are never balanced: how many
    /// monsters depends on the floor only, and the player finds out where they can go (maps, the guild's board).
    /// </summary>
    [Fact]
    public void TheAdventuresFights_OutsideLabyrinths_AreWonByTheAdvisedParty()
    {
        var places = HitloawGameRules.Instance.Worlds.SelectMany(w => w.Locations).ToDictionary(l => l.Id);
        bool InLabyrinth(string? place)
        {
            for (int depth = 0; depth < 16 && place is not null && places.TryGetValue(place, out var location); depth++, place = location.Parent)
                if (location.Terrain is { } terrain)
                    return terrain == HitloawGameRules.LabyrinthTerrain;
            return false;
        }
        var tooHard = new List<string>();
        foreach (var adventure in HitloawGameRules.Instance.Adventures)
            foreach (var encounter in adventure.Scenes.Where(s => !InLabyrinth(s.Place)).SelectMany(s => s.Encounters))
            {
                var foes = encounter.Foes.Select(f => Foes(f.Creature, f.Count)).ToList();
                foreach (var pregenerated in Pregenerated.All)
                {
                    var (hero, others) = WalkthroughTests.PartyFor(adventure, pregenerated);
                    double rate = Simulation.Run([hero, .. others], foes, 100).WinRate;
                    if (rate <= 0.9)
                        tooHard.Add($"{adventure.Id}, {hero.Name}: {encounter.Name![Language.English]}: {rate:P0}");
                }
            }
        Assert.True(tooHard.Count == 0, string.Join("\n", tooHard));
    }

    // ───── The fight itself ─────

    [Fact]
    public void ASavedFight_GoesOnExactlyAsItWouldHave()
    {
        var foes = new[] { Foes("kobold-digger-2", 2), Foes("cave-spider-3") };
        List<string> Run(bool saved)
        {
            var random = new SeededRandomSource(7);
            var party = new[] { Sheet("Maren"), Sheet("Sive") }.Select(s => new HitloawCharacter(s)).ToList();
            IReadOnlyList<FightMember> Members() => [.. party.Select((c, i) => new FightMember($"c{i}", c))];
            var fight = Fight.Start(Members(), foes, random);
            var lines = new List<string>(fight.Log.Select(x => x.Text[Language.English]));
            while (!fight.IsOver)
            {
                if (saved)
                {
                    fight.SaveMembers();
                    var json = JsonSerializer.Serialize(fight.State, CharacterSheet.JsonOptions);
                    party = [.. party.Select(c => (HitloawCharacter)HitloawGameRules.Instance.LoadCharacter(c.Save()))];
                    fight = Fight.Resume(JsonSerializer.Deserialize<FightState>(json, CharacterSheet.JsonOptions)!, Members(), random);
                }
                int before = fight.Log.Count;
                fight.Act("auto");
                lines.AddRange(fight.Log.Skip(before).Select(x => x.Text[Language.English]));
            }
            return [.. lines, .. party.Select(p => p.Describe()[Language.English])];
        }
        Assert.Equal(Run(saved: false), Run(saved: true));
    }

    /// <summary>Every job, every monster, every floor: no fight throws or goes on for ever.</summary>
    [Fact]
    public void EveryMonster_IsFoughtToAnEnd_ByEveryJob()
    {
        var parties = new[] { "mage", "priest", "warrior", "swordsman", "monk", "explorer", "herbalist", "villager", "beast-warrior", "dragon-knight", "forest-ranger", "blacksmith", "knight", "assassin", "grand-mage" }
            .Select(j => new[] { As(j, 10), As("priest", 10), As("mage", 10) }).ToList();
        // The listed floors, then a few of the deep ones; each creature has its own seeds, so that they can run at the same time.
        string[] deep = [.. new[] { 55, 66, 70, 99 }.SelectMany(f => Catalog.Instance.Monsters.Where(m => MonsterStats.IsHome(m, f)).SelectMany(m => new[] { $"{m.Id}-{f}", $"boss-{m.Id}-{f}", $"guardian-{m.Id}-{f}" }))];
        Parallel.ForEach(HitloawGameRules.Instance.Creatures.Concat(deep).Select((id, i) => (id, i)), new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, creature =>
        {
            var (id, index) = creature;
            ulong seed = 1 + (ulong)(index * parties.Count);
            foreach (var party in parties)
            {
                var fight = Fight.Start([.. party.Select((s, i) => new FightMember($"c{i}", new HitloawCharacter(s)))],
                    [Foes(id, id.StartsWith("boss", StringComparison.Ordinal) || id.StartsWith("guardian", StringComparison.Ordinal) ? 1 : 2)], new SeededRandomSource(seed++));
                for (int turn = 0; !fight.IsOver; turn++)
                {
                    Assert.True(turn < 300, $"{id}: endless fight");
                    fight.Act("auto");
                }
                Assert.All(fight.Log, line => Assert.DoesNotContain(" | ", line.Text[Language.English]));
            }
        });
    }

    [Fact]
    public void AVictory_SharesTheXp_GivesTheLoot_AndChargesTheStone()
    {
        var party = new[] { new HitloawCharacter(Sheet("Maren")), new HitloawCharacter(Sheet("Sive")) };
        var fight = Simulation.Play(party, [Foes("walking-bramble-1")], new SeededRandomSource(3));

        Assert.Equal(FightOutcome.Victory, fight.Outcome);
        // 10 × (1 + 4) for two.
        Assert.All(party, c => Assert.Equal(25, c.Sheet.Jobs[c.Sheet.ActiveJob].Experience));
        Assert.Equal(1, party[0].Sheet.ManaStone);
        Assert.True(party[0].Sheet.Count("firewood") >= 1);
        Assert.Contains(Deeds.Fight, party[0].Sheet.Deeds);
    }

    [Fact]
    public void Defeat_LeavesSurvivorsAt1Hp_OrDead_AndMonstersToFightAgain()
    {
        var party = new HitloawParty(new Party(new HitloawCharacter(Sheet("Ilwen"))));
        var action = HitloawGameRules.Instance.FoeAction(new AdventureFoe("boss-kobold-digger-5"), Language.English)!;
        var encounter = party.StartEncounter([action], new SeededRandomSource(1));
        while (!encounter.IsOver)
            encounter.Act("auto");

        Assert.NotNull(encounter.Survivors);
        Assert.True(party.Hero.IsDead || party.Hero.Stats.HitPoints == 1);
        Assert.NotNull(party.Hero.IsDead ? party.SpareHero() : LocalizedText.Empty);
        Assert.Equal(1, party.Hero.Stats.HitPoints);
        var again = party.StartEncounter([action], new SeededRandomSource(2), encounter.Survivors);
        Assert.Single(((HitloawEncounter)again).Fight.Foes);
    }

    [Theory]
    [InlineData("attaquer 1")]
    [InlineData("a 2")]
    [InlineData("Attack 1")]
    [InlineData("défendre")]
    [InlineData("aider Sive")]
    [InlineData("help sive")]
    [InlineData("arrière")]
    [InlineData("passer")]
    [InlineData("fuir")]
    public void TheHerosCommands_AreUnderstoodInBothLanguages(string command)
    {
        var fight = Fight.Start([new("hero", new HitloawCharacter(Sheet("Maren"))), new("c", new HitloawCharacter(Sheet("Sive")))], [Foes("walking-bramble-1", 2)], new SeededRandomSource(1));
        Assert.True(fight.Act(command));
    }

    [Theory]
    [InlineData("frappe 1")]
    [InlineData("attack 9")]
    [InlineData("danser")]
    [InlineData("objet pilule de soin")]
    public void AWrongCommand_IsRefused_AndCostsNothing(string command)
    {
        var fight = Fight.Start([new("hero", new HitloawCharacter(Sheet("Maren")))], [Foes("walking-bramble-1", 2)], new SeededRandomSource(1));
        var before = JsonSerializer.Serialize(fight.State, CharacterSheet.JsonOptions);
        Assert.Throws<LocalizedException>(() => fight.Act(command));
        Assert.Equal(before, JsonSerializer.Serialize(fight.State, CharacterSheet.JsonOptions));
    }

    /// <summary>Every button the interface shows is a command the fight accepts.</summary>
    [Fact]
    public void EveryButton_IsAccepted()
    {
        var hero = As("mage", 8) with { Name = "Anna" };
        hero = hero.Receive("healing-pill", 2).Receive("antidote", 1).Receive("mana-pill", 1);
        IReadOnlyList<CharacterSheet> party = [new HitloawCharacter(hero).Stats.WithHitPoints(5) with { MissingMagicPoints = 3 }, As("priest", 8) with { Name = "Bert" }];
        HitloawEncounter New() => new(Fight.Start([.. party.Select((s, i) => new FightMember($"c{i}", new HitloawCharacter(s)))], [Foes("horned-rabbit-1", 2)], new SeededRandomSource(5)));
        var commands = New().View.Commands.SelectMany(g => g.Commands).Select(c => c.Command).ToList();
        Assert.True(commands.Count > 10);
        foreach (var command in commands)
            Assert.True(New().Act(command), command);
    }

    /// <summary>The blow that ends the fight counts like any other.</summary>
    [Fact]
    public void ABarehandedKill_IsRemembered_EvenTheLastOne()
    {
        var sheet = Bare(Sheet("Maren")).Remove("club", 1);
        var party = Enumerable.Range(0, 4).Select(i => new HitloawCharacter(sheet with { Name = $"M{i}" })).ToList();
        var fight = Simulation.Play(party, [Foes("walking-bramble-1")], new SeededRandomSource(1));
        Assert.Equal(FightOutcome.Victory, fight.Outcome);
        Assert.Single(party, c => c.Sheet.Deeds.Contains(Deeds.BarehandedKill));
    }

    [Fact]
    public void NobodyFleesABossRoom()
    {
        var fight = Fight.Start([new("hero", new HitloawCharacter(Sheet("Maren")))], [Foes("boss-walking-bramble-1")], new SeededRandomSource(1));
        Assert.Throws<LocalizedException>(() => fight.Act("flee"));
    }
}
