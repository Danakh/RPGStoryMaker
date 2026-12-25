using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Game;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Fights on a map: spaces, moves, reach, sight, who the player commands.</summary>
public class GridFightTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static readonly string[] Field = [.. Enumerable.Repeat(new string('.', 20), 12)];

    private static TacticalMap Map(params string[] rows) => new() { Theme = MapThemes.Clearing, Rows = rows, Start = new(3, 5) };

    private static Cell C(string text) => Cell.TryParse(text, out var cell) ? cell : throw new ArgumentException(text);

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.English));

    /// <summary>A fight on this map whose first turn is the hero's.</summary>
    private static Fight Start(string enemies, string[]? rows = null, CombatRange range = CombatRange.Near, IReadOnlyList<FightCompanion>? companions = null, LightLevel light = LightLevel.Bright,
        CharacterSheet? hero = null, IReadOnlyList<FightAlly>? allies = null) =>
        Enumerable.Range(1, 200).Select(seed => Fight.Start(Catalog, hero ?? FightTests.Thorin(), Encounters.Parse(Catalog, enemies, range), new SeededRandomSource((ulong)seed),
                light: light, companions: companions, allies: allies, map: Map(rows ?? Field)))
            .First(f => !f.IsOver && f.Current == f.Player && f.Round == 1 && f.Order[0] == f.Player);

    private static void Put(Fight fight, Combatant c, string cell) => fight.Grid!.Put(c, C(cell));

    [Fact]
    public void EveryoneIsPlaced_AtTheDistanceAskedFor()
    {
        foreach (var (range, least, most) in new[] { (CombatRange.Melee, 5, 10), (CombatRange.Near, 25, 35), (CombatRange.Far, 50, 75) })
        {
            var fight = Start("3 goblin-warrior", range: range);
            Assert.All(fight.Enemies, e => Assert.InRange(fight.Distance(fight.Player, e), least, most));
            Assert.Equal(4, fight.Order.Select(c => fight.SpaceOf(c)!.Value.Anchor).Distinct().Count());
        }
    }

    [Fact]
    public void AMove_CostsItsSquares_AndMaySplitAroundAnAttack()
    {
        var fight = Start("goblin-warrior");
        var goblin = fight.Enemies[0];
        Put(fight, fight.Player, "d6");
        Put(fight, goblin, "h6");
        int movement = fight.Player.MovementLeft;
        fight.MoveTo(C("g6"));
        Assert.Equal(movement - 15, fight.Player.MovementLeft);
        Assert.True(fight.InMelee(goblin));
        goblin.HitPoints = 100;
        fight.Attack(fight.AttacksOf(fight.Player).First(o => o.Melee).Id, goblin.Id);
        fight.MoveTo(C("g7"));
        Assert.Equal(movement - 20, fight.Player.MovementLeft);
        Assert.Throws<LocalizedException>(() => fight.MoveTo(C("t12")));
        Assert.Throws<LocalizedException>(() => fight.MoveTo(C("h6")));
    }

    [Fact]
    public void LeavingReach_ProvokesAnOpportunityAttack_AnnouncedBeforehand_NotMovingAroundTheEnemy()
    {
        var fight = Start("goblin-warrior");
        var goblin = fight.Enemies[0];
        Put(fight, fight.Player, "g6");
        Put(fight, goblin, "h6");
        var moves = fight.Moves(fight.Player);
        Assert.Empty(moves.Single(m => m.Cell == C("h7")).Provokes);
        Assert.Equal([goblin], moves.Single(m => m.Cell == C("e6")).Provokes);
        fight.MoveTo(C("h7"));
        Assert.False(goblin.ReactionUsed);
        fight.MoveTo(C("f8"));
        Assert.True(goblin.ReactionUsed);
        Assert.Contains("Opportunity Attack", Text(fight));
    }

    [Fact]
    public void Disengaging_ProvokesNothing()
    {
        var fight = Start("goblin-warrior");
        Put(fight, fight.Player, "g6");
        Put(fight, fight.Enemies[0], "h6");
        fight.Disengage();
        Assert.All(fight.Moves(fight.Player), m => Assert.Empty(m.Provokes));
        fight.MoveTo(C("e6"));
        Assert.False(fight.Enemies[0].ReactionUsed);
    }

    [Fact]
    public void TheHeroMovesAlone_TheCompanionStaysWhereTheyAre()
    {
        var fight = Start("goblin-warrior", companions: [new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);
        var pip = fight.Companions[0];
        Put(fight, fight.Enemies[0], "t1");
        var before = fight.SpaceOf(pip)!.Value.Anchor;
        fight.MoveTo(C("i6"));
        Assert.Equal(before, fight.SpaceOf(pip)!.Value.Anchor);
    }

    [Fact]
    public void ALargeCreature_TakesFourSquares_AndIsHitFromAnyOfThem()
    {
        var fight = Start("ogre");
        var ogre = fight.Enemies[0];
        Put(fight, ogre, "h5");
        Assert.Equal(4, fight.SpaceOf(ogre)!.Value.Cells().Count());
        Put(fight, fight.Player, "g7");
        Assert.True(fight.InMelee(ogre));
        Put(fight, fight.Player, "f7");
        Assert.False(fight.InMelee(ogre));
        Assert.DoesNotContain(fight.Moves(fight.Player), m => m.Cell == C("i6"));
    }

    [Fact]
    public void AWall_HidesFromAttacksAndSpells_AnObstacleGivesHalfCover()
    {
        string[] rows = [.. Enumerable.Range(0, 12).Select(y => y == 5 ? ".....#......o......." : y is 4 or 6 ? ".....#.............." : new string('.', 20))];
        var fight = Start("goblin-warrior", rows, hero: FightTests.Pip());
        var goblin = fight.Enemies[0];
        var bow = fight.AttacksOf(fight.Player).First(o => !o.Melee);
        Put(fight, fight.Player, "d6");
        Put(fight, goblin, "h6");
        Assert.NotNull(fight.CheckAttack(fight.Player, bow, goblin));
        Assert.Equal("out of sight", fight.Field.Describe(fight.Player, goblin).English.Split(", ")[^1]);
        Put(fight, fight.Player, "k6");
        Put(fight, goblin, "o6");
        Assert.Null(fight.CheckAttack(fight.Player, bow, goblin));
        fight.Attack(bow.Id, goblin.Id);
        Assert.Contains("Half Cover", Text(fight));
    }

    [Fact]
    public void Shove_PushesFiveFeet_StraightAway_UnlessAWallStopsIt()
    {
        var fight = Start("goblin-warrior");
        var goblin = fight.Enemies[0];
        Put(fight, fight.Player, "g6");
        Put(fight, goblin, "h6");
        fight.Field.Push(fight.Player, goblin, 5);
        Assert.Equal(C("i6"), fight.SpaceOf(goblin)!.Value.Anchor);
        fight.Field.Push(fight.Player, goblin);
        Assert.Equal(C("k6"), fight.SpaceOf(goblin)!.Value.Anchor);
        Put(fight, goblin, "t6");
        Put(fight, fight.Player, "s6");
        fight.Field.Push(fight.Player, goblin);
        Assert.Equal(C("t6"), fight.SpaceOf(goblin)!.Value.Anchor);
    }

    [Fact]
    public void Darkness_IsLitFromWhereTheTorchIs()
    {
        var map = Map(Field) with { Lights = [new(C("p6"), 4, 8)] };
        var fight = Fight.Start(Catalog, FightTests.Thorin(), Encounters.Parse(Catalog, "2 goblin-warrior", CombatRange.Far), new SeededRandomSource(1), light: LightLevel.Darkness, map: map);
        Put(fight, fight.Enemies[0], "q6");
        Put(fight, fight.Enemies[1], "j6");
        Assert.Equal(LightLevel.Bright, fight.LightAt(fight.Enemies[0]));
        Assert.Equal(LightLevel.Dim, fight.LightAt(fight.Enemies[1]));
        Put(fight, fight.Enemies[1], "a12");
        Assert.Equal(LightLevel.Darkness, fight.LightAt(fight.Enemies[1]));
    }

    [Fact]
    public void ThePlayerCommandsTheCompanions_UnlessTheyLeaveThemToTheirTactics()
    {
        var fight = Start("2 goblin-warrior", companions: [new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);
        var pip = fight.Companions[0];
        foreach (var e in fight.Order)
            e.HitPoints = e.MaxHitPoints = 500;
        bool played = false;
        for (int turn = 0; turn < 6 && !fight.IsOver; turn++)
        {
            played |= fight.Current == pip;
            Assert.Equal(fight.Current, fight.Active);
            fight.EndTurn();
        }
        Assert.True(played);

        fight.Delegate(pip, true);
        Assert.False(fight.Commanded(pip));
        for (int turn = 0; turn < 4 && !fight.IsOver; turn++)
        {
            Assert.Equal(fight.Player, fight.Current);
            fight.EndTurn();
        }
    }

    [Fact]
    public void AFollower_IsNeverCommanded_ASummonedCreatureIs()
    {
        var fight = Start("goblin-warrior", allies: [new FightAlly("Varek", "guard")]);
        var varek = fight.Allies[0];
        Assert.False(fight.Commandable(varek));
        varek.SummonKey = "test";
        Assert.True(fight.Commanded(varek));
    }

    [Fact]
    public void TheParty_FleesFromTheEdgeOfTheMap_Together()
    {
        var fight = Start("goblin-warrior", companions: [new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);
        Put(fight, fight.Player, "a6");
        Put(fight, fight.Companions[0], "h6");
        Assert.NotNull(fight.CanFlee());
        Put(fight, fight.Companions[0], "a8");
        Assert.Null(fight.CanFlee());
        fight.Flee();
        Assert.Equal(CombatOutcome.Escaped, fight.Outcome);
    }

    [Fact]
    public void MistyStep_ReachesTheSquareAimedAt()
    {
        var fight = Start("goblin-warrior");
        Put(fight, fight.Player, "d6");
        fight.Aimed = C("i6");
        Assert.True(fight.Teleport(fight.Player, 30));
        Assert.Equal(C("i6"), fight.SpaceOf(fight.Player)!.Value.Anchor);
        fight.Aimed = C("t12");
        Assert.Throws<LocalizedException>(() => fight.Teleport(fight.Player, 30));
    }

    [Fact]
    public void ASavedFight_KeepsItsMapAndEveryonesSquare()
    {
        var fight = Start("2 goblin-warrior, ogre", companions: [new("pip", FightTests.Pip(), CompanionTactics.Parse("fighter"))]);
        fight.Delegate(fight.Companions[0], true);
        var json = JsonSerializer.Serialize(fight.Save(), CharacterSheetJson.Options);
        var restored = Fight.Restore(Catalog, JsonSerializer.Deserialize<FightState>(json, CharacterSheetJson.Options)!, new SeededRandomSource(1));
        Assert.Equal(fight.Map!.Rows, restored.Map!.Rows);
        Assert.Equal(fight.Order.Select(c => fight.SpaceOf(c)), restored.Order.Select(c => restored.SpaceOf(c)));
        Assert.True(restored.Companions[0].Delegated);
        Assert.Equal(json, JsonSerializer.Serialize(restored.Save(), CharacterSheetJson.Options));
    }

    /// <summary>During round 1 the hero of a level 17 Thief is twice in the turn order.</summary>
    [Fact]
    public void AFightSavedBeforeAThiefsSecondTurn_IsReadAgain()
    {
        var fight = Start("ogre", hero: Builds.AtLevel(Pregenerated.OfClass("rogue")!, 17, Catalog));
        Assert.Equal(2, fight.Order.Count(c => c == fight.Player));
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1));
        Assert.Equal(2, restored.Order.Count(c => c == restored.Player));
    }

    [Fact]
    public void AnAutomaticTurn_WalksToASquareItCanAttackFrom()
    {
        var fight = Start("ogre");
        var ogre = fight.Enemies[0];
        ogre.HitPoints = ogre.MaxHitPoints = 500;
        Put(fight, fight.Player, "d6");
        Put(fight, ogre, "i6");
        CombatTactics.PlayPlayerTurn(fight);
        Assert.Contains("Thorin → Ogre", Text(fight));
    }
}
