using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>How monsters fight on a map: their role, and what their Intelligence makes of it.</summary>
public class MonsterMapTacticsTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static readonly string[] Field = [.. Enumerable.Repeat(new string('.', 24), 14)];

    private static Cell C(string text) => Cell.TryParse(text, out var cell) ? cell : throw new ArgumentException(text);

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.English));

    /// <summary>A fight of Thorin and a wizard, everyone unhurt and hard to kill, at the hero's first turn, the enemy <paramref name="next"/> acting right after them.</summary>
    private static Fight Start(string enemies, params (string Who, string Cell)[] at) => Start(Field, enemies, 0, at);

    private static Fight Start(string[] rows, string enemies, int next, params (string Who, string Cell)[] at)
    {
        var wizard = Builds.AtLevel(Pregenerated.OfClass("wizard")!, 5, Catalog);
        var fight = Enumerable.Range(1, 500).Select(seed => Fight.Start(Catalog, FightTests.Thorin(), Encounters.Parse(Catalog, enemies, CombatRange.Near), new SeededRandomSource((ulong)seed),
                light: LightLevel.Bright, companions: [new("elora", wizard, CompanionTactics.Default)], map: new() { Theme = MapThemes.Clearing, Rows = rows, Start = new(3, 6) }))
            .First(f => !f.IsOver && f.Round == 1 && f.Order[0] == f.Player && f.Order[1] == f.Enemies[next]);
        foreach (var c in fight.Order)
            c.HitPoints = c.MaxHitPoints = 500;
        foreach (var (who, cell) in at)
            fight.Grid!.Put(who == "thorin" ? fight.Player : who == "elora" ? fight.Companions[0] : fight.Enemies[int.Parse(who)], C(cell));
        return fight;
    }

    /// <summary>The hero ends their turn: the enemy who acts right after them plays.</summary>
    private static void Play(Fight fight, Combatant monster)
    {
        Assert.Equal(monster, fight.Order[1]);
        fight.EndTurn();
    }

    private static MonsterTactics Of(Fight fight, int enemy = 0) => new(fight, fight.Enemies[enemy]);

    [Theory]
    [InlineData("zombie", MonsterRole.Melee, MonsterDiscipline.Mindless)]
    [InlineData("wolf", MonsterRole.Pack, MonsterDiscipline.Mindless)]
    [InlineData("ogre", MonsterRole.Brute, MonsterDiscipline.Instinctive)]
    [InlineData("skeleton", MonsterRole.Shooter, MonsterDiscipline.Instinctive)]
    [InlineData("goblin-warrior", MonsterRole.Lurker, MonsterDiscipline.Trained)]
    [InlineData("scout", MonsterRole.Shooter, MonsterDiscipline.Trained)]
    [InlineData("guard", MonsterRole.Melee, MonsterDiscipline.Trained)]
    [InlineData("mage", MonsterRole.Caster, MonsterDiscipline.Cunning)]
    [InlineData("adult-red-dragon", MonsterRole.Brute, MonsterDiscipline.Cunning)]
    // Written in the stat block's file: it shoots as well as it strikes, and does not hide behind its men.
    [InlineData("knight", MonsterRole.Melee, MonsterDiscipline.Trained)]
    public void RoleAndDiscipline_AreReadFromTheStatBlock(string id, MonsterRole role, MonsterDiscipline discipline)
    {
        Assert.Equal(role, MonsterTactics.RoleOf(Catalog.Monsters[id]));
        Assert.Equal(discipline, MonsterTactics.DisciplineOf(Catalog.Monsters[id]));
    }

    [Fact]
    public void TheMindless_RushAtTheNearest_TheTrainedStrikeTheMostHurt_TheCunningTheSpellcaster()
    {
        foreach (var (monster, expected) in new[] { ("zombie", "thorin"), ("guard", "elora"), ("bandit-captain", "elora") })
        {
            var fight = Start(monster, ("thorin", "h7"), ("elora", "h10"), ("0", "j7"));
            if (monster == "guard")
                fight.Companions[0].HitPoints = 200;
            var preferred = Of(fight).Preferred([fight.Player, fight.Companions[0]], fight.Player);
            Assert.Equal(expected, preferred == fight.Player ? "thorin" : "elora");
        }
    }

    [Fact]
    public void WhenNoWayLeadsToItsPrey_ACreatureGoesForAnother()
    {
        // Elora is walled in.
        string[] rows = [.. Enumerable.Range(0, 14).Select(y => y is 1 or 3 ? "...................###.." : y == 2 ? "...................#.#.." : new string('.', 24))];
        var fight = Start(rows, "ogre", 0, ("thorin", "c12"), ("elora", "u3"), ("0", "m6"));
        Assert.Equal(fight.Player, Of(fight).Toward([fight.Player, fight.Companions[0]], fight.Companions[0]));
    }

    [Fact]
    public void AnArea_NeverCatchesTheFriendsOfTheCunning_TheMindlessCareLittle()
    {
        Assert.True(MonsterTactics.FriendWeight(Start("mage").Enemies[0]) > 10);
        Assert.True(MonsterTactics.FriendWeight(Start("zombie").Enemies[0]) < 1);
        var fight = Start("mage, 2 ogre", ("thorin", "h7"), ("elora", "h9"), ("0", "r7"), ("1", "i7"), ("2", "i9"));
        var mage = fight.Enemies[0];
        Play(fight, mage);
        Assert.All(fight.Enemies.Skip(1), ogre => Assert.Equal(500, ogre.HitPoints));
    }

    [Fact]
    public void ATrainedShooter_TakesCoverAndDistance_WithoutLosingSightOfItsPrey()
    {
        string[] rows = [.. Enumerable.Range(0, 14).Select(y => y == 6 ? "............o..........." : new string('.', 24))];
        var fight = Start(rows, "scout", 0, ("thorin", "g7"), ("elora", "f7"), ("0", "j7"));
        var scout = fight.Enemies[0];
        Play(fight, scout);
        Assert.Contains("Scout", Text(fight));
        Assert.True(fight.Distance(scout, fight.Player) >= 30, Text(fight));
        Assert.True(fight.InSight(scout, fight.Player), Text(fight));
        Assert.False(fight.Player.ReactionUsed);
    }

    [Fact]
    public void ALurker_StrikesThenGoesOutOfSight()
    {
        string[] rows = [.. Enumerable.Range(0, 14).Select(y => y is > 3 and < 10 ? "............#..........." : new string('.', 24))];
        var fight = Start(rows, "goblin-warrior", 0, ("thorin", "g7"), ("elora", "g8"), ("0", "l4"));
        var goblin = fight.Enemies[0];
        Play(fight, goblin);
        Assert.Contains("Goblin Warrior → ", Text(fight));
        Assert.False(fight.InSight(goblin, fight.Player), Text(fight));
        Assert.False(fight.InSight(goblin, fight.Companions[0]), Text(fight));
    }

    [Fact]
    public void ADragon_WalksToWhereItsBreathReaches()
    {
        var fight = Start("young-red-dragon", ("thorin", "b7"), ("elora", "b9"), ("0", "s7"));
        Play(fight, fight.Enemies[0]);
        Assert.Contains("Fire Breath", Text(fight));
        Assert.All(fight.Party, p => Assert.True(p.HitPoints < 500, Text(fight)));
    }

    [Fact]
    public void WolvesSurroundTheirPrey()
    {
        var fight = Start(Field, "2 wolf", 1, ("thorin", "h7"), ("elora", "a1"), ("0", "g7"), ("1", "k7"));
        Play(fight, fight.Enemies[1]);
        Assert.True(fight.InMelee(fight.Enemies[1], fight.Player), Text(fight));
        Assert.True(fight.Distance(fight.Enemies[0], fight.Enemies[1]) >= 10, Text(fight));
    }
}
