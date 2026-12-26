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

/// <summary>Height on a map: rising, coming down, striking from above, falling.</summary>
public class FlightTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static readonly string[] Field = [.. Enumerable.Repeat(new string('.', 24), 14)];

    private static Cell C(string text) => Cell.TryParse(text, out var cell) ? cell : throw new ArgumentException(text);

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.English));

    private static CharacterSheet Flier() => Builds.AtLevel(Pregenerated.OfClass("wizard")!, 5, Catalog) with { ActiveSpells = ["fly"] };

    private static Fight Start(CharacterSheet hero, string enemies, int ceiling = 0, string[]? rows = null) =>
        Enumerable.Range(1, 300).Select(seed => Fight.Start(Catalog, hero, Encounters.Parse(Catalog, enemies, CombatRange.Near), new SeededRandomSource((ulong)seed),
                light: LightLevel.Bright, map: new() { Theme = MapThemes.Clearing, Rows = rows ?? Field, Start = new(3, 6), CeilingFeet = ceiling }))
            .First(f => !f.IsOver && f.Current == f.Player && f.Round == 1 && f.Order[0] == f.Player);

    private static void Put(Fight fight, Combatant c, string cell) => fight.Grid!.Put(c, C(cell));

    [Fact]
    public void Rising_CostsMovement_AndTakesOutOfReach_WhichIsSaved()
    {
        var fight = Start(Flier(), "goblin-warrior");
        Put(fight, fight.Player, "e7");
        Put(fight, fight.Enemies[0], "g7");
        int before = fight.Player.MovementLeft;
        FightCommands.Execute(fight, "fly 20");
        Assert.Equal(before - 20, fight.Player.MovementLeft);
        Assert.Equal(20, fight.HeightOf(fight.Player));
        // Right underneath, it is still 20 feet away.
        Put(fight, fight.Enemies[0], "e7");
        Assert.Equal(20, fight.Distance(fight.Player, fight.Enemies[0]));
        Assert.False(fight.InMelee(fight.Player, fight.Enemies[0]));
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1));
        Assert.Equal(20, restored.HeightOf(restored.Player));
    }

    [Fact]
    public void OnlyThoseWhoFly_Rise_AndNotThroughTheCeiling()
    {
        var walker = Start(FightTests.Thorin(), "goblin-warrior");
        Assert.NotNull(walker.CanFlyTo(10));
        var inside = Start(Flier(), "goblin-warrior", ceiling: 15);
        Assert.Null(inside.CanFlyTo(10));
        Assert.NotNull(inside.CanFlyTo(15));
        Assert.NotNull(inside.CanFlyTo(0));
    }

    [Fact]
    public void RisingOutOfReach_ProvokesAnOpportunityAttack()
    {
        var fight = Start(Flier(), "ogre");
        Put(fight, fight.Player, "e7");
        Put(fight, fight.Enemies[0], "f7");
        FightCommands.Execute(fight, "fly 30");
        Assert.True(fight.Enemies[0].ReactionUsed, Text(fight));
    }

    [Fact]
    public void AloftWhenItCannotFlyAnyMore_ACreatureFalls_UnlessItHovers()
    {
        var fight = Start(FightTests.Thorin(), "harpy, specter, ogre");
        var (harpy, specter) = (fight.Enemies[0], fight.Enemies[1]);
        foreach (var c in new[] { harpy, specter })
        {
            fight.Grid!.SetHeight(c, 4);
            c.Conditions = c.Conditions.With(Condition.Prone);
        }
        fight.EndTurn();
        Assert.Contains("Harpy falls 20 feet", Text(fight).Replace("20 ft", "20 feet"));
        Assert.True(harpy.HitPoints < harpy.MaxHitPoints);
        Assert.DoesNotContain("Specter falls", Text(fight));
    }

    [Fact]
    public void AnArea_ReachesThoseAtItsHeightOnly()
    {
        var sheet = Flier();
        var fight = Start(sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry("spell-scroll-burning-hands", 1), new InventoryEntry("spell-scroll-shatter", 1)] }, "ogre, harpy");
        var (ogre, harpy) = (fight.Enemies[0], fight.Enemies[1]);
        Put(fight, fight.Player, "b7");
        Put(fight, ogre, "i7");
        Put(fight, harpy, "l7");
        fight.Grid!.SetHeight(harpy, 8);
        FightCommands.Execute(fight, "cast shatter scroll k7");
        Assert.True(ogre.HitPoints < ogre.MaxHitPoints, Text(fight));
        Assert.Equal(harpy.MaxHitPoints, harpy.HitPoints);
    }

    [Theory]
    [InlineData("manticore")]
    [InlineData("giant-owl")]
    [InlineData("harpy")]
    public void AFightAgainstAFlier_ComesToItsEnd(string monster)
    {
        for (ulong seed = 1; seed <= 5; seed++)
        {
            var fight = Fight.Start(Catalog, Builds.AtLevel(FightTests.Thorin(), 5, Catalog), Encounters.Parse(Catalog, monster, CombatRange.Near), new SeededRandomSource(seed),
                light: LightLevel.Bright, map: new() { Theme = MapThemes.Clearing, Rows = Field, Start = new(3, 6) });
            for (int guard = 0; guard < 400 && !fight.IsOver; guard++)
                CombatTactics.PlayPlayerTurn(fight);
            Assert.True(fight.IsOver, Text(fight));
        }
    }

    [Fact]
    public void AManticore_ShootsFromAbove()
    {
        var fight = Start(FightTests.Thorin(), "manticore");
        for (int guard = 0; guard < 6 && !fight.IsOver && fight.HeightOf(fight.Enemies[0]) == 0; guard++)
            fight.EndTurn();
        Assert.True(fight.IsOver || fight.HeightOf(fight.Enemies[0]) >= 10, Text(fight));
    }
}
