using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rpg.Contracts;
using Rpg.Core.Dice;
using Rpg.Core.Systems;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Hosting;
using Rpg.Localization;
using Rpg.Systems.Lih99.Characters;
using Rpg.Systems.Lih99.Cli;
using Rpg.Systems.Lih99.Combat;
using Rpg.Systems.Lih99.Definitions;
using Rpg.Systems.Lih99.Game;

namespace Rpg.Systems.Lih99.Tests;

/// <summary>Fights in formation (RULES.md, 6.7): places, reserve, turns, the party commanded by the player.</summary>
public class FormationTests
{
    private static readonly string[] Names = ["Aldo", "Bera", "Cyr", "Dana", "Edo", "Fia"];

    private static CharacterSheet As(string job, int level, int name) =>
        CharacterBuilder.Recruit(Names[name], Catalog.Instance.FindSpecies("human"), Catalog.Instance.Job(job), level);

    private static List<CharacterSheet> Party(int level, params string[] jobs) => [.. jobs.Select((j, i) => As(j, level, i))];

    private static FoeGroup Foes(string id, int count = 1) => new(Catalog.Instance.FindCreature(id)!, count);

    private static IReadOnlyList<FightMember> Members(IEnumerable<CharacterSheet> party) => [.. party.Select((s, i) => new FightMember($"c{i}", new Lih99Character(s)))];

    private static Fight Start(IEnumerable<CharacterSheet> party, ulong seed, params FoeGroup[] foes) => Fight.Start(Members(party), foes, new SeededRandomSource(seed), formation: true);

    private static void CheckPlaces(Fight fight)
    {
        foreach (var side in fight.State.Fighters.Where(f => f.Stands).GroupBy(f => (f.IsFoe, f.Back)))
            Assert.InRange(side.Count(), 1, Fight.RowSize);
        // Nobody waits while a place is free.
        if (!fight.IsOver)
            foreach (var waiting in fight.State.Fighters.Where(f => f is { Reserve: true, Gone: false, Down: false }))
                Assert.Equal(2 * Fight.RowSize, fight.State.Fighters.Count(f => f.IsFoe == waiting.IsFoe && f.Stands));
    }

    [Fact]
    public void BeyondSix_FoesWaitInReserve_OutOfPlay_UntilAPlaceIsFree()
    {
        var fight = Start(Party(40, "warrior", "warrior", "warrior", "priest"), 2, Foes("kobold-digger-2", 8));
        var waiting = fight.Foes.Where(f => f.Reserve).ToList();
        Assert.Equal(2, waiting.Count);
        Assert.Equal(6, fight.Enemies.Count);
        Assert.DoesNotContain(fight.Upcoming, waiting.Contains);
        CheckPlaces(fight);
        bool entered = false;
        while (!fight.IsOver)
        {
            fight.Act("auto");
            CheckPlaces(fight);
            entered |= fight.Foes.All(f => !f.Reserve);
        }
        Assert.True(entered);
        Assert.Equal(FightOutcome.Victory, fight.Outcome);
        Assert.All(fight.Foes, f => Assert.True(f.Dead || f.Fled));
    }

    [Fact]
    public void AFullFrontRow_SendsTheFourthBehind_WhoSwapsPlacesOnceATurn()
    {
        var fight = Start(Party(20, "warrior", "warrior", "warrior", "warrior"), 1, Foes("cave-ram-12", 3));
        var last = fight.Members.Last();
        Assert.True(last.Back);
        for (int i = 0; i < 20 && fight.Actor != last; i++)
            fight.Act("defend");
        Assert.Same(last, fight.Actor);
        Assert.Throws<LocalizedException>(() => fight.Act("attack 1"));
        Assert.Throws<LocalizedException>(() => fight.Act("front"));
        fight.Act("front Bera");
        Assert.Same(last, fight.Actor);
        Assert.False(last.Back);
        Assert.True(fight.Members.ElementAt(1).Back);
        Assert.Throws<LocalizedException>(() => fight.Act("back Bera"));
        fight.Act("attack 1");
        CheckPlaces(fight);
    }

    [Fact]
    public void EveryoneActsInTurn_TheFastestFirst_AndThePlayerCommandsTheWholeParty()
    {
        var fight = Start(Party(12, "warrior", "explorer", "priest"), 5, Foes("cave-ram-12", 2));
        var acted = new List<Fighter>();
        while (!fight.IsOver && fight.Round == 1)
        {
            acted.Add(fight.Actor);
            Assert.Equal(fight.Upcoming.OrderByDescending(f => f.Initiative).Select(f => f.Initiative), fight.Upcoming.Select(f => f.Initiative));
            fight.Act("defend");
        }
        Assert.Equal(fight.Members.Where(m => m.Stands).OrderByDescending(m => m.Initiative), acted);
    }

    [Fact]
    public void ACompanionLeftToTheirTactics_NoLongerWaitsForThePlayer_UntilTakenBack()
    {
        var fight = Start(Party(30, "warrior", "warrior"), 3, Foes("cave-ram-12", 3));
        while (fight.Actor == fight.Hero)
            fight.Act("defend");
        var companion = fight.Actor;
        fight.Act("delegate");
        for (int i = 0; i < 3 && !fight.IsOver; i++)
        {
            Assert.Same(fight.Hero, fight.Actor);
            fight.Act("defend");
        }
        Assert.Throws<LocalizedException>(() => fight.Act("delegate"));
        fight.Act($"resume {companion.Name.French}");
        fight.Act("defend");
        Assert.Same(companion, fight.Actor);
    }

    [Fact]
    public void AFailedFlight_CostsTheRestOfTheRound()
    {
        // Slow members against accurate monsters: most tries fail.
        for (ulong seed = 1; seed < 30; seed++)
        {
            var fight = Start(Party(40, "warrior", "warrior", "warrior"), seed, Foes("cave-ram-12"));
            int round = fight.Round;
            fight.Act("flee");
            if (fight.IsOver)
                continue;
            // Those who had not acted lost their turn: the next command is in the next round.
            Assert.Equal(round + 1, fight.Round);
            return;
        }
        Assert.Fail("No failed attempt to flee.");
    }

    [Fact]
    public void ASavedFightInFormation_GoesOnExactlyAsItWouldHave()
    {
        List<string> Run(bool saved)
        {
            var random = new SeededRandomSource(11);
            var party = Members(Party(20, "warrior", "warrior", "warrior", "knight", "priest", "mage"));
            var fight = Fight.Start(party, [Foes("cave-bat-20", 7), Foes("needle-bee-20", 2)], random, formation: true);
            var lines = new List<string>(fight.Log.Select(x => x.Text[Language.English]));
            while (!fight.IsOver)
            {
                if (saved)
                {
                    fight.SaveMembers();
                    var json = JsonSerializer.Serialize(fight.State, CharacterSheet.JsonOptions);
                    party = [.. party.Select(m => m with { Character = (Lih99Character)Lih99GameRules.Instance.LoadCharacter(m.Character.Save()) })];
                    fight = Fight.Resume(JsonSerializer.Deserialize<FightState>(json, CharacterSheet.JsonOptions)!, party, random);
                    Assert.True(fight.Formation);
                }
                int before = fight.Log.Count;
                fight.Act("auto");
                CheckPlaces(fight);
                lines.AddRange(fight.Log.Skip(before).Select(x => x.Text[Language.English]));
            }
            return lines;
        }
        Assert.Equal(Run(saved: false), Run(saved: true));
    }

    /// <summary>Every button of every turn is a command the fight accepts, in menus by action.</summary>
    [Fact]
    public void TheMenus_OfferOnlyCommandsThatWork()
    {
        var party = Party(25, "warrior", "warrior", "warrior", "warrior", "priest", "grand-mage").ConvertAll(s => s.Receive("healing-pill", 1));
        var foes = new[] { Foes("cave-bat-20", 5), Foes("needle-bee-20", 3) };
        var titles = new HashSet<string>();
        var fight = Start(party, 4, foes);
        for (int turn = 0; turn < 12 && !fight.IsOver; turn++)
        {
            fight.SaveMembers();
            var view = new Lih99Encounter(fight).View;
            Assert.True(view.Menus);
            Assert.All(view.Participants, p => Assert.NotEqual(EncounterRow.None, p.Row));
            Assert.Single(view.Participants, p => p.IsActive);
            Assert.True(view.Participants.Single(p => p.IsActive).Turn == 0);
            // What is aimed at someone names them, and says what is done to them.
            Assert.All(view.Commands.SelectMany(g => g.Commands).Where(c => c.Target is not null), c =>
            {
                Assert.Contains(view.Participants, p => p.Id == c.Target);
                Assert.NotNull(c.Action);
            });
            Assert.All(view.Commands.Where(g => g.Title.English == "Attack").SelectMany(g => g.Commands), c => Assert.NotNull(c.Target));
            titles.UnionWith(view.Commands.Select(g => g.Title[Language.English]));
            var state = JsonSerializer.Serialize(fight.State, CharacterSheet.JsonOptions);
            var saved = party.Select((_, i) => fight.CharacterOf(fight.State.Fighters[i]).Save()).ToList();
            foreach (var command in view.Commands.SelectMany(g => g.Commands))
            {
                var copy = Fight.Resume(JsonSerializer.Deserialize<FightState>(state, CharacterSheet.JsonOptions)!,
                    [.. saved.Select((s, i) => new FightMember($"c{i}", (Lih99Character)Lih99GameRules.Instance.LoadCharacter(s)))], new SeededRandomSource(9));
                Assert.True(copy.Act(command.Command), command.Command);
                CheckPlaces(copy);
            }
            fight.Act("auto");
        }
        Assert.Superset(new HashSet<string> { "Attack", "Skills", "Magic", "Items", "Equipment", "Tactics" }, titles);
    }

    /// <summary>A weapon, a shield or an accessory takes the move of the turn (RULES.md, 6.1), the rest is not changed in a fight.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangingWeapon_TakesTheMove_AndLeavesTheAction(bool formation)
    {
        var hero = As("warrior", 20, 0).Receive("copper-spear", 1).Receive("copper-dagger", 1).Receive("leather-jacket", 1);
        var held = hero.Weapon!;
        Assert.NotEqual("copper-spear", held.Id);
        var fight = Fight.Start(Members([hero, As("warrior", 20, 1)]), [Foes("cave-ram-12", 2)], new SeededRandomSource(1), formation: formation);
        while (fight.Actor != fight.Hero)
            fight.Act("defend");
        IReadOnlyList<string> Offered() => [.. new Lih99Encounter(fight).View.Commands.SelectMany(g => g.Commands).Select(c => c.Command).Where(c => c.StartsWith("equip ", StringComparison.Ordinal))];
        Assert.Contains("equip copper-spear", Offered());
        Assert.DoesNotContain("equip leather-jacket", Offered());
        Assert.Throws<LocalizedException>(() => fight.Act("equip leather-jacket"));
        Assert.Throws<LocalizedException>(() => fight.Act($"equip {held.Id}"));

        int round = fight.Round;
        fight.Act("equip copper-spear");
        Assert.Equal("copper-spear", fight.StatsOf(fight.Hero).Sheet.Weapon!.Id);
        Assert.Same(fight.Hero, fight.Actor);
        Assert.Equal(round, fight.Round);
        Assert.Empty(Offered());
        Assert.Throws<LocalizedException>(() => fight.Act("equip copper-dagger"));
        fight.Act("attack 1");
    }

    /// <summary>
    /// Formation is another way to play, not an easier or a harder one: with everyone automatic, large fights are won about as often.
    /// </summary>
    [Theory]
    [InlineData(20, "kobold-digger-8", 6)]
    [InlineData(20, "walking-bramble-8", 6)]
    [InlineData(30, "needle-bee-20", 5)]
    [InlineData(30, "cyclops-24", 5)]
    public void LargeFights_CostAboutTheSame_InBothModes(int level, string creature, int count)
    {
        var party = Party(level, "warrior", "warrior", "priest", "explorer", "mage");
        double Cost(bool formation)
        {
            var result = Simulation.Run(party, [Foes(creature, count)], 60, formation: formation);
            return 1 - result.WinRate * result.HitPoints;
        }
        double classic = Cost(false), formation = Cost(true);
        Assert.True(Math.Abs(classic - formation) < 0.15, $"classic {classic:0.00}, formation {formation:0.00}");
    }

    [Fact]
    public async Task TheOption_IsOfferedByThisSystem_OffByDefault()
    {
        var backend = new DemoBackend([Lih99GameRules.Instance], new RuleSystemRegistry().Register(Lih99System.Instance));
        using var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://demo.example/") };
        var offered = await client.GetFromJsonAsync<List<GameOptionDto>>("api/systems/lih99/game-options");
        Assert.False(offered!.Single(o => o.Id == GameOptions.FormationFightsId).Enabled);
        var created = await client.PostAsJsonAsync("api/systems/lih99/games", new NewGameRequest("pregen-maren", Options: [GameOptions.FormationFightsId]));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.True((await created.Content.ReadFromJsonAsync<GameStateDto>())!.Options!.Single(o => o.Id == GameOptions.FormationFightsId).Enabled);
    }
}
