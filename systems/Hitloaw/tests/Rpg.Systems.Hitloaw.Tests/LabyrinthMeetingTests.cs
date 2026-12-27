using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>The people met, rarely, while exploring a floor (RULES.md, 10.5).</summary>
public class LabyrinthMeetingTests
{
    private const int Strangers = 1, Wounded = 2, Murderers = 3;

    private static (HitloawParty Party, HitloawCharacter Hero) Group(int size = 1)
    {
        var hero = new HitloawCharacter(Pregenerated.All[0]);
        var party = new HitloawParty(new Party(hero, Pregenerated.All.Skip(1).Take(size - 1).Select((s, i) => new PartyMember($"c{i}", new HitloawCharacter(s)))));
        party.Perceive(Inside);
        return (party, hero);
    }

    private static Surroundings Inside => new("a-room", LightLevel.Dim, Time: 600, Terrain: HitloawGameRules.LabyrinthTerrain, Area: "maw");
    private static Surroundings Outside => new("town", LightLevel.Bright, Time: 700, Terrain: "town");

    private static readonly GmAction Explore = GmAction.Create("explore_labyrinth", new { floor = 1 });
    private static GmAction Tend(string means) => GmAction.Create("tend_wounded", new { means });
    private static GmAction End(string outcome) => GmAction.Create("end_escort", new { outcome });

    /// <summary>A plain success (9 + 8), a meeting on 1 of the d120, then what follows.</summary>
    private static GmRollResolution Meet(HitloawCharacter hero, int meeting, params int[] then) => hero.Roll(Explore, new ScriptedRandomSource([9, 8, 1, meeting, .. then]));

    private static (HitloawParty Party, HitloawCharacter Hero) WithWounded()
    {
        var (party, hero) = Group();
        Meet(hero, Wounded, 2);
        return (party, hero);
    }

    [Fact]
    public void AFloorSearchedInFull_HoldsAMeeting_AboutOnceInTwenty()
    {
        const int Runs = 4000;
        var (_, hero) = Group();
        var fresh = hero.Sheet;
        int met = 0;
        var random = new SeededRandomSource(7);
        for (int run = 0; run < Runs; run++)
        {
            hero.Sheet = fresh;
            while (hero.Apply(Explore) is GmRollRequired)
            {
                var report = hero.Roll(Explore, random).GmReport[Language.English];
                if (report.Contains("another party") || report.Contains("badly wounded") || report.Contains("lone people") || report.Contains("Someone followed"))
                    met++;
            }
        }
        Assert.InRange(met / (double)Runs, 0.035, 0.065);
    }

    [Fact]
    public void NobodyIsMet_OnAFloorNobodyReached()
    {
        var (party, hero) = Group();
        party.Survey([new RuledPlace("maw", "Maw", JsonSerializer.SerializeToElement(new { labyrinth = new { floors = 2, reached = 0, species = new[] { "walking-bramble", "kobold-digger" } } }))]);
        // No meeting die: the next one is that of the encounter.
        var roll = hero.Roll(Explore, new ScriptedRandomSource(9, 8, 10));
        Assert.Contains("Nothing shows up", roll.GmReport[Language.English]);
    }

    [Fact]
    public void AnotherParty_IsWary_AndTradesNewsOfTheFloorBelow()
    {
        var (party, hero) = Group();
        party.Survey([new RuledPlace("maw", "Maw", JsonSerializer.SerializeToElement(new { labyrinth = new { floors = 2, reached = 2, species = new[] { "walking-bramble", "kobold-digger" } } }))]);
        var report = Meet(hero, Strangers, 2, 1, 2).GmReport[Language.English];
        Assert.Contains("nobody trusts anyone", report);
        Assert.Contains("floor 2: Kobold Digger", report);
        Assert.DoesNotContain("start_combat", report);
    }

    [Fact]
    public void AWoundedPerson_IsEasilyKilled_AndItIsACrime()
    {
        var (party, hero) = WithWounded();
        Assert.Contains("defenseless", party.Describe()[Language.English]);
        Assert.DoesNotContain("Defeated and down", party.Describe()[Language.English]);
        var killed = Assert.IsType<GmActionApplied>(hero.Apply(GmAction.Create("decide_fate", new { fate = "kill" })));
        Assert.NotEmpty(killed.ItemsGained);
        Assert.True(hero.Sheet.Outlaw);
        Assert.Null(party.Wounded);
    }

    [Fact]
    public void AWoundedPerson_TendedAndLedOut_EarnsXpOnce()
    {
        var (party, hero) = WithWounded();
        Assert.IsType<GmActionRejected>(hero.Apply(Tend("Healing pill")));
        hero.Sheet = hero.Sheet.Receive("healing-pill", 1);
        Assert.IsType<GmActionApplied>(hero.Apply(Tend("Healing pill")));
        Assert.Equal(0, hero.Sheet.Count("healing-pill"));
        Assert.IsType<GmActionRejected>(hero.Apply(Tend("first aid")));

        // The sheet is what is saved.
        hero.Sheet = JsonSerializer.Deserialize<CharacterSheet>(JsonSerializer.Serialize(hero.Sheet, CharacterSheet.JsonOptions), CharacterSheet.JsonOptions)!;
        Assert.IsType<GmActionRejected>(hero.Apply(End("out alive")));
        party.Perceive(Outside);
        int before = hero.Sheet.Jobs[hero.Sheet.ActiveJob].Experience;
        Assert.IsType<GmActionApplied>(hero.Apply(End("sorti vivant")));
        Assert.Equal(before + 50, hero.Sheet.Jobs[hero.Sheet.ActiveJob].Experience);
        Assert.IsType<GmActionRejected>(hero.Apply(End("out alive")));
    }

    [Fact]
    public void FirstAid_IsTriedOnce_AndTheWoundedAreLeftBehind()
    {
        var (party, hero) = WithWounded();
        Assert.IsType<GmRollRequired>(hero.Apply(Tend("first aid")));
        Assert.False(hero.Roll(Tend("first aid"), new ScriptedRandomSource(1, 2)).Success);
        Assert.IsType<GmActionRejected>(hero.Apply(Tend("first aid")));
        party.Rest(RestKind.Pause);
        Assert.NotNull(party.Wounded);
        party.Perceive(Inside);
        party.Perceive(Outside);
        Assert.Null(party.Wounded);

        (party, hero) = WithWounded();
        Assert.True(hero.Roll(Tend("first aid"), new ScriptedRandomSource(9, 9)).Success);
        Assert.Single(hero.Sheet.Escorted);
        Assert.Null(party.Wounded);
    }

    [Fact]
    public void Killers_AreNoticedOrStrikeFirst()
    {
        var (_, hero) = Group();
        var noticed = Meet(hero, Murderers, 3, 9, 9).GmReport[Language.English];
        Assert.Contains("whether they flee or face them", noticed);
        Assert.Contains("surprise \"opponents surprised\"", noticed);

        (_, hero) = Group();
        var ambush = Meet(hero, Murderers, 3, 1, 2).GmReport[Language.English];
        Assert.Contains("3 Outlaws (Copper axe, Leather jacket)", ambush);
        Assert.Contains("fight_people (job Outlaw, level 5, count 3, cause \"they are Outlaws\", surprise \"party surprised\")", ambush);
        Assert.IsType<GmEncounterRequired>(hero.Apply(GmAction.Create("fight_people", new { job = "Outlaw", level = 5, count = 3, cause = "they are Outlaws", surprise = "party surprised" })));
    }

    [Fact]
    public void Killers_LeaveAloneAPartyAsNumerousAsThem()
    {
        // The elf of the four has keen eyes: a third die.
        var (_, hero) = Group(size: 4);
        Assert.Contains("draw back", Meet(hero, Murderers, 4, 9, 9, 9, 9, 9, 9, 9, 9, 9).GmReport[Language.English]);
        (_, hero) = Group(size: 4);
        var unseen = Meet(hero, Murderers, 4, 1, 2, 1, 2, 1, 2, 1, 2, 1);
        Assert.Contains("unease", unseen.GmReport[Language.English]);
        Assert.DoesNotContain("fight_people", unseen.GmReport[Language.English]);
    }

    /// <summary>A fight beside a wounded person: the defeated and they are not mixed up.</summary>
    [Fact]
    public void TheDefeated_AreDecidedBeforeTheWounded()
    {
        var (party, hero) = WithWounded();
        hero.Sheet = hero.Sheet with { Fallen = [.. hero.Sheet.Fallen, new FallenPerson(Catalog.Instance.Job("outlaw").Name, "outlaw-5", FightCause.Outlaws)] };
        hero.Apply(GmAction.Create("decide_fate", new { fate = "kill" }));
        Assert.False(hero.Sheet.Outlaw);
        Assert.NotNull(party.Wounded);
    }
}
