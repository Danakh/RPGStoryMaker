using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>The ground of a map changing during a fight: doors, pits, burning webs, fog.</summary>
public class GroundTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static readonly string[] Field = [.. Enumerable.Repeat(new string('.', 24), 14)];

    private static Cell C(string text) => Cell.TryParse(text, out var cell) ? cell : throw new ArgumentException(text);

    /// <summary>A wall down column m, with one square of it at row 7.</summary>
    private static string[] Walled(char gate) => [.. Enumerable.Range(0, 14).Select(y => new string('.', 12) + (y == 6 ? gate : '#') + new string('.', 11))];

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.English));

    private static CharacterSheet Wizard(int level, params string[] scrolls)
    {
        var sheet = Builds.AtLevel(Pregenerated.OfClass("wizard")!, level, Catalog);
        return sheet with { Inventory = [.. sheet.Inventory, .. scrolls.Select(s => new InventoryEntry("spell-scroll-" + s, 2))] };
    }

    private static Fight Start(CharacterSheet hero, string enemies, string[] rows, bool heroFirst = true) =>
        Enumerable.Range(1, 300).Select(seed => Fight.Start(Catalog, hero, Encounters.Parse(Catalog, enemies, CombatRange.Near), new SeededRandomSource((ulong)seed),
                light: LightLevel.Bright, map: new() { Theme = MapThemes.Clearing, Rows = rows, Start = new(3, 6) }))
            .First(f => !f.IsOver && f.Current == f.Player && f.Round == 1 && (!heroFirst || f.Order[0] == f.Player));

    private static void Put(Fight fight, Combatant c, string cell) => fight.Grid!.Put(c, C(cell));

    [Fact]
    public void ADoor_OpensForTheFreeInteraction_ThenClosesForTheAction_AndSightFollows()
    {
        var fight = Start(FightTests.Thorin(), "ogre", Walled('+'));
        Put(fight, fight.Player, "l7");
        Put(fight, fight.Enemies[0], "r7");
        Assert.False(fight.Grid!.Sees(fight.Player, fight.Enemies[0]));
        FightCommands.Execute(fight, "open m7");
        Assert.True(fight.Grid.Sees(fight.Player, fight.Enemies[0]), Text(fight));
        Assert.False(fight.Player.ActionUsed);
        FightCommands.Execute(fight, "fermer m7");
        Assert.True(fight.Player.ActionUsed);
        Assert.False(fight.Grid.Sees(fight.Player, fight.Enemies[0]));
        Assert.Throws<LocalizedException>(() => FightCommands.Execute(fight, "open m7"));
    }

    [Fact]
    public void ADoor_IsRefused_OutOfReach_Locked_OrWithSomeoneInIt()
    {
        var fight = Start(FightTests.Thorin(), "ogre", Walled('='));
        Put(fight, fight.Player, "h7");
        Assert.NotNull(fight.CanForceDoor(C("m7")));
        Assert.NotNull(fight.CanOpenDoor(C("a1")));
        Put(fight, fight.Player, "l7");
        Assert.NotNull(fight.CanOpenDoor(C("m7")));
        Assert.Null(fight.CanForceDoor(C("m7")));

        var open = Start(FightTests.Thorin(), "goblin-warrior", Walled('/'));
        Put(open, open.Player, "l7");
        Assert.Null(open.CanCloseDoor(C("m7")));
        Put(open, open.Enemies[0], "m7");
        Assert.NotNull(open.CanCloseDoor(C("m7")));
    }

    [Fact]
    public void ForcingALockedDoor_TakesTheAction_AndTheChangedMapIsSaved()
    {
        var outcomes = new HashSet<bool>();
        for (ulong seed = 1; seed <= 40 && outcomes.Count < 2; seed++)
        {
            var started = Start(FightTests.Thorin(), "ogre", Walled('='));
            var fight = Fight.Restore(Catalog, started.Save(), new SeededRandomSource(seed));
            Put(fight, fight.Player, "l7");
            Put(fight, fight.Enemies[0], "r7");
            FightCommands.Execute(fight, "force m7");
            Assert.True(fight.Player.ActionUsed);
            bool open = fight.Grid!.Map[C("m7")] == Terrain.Difficult;
            Assert.Equal(open, Text(fight).Contains("It gives way"));
            Assert.Equal(fight.Grid.Map.Rows, Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1)).Grid!.Map.Rows);
            outcomes.Add(open);
        }
        Assert.Equal(2, outcomes.Count);
    }

    [Theory]
    [InlineData("goblin-warrior", '+', "opens the door")]
    [InlineData("goblin-warrior", '=', "rams the door")]
    [InlineData("wolf", '+', "rams the door")]
    public void AMonsterShutOut_ComesToTheDoor_AndThroughIt(string monster, char gate, string told)
    {
        var fight = Start(FightTests.Thorin(), monster, Walled(gate));
        Put(fight, fight.Player, "d7");
        Put(fight, fight.Enemies[0], "n7");
        for (int guard = 0; guard < 200 && !fight.IsOver && !Text(fight).Contains(told); guard++)
        {
            if (fight.Current.IsEnemy)
                CombatTactics.PlayMonsterTurn(fight, fight.Current);
            if (!fight.IsOver)
                fight.EndTurn();
        }
        Assert.Contains(told, Text(fight));
    }

    [Theory]
    [InlineData('+')]
    [InlineData('=')]
    public void AnAutomaticFight_OnBothSidesOfADoor_ComesToItsEnd(char gate)
    {
        var fight = Start(FightTests.Thorin(), "2 goblin-warrior", Walled(gate));
        Put(fight, fight.Player, "d7");
        Put(fight, fight.Enemies[0], "s7");
        Put(fight, fight.Enemies[1], "s9");
        for (int guard = 0; guard < 400 && !fight.IsOver; guard++)
            if (fight.Current.IsEnemy)
            {
                CombatTactics.PlayMonsterTurn(fight, fight.Current);
                if (!fight.IsOver)
                    fight.EndTurn();
            }
            else
                CombatTactics.PlayPlayerTurn(fight);
        Assert.True(fight.IsOver, Text(fight));
    }

    [Fact]
    public void PushedIntoAPit_ACreatureFalls_HurtAndProne()
    {
        string[] rows = [.. Enumerable.Range(0, 14).Select(_ => ".........vv.............")];
        var fight = Start(FightTests.Thorin(), "ogre, goblin-warrior", rows);
        var goblin = fight.Enemies[1];
        Put(fight, fight.Enemies[0], "s2");
        Put(fight, fight.Player, "h7");
        Put(fight, goblin, "i7");
        fight.Grid!.Push(fight.Player, goblin, 10);
        Assert.Contains("goes over the edge", Text(fight));
        Assert.True(goblin.HitPoints < goblin.MaxHitPoints);
        Assert.True(goblin.Dead || goblin.Conditions.Has(Condition.Prone));
        // Nobody walks into it: the far side is out of reach.
        Assert.DoesNotContain(fight.Grid.Reach(fight.Player).Cells.Keys, c => c.X >= 9);
    }

    [Fact]
    public void Webs_StayOnTheMap_AndBurnUnderFire()
    {
        var fight = Start(Wizard(5, "web", "fireball"), "2 ogre", Field);
        Put(fight, fight.Player, "b7");
        Put(fight, fight.Enemies[0], "k7");
        Put(fight, fight.Enemies[1], "x1");
        FightCommands.Execute(fight, "cast web scroll k7");
        var web = Assert.Single(fight.LingeringAreas);
        Assert.Equal("web", web.SpellId);
        Assert.Contains("web", fight.Player.Sheet.ActiveSpells);
        while (!fight.IsOver && (fight.Current != fight.Player || fight.Player.ActionUsed))
            fight.EndTurn();
        FightCommands.Execute(fight, "cast fireball scroll k7");
        Assert.Contains("the webs catch fire", Text(fight));
        Assert.Empty(fight.LingeringAreas);
        Assert.False(fight.Enemies[0].Conditions.Has(Condition.Restrained));
    }

    [Fact]
    public void AFogCloud_HidesThoseInItAndBehindIt_UntilTheConcentrationEnds()
    {
        var fight = Start(Wizard(5, "fog-cloud", "web"), "2 ogre", Field);
        var (inside, beside) = (fight.Enemies[0], fight.Enemies[1]);
        Put(fight, fight.Player, "b7");
        Put(fight, inside, "l7");
        Put(fight, beside, "f1");
        FightCommands.Execute(fight, "cast fog-cloud scroll l7");
        Assert.False(fight.CanSee(fight.Player, inside), Text(fight));
        Assert.False(fight.CanSee(inside, fight.Player));
        Assert.True(fight.CanSee(fight.Player, beside));
        Put(fight, inside, "u7");
        Assert.False(fight.CanSee(fight.Player, inside));
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1));
        Assert.False(restored.CanSee(restored.Player, restored.Enemies[0]));
        while (!fight.IsOver && (fight.Current != fight.Player || fight.Player.ActionUsed))
            fight.EndTurn();
        FightCommands.Execute(fight, "cast web scroll b13");
        Assert.DoesNotContain(fight.LingeringAreas, a => a.Obscures);
        Assert.True(fight.CanSee(fight.Player, inside));
    }

    [Fact]
    public void AFogCloud_IsNotOffered_OnZones()
    {
        var fight = Fight.Start(Catalog, Wizard(5, "fog-cloud"), Encounters.Parse(Catalog, "ogre", CombatRange.Near), new SeededRandomSource(1));
        Assert.ThrowsAny<Exception>(() => FightCommands.Execute(fight, "cast fog-cloud scroll"));
    }
}
