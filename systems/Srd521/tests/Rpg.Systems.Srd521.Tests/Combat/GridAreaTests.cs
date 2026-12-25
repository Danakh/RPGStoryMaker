using System.Text.Json;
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

/// <summary>Areas of effect on a map: their exact shape, who they catch — friends too —, where they are laid and what stays there.</summary>
public class GridAreaTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static readonly string[] Field = [.. Enumerable.Repeat(new string('.', 24), 14)];

    private static Cell C(string text) => Cell.TryParse(text, out var cell) ? cell : throw new ArgumentException(text);

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.English));

    /// <summary>A wizard carrying scrolls of these spells, whatever the build chose to prepare.</summary>
    private static CharacterSheet Wizard(int level, params string[] scrolls)
    {
        var sheet = Builds.AtLevel(Pregenerated.OfClass("wizard")!, level, Catalog);
        return sheet with { Inventory = [.. sheet.Inventory, .. scrolls.Select(s => new InventoryEntry("spell-scroll-" + s, 2))] };
    }

    private static Fight Start(CharacterSheet hero, string enemies, string[]? rows = null, IReadOnlyList<FightCompanion>? companions = null) =>
        Enumerable.Range(1, 300).Select(seed => Fight.Start(Catalog, hero, Encounters.Parse(Catalog, enemies, CombatRange.Near), new SeededRandomSource((ulong)seed),
                light: LightLevel.Bright, companions: companions, map: new() { Theme = MapThemes.Clearing, Rows = rows ?? Field, Start = new(3, 6) }))
            .First(f => !f.IsOver && f.Current == f.Player && f.Round == 1 && f.Order[0] == f.Player);

    private static void Put(Fight fight, Combatant c, string cell) => fight.Grid!.Put(c, C(cell));

    private static IReadOnlyList<FightCompanion> WithThorin() => [new("thorin", FightTests.Thorin(), CompanionTactics.Parse("fighter"))];

    [Fact]
    public void AFireball_BurnsEveryoneInIt_FriendsIncluded_AndNobodyElse()
    {
        var fight = Start(Wizard(5, "fireball"), "3 ogre", companions: WithThorin());
        var (near, edge, far) = (fight.Enemies[0], fight.Enemies[1], fight.Enemies[2]);
        var thorin = fight.Companions[0];
        Put(fight, fight.Player, "b7");
        Put(fight, near, "k7");
        Put(fight, edge, "n7");
        Put(fight, far, "s7");
        Put(fight, thorin, "i7");
        FightCommands.Execute(fight, "cast fireball scroll k7");
        Assert.True(near.HitPoints < near.MaxHitPoints, Text(fight));
        Assert.True(edge.HitPoints < edge.MaxHitPoints, Text(fight));
        Assert.Equal(far.MaxHitPoints, far.HitPoints);
        Assert.True(thorin.HitPoints < thorin.MaxHitPoints, Text(fight));
        Assert.Contains("Fireball at k7", Text(fight));
    }

    [Fact]
    public void AimedAtAnEnemy_AnAreaIsLaidSoAsToSpareFriends()
    {
        var fight = Start(Wizard(9, "fireball"), "2 ogre", companions: WithThorin());
        Put(fight, fight.Player, "b7");
        Put(fight, fight.Companions[0], "i7");
        Put(fight, fight.Enemies[0], "k7");
        Put(fight, fight.Enemies[1], "n7");
        FightCommands.Execute(fight, "cast fireball scroll 1");
        Assert.All(fight.Enemies, e => Assert.True(e.HitPoints < e.MaxHitPoints));
        Assert.Equal(fight.Companions[0].MaxHitPoints, fight.Companions[0].HitPoints);
    }

    [Fact]
    public void ASquareOutOfRangeOrOutOfSight_IsRefused_AndNothingIsSpent()
    {
        string[] rows = [.. Enumerable.Range(0, 14).Select(y => y == 0 ? new string('.', 24) : "............#...........")];
        var fight = Start(Wizard(9, "fireball", "shatter"), "ogre", rows);
        Put(fight, fight.Player, "b7");
        Put(fight, fight.Enemies[0], "f7");
        Assert.Throws<LocalizedException>(() => FightCommands.Execute(fight, "cast fireball scroll t10"));
        Assert.Throws<LocalizedException>(() => FightCommands.Execute(fight, "cast shatter scroll x1"));
        Assert.Throws<LocalizedException>(() => FightCommands.Execute(fight, "cast fireball scroll m7"));
        Assert.False(fight.Player.ActionUsed);
        // An empty square in sight is the player's to choose.
        FightCommands.Execute(fight, "cast fireball scroll l14");
        Assert.True(fight.Player.ActionUsed);
        Assert.Contains("nobody in the area", Text(fight));
    }

    [Fact]
    public void ACone_StartsAtItsCaster_AndPointsAtTheSquare()
    {
        var fight = Start(Wizard(3, "burning-hands"), "2 ogre");
        Put(fight, fight.Player, "h7");
        Put(fight, fight.Enemies[0], "j7");
        Put(fight, fight.Enemies[1], "e7");
        FightCommands.Execute(fight, "cast burning hands scroll j7");
        Assert.True(fight.Enemies[0].HitPoints < fight.Enemies[0].MaxHitPoints);
        Assert.Equal(fight.Enemies[1].MaxHitPoints, fight.Enemies[1].HitPoints);
        Assert.Equal(fight.Player.MaxHitPoints, fight.Player.HitPoints);
    }

    [Fact]
    public void SculptSpells_SparesFriendsCaught()
    {
        var hero = Wizard(6, "fireball");
        Assert.NotNull(CharacterEvaluator.Evaluate(hero, Catalog).Stats!.SculptSpellsSource);
        var fight = Start(hero, "ogre", companions: WithThorin());
        Put(fight, fight.Player, "b7");
        Put(fight, fight.Enemies[0], "k7");
        Put(fight, fight.Companions[0], "j7");
        FightCommands.Execute(fight, "cast fireball scroll k7");
        Assert.True(fight.Enemies[0].HitPoints < fight.Enemies[0].MaxHitPoints);
        Assert.Equal(fight.Companions[0].MaxHitPoints, fight.Companions[0].HitPoints);
        Assert.Contains("Spared: Thorin", Text(fight));
    }

    [Fact]
    public void AGreaseStaysOnItsSquares_WhoeverWalksThere()
    {
        var fight = Start(Wizard(3, "grease"), "ogre", companions: WithThorin());
        Put(fight, fight.Player, "b7");
        Put(fight, fight.Enemies[0], "k7");
        FightCommands.Execute(fight, "cast grease scroll k7");
        var area = Assert.Single(fight.LingeringAreas);
        Assert.Equal(4, area.Squares!.Count);
        Assert.Contains("k7", area.Squares);
        var json = JsonSerializer.Serialize(fight.Save(), CharacterSheetJson.Options);
        var restored = Fight.Restore(Catalog, JsonSerializer.Deserialize<FightState>(json, CharacterSheetJson.Options)!, new SeededRandomSource(1));
        Assert.Equal(json, JsonSerializer.Serialize(restored.Save(), CharacterSheetJson.Options));
        // A friend walking into it is no safer than an enemy.
        Put(fight, fight.Companions[0], "k7");
        Assert.True(fight.InHarmsWay(fight.Companions[0]));
        Put(fight, fight.Companions[0], "b9");
        Assert.False(fight.InHarmsWay(fight.Companions[0]));
    }

    [Fact]
    public void AConditionOnAFriend_EndsWithTheConcentration()
    {
        for (ulong seed = 0; seed < 40; seed++)
        {
            var fight = Start(Wizard(5, "hypnotic-pattern"), "ogre", companions: WithThorin());
            var thorin = fight.Companions[0];
            Put(fight, fight.Player, "b7");
            Put(fight, fight.Enemies[0], "k7");
            Put(fight, thorin, "j7");
            for (ulong skip = 0; skip < seed; skip++)
                fight.Roll(1, 20);
            FightCommands.Execute(fight, "cast hypnotic pattern scroll k7");
            if (!thorin.Conditions.Has(Condition.Charmed))
                continue;
            Assert.True(thorin.Incapacitated);
            fight.EndConcentration(new("fin", "over"));
            Assert.False(thorin.Conditions.Has(Condition.Charmed), $"{thorin.ConcentrationBy} / {string.Join(",", thorin.SpellConditions)}\n{Text(fight)}");
            Assert.False(thorin.Incapacitated);
            return;
        }
        Assert.Fail("Thorin never failed the save.");
    }

    [Fact]
    public void AMonstersArea_CatchesItsOwnSide_WhichItWeighs()
    {
        var fight = Start(FightTests.Thorin(), "dretch, goblin-warrior");
        var (dretch, goblin) = (fight.Enemies.First(e => e.Monster!.Id == "dretch"), fight.Enemies.First(e => e.Monster!.Id == "goblin-warrior"));
        var cloud = dretch.Monster!.SaveAttacks.Single();
        Put(fight, dretch, "e7");
        Put(fight, fight.Player, "g7");
        Put(fight, goblin, "e6");
        double among = fight.ExpectedSaveAttack(dretch, cloud, fight.Player);
        Put(fight, goblin, "x7");
        Assert.True(fight.ExpectedSaveAttack(dretch, cloud, fight.Player) > among);
        Put(fight, goblin, "e6");
        fight.MonsterSaveAttack(dretch, cloud, fight.Player);
        Assert.Contains("Goblin Warrior, Constitution", Text(fight));
        Assert.Contains("Thorin, Constitution", Text(fight));
    }

    [Fact]
    public void ABreath_ReachesItsOwnLength()
    {
        var fight = Start(FightTests.Thorin(), "young-red-dragon");
        var dragon = fight.Enemies[0];
        var breath = dragon.Monster!.SaveAttacks.First(a => a.Id == "fire-breath");
        Put(fight, dragon, "b7");
        Put(fight, fight.Player, "h7");
        Assert.Equal([fight.Player], fight.SaveAttackTargets(dragon, breath));
        // The seventh square is beyond the 30 feet.
        Put(fight, fight.Player, "k7");
        Assert.Empty(fight.SaveAttackTargets(dragon, breath));
    }

    [Fact]
    public void ADeathBurst_ReachesItsOwnRadius()
    {
        var fight = Start(FightTests.Thorin(), "magmin, ogre", companions: [new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);
        var magmin = fight.Enemies.First(e => e.Monster!.Id == "magmin");
        Put(fight, magmin, "h7");
        Put(fight, fight.Player, "g7");
        Put(fight, fight.Companions[0], "j7");
        Put(fight, fight.Enemies.First(e => e != magmin), "p7");
        magmin.HitPoints = 1;
        for (int i = 0; i < 40 && !magmin.Dead; i++)
        {
            fight.Player.ActionUsed = false;
            fight.Attack(fight.AttacksOf(fight.Player).First(o => o.Melee).Id, magmin.Id);
        }
        Assert.True(magmin.Dead);
        // 10 feet: Pip, two squares away, saves too.
        Assert.Contains("Pip, Dexterity", Text(fight));
        Assert.DoesNotContain("Ogre, Dexterity", Text(fight));
    }

    [Fact]
    public void EveryAreaOfTheContent_HasAShape()
    {
        Assert.All(Catalog.Spells.Values.Where(s => s.Effect is SpellSaveEffect { Area: not SpellArea.Single }), s => Assert.NotNull(s.Effect!.Shape));
        Assert.Equal(new AreaOfEffect(AreaShape.Sphere, 20), Catalog.Spells["fireball"].Effect!.Shape);
        Assert.Equal(100, Catalog.Spells["lightning-bolt"].Effect!.Shape!.Feet);
        Assert.Equal(20, Catalog.Spells["confusion"].Effect!.Shape!.Upcast(2).Feet);
    }
}
