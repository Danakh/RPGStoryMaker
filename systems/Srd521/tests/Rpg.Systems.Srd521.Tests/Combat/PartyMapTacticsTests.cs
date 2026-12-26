using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>How the party's automatic turns are played on a map: who keeps away, who guards, where healing is given from.</summary>
public class PartyMapTacticsTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static readonly string[] Field = [.. Enumerable.Repeat(new string('.', 24), 14)];

    private static Cell C(string text) => Cell.TryParse(text, out var cell) ? cell : throw new ArgumentException(text);

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.English));

    /// <summary>The first turn of the companion, right after the hero's; everyone unhurt and hard to kill.</summary>
    private static Fight Start(string @class, string tactics, string enemies, params (string Who, string Cell)[] at)
    {
        var companion = Builds.AtLevel(Pregenerated.OfClass(@class)!, 5, Catalog);
        var fight = Enumerable.Range(1, 800).Select(seed => Fight.Start(Catalog, FightTests.Thorin(), Encounters.Parse(Catalog, enemies, CombatRange.Near), new SeededRandomSource((ulong)seed),
                light: LightLevel.Bright, companions: [new("friend", companion, CompanionTactics.Parse(tactics))], map: new() { Theme = MapThemes.Clearing, Rows = Field, Start = new(3, 6) }))
            .First(f => !f.IsOver && f.Round == 1 && f.Order[0] == f.Player && f.Order[1] == f.Companions[0]);
        foreach (var c in fight.Order)
            c.HitPoints = c.MaxHitPoints = 500;
        foreach (var (who, cell) in at)
            fight.Grid!.Put(who == "thorin" ? fight.Player : who == "friend" ? fight.Companions[0] : fight.Enemies[int.Parse(who)], C(cell));
        fight.EndTurn();
        Assert.Equal(fight.Companions[0], fight.Current);
        return fight;
    }

    [Fact]
    public void TheRole_IsWhatAMemberDoesBest()
    {
        foreach (var (@class, role) in new[] { ("wizard", MonsterRole.Shooter), ("warlock", MonsterRole.Shooter), ("barbarian", MonsterRole.Pack), ("paladin", MonsterRole.Pack) })
        {
            var fight = Start(@class, "fighter", "ogre");
            Assert.Equal(role, new PartyTactics(fight, fight.Companions[0]).Role);
        }
    }

    [Fact]
    public void AShooter_EndsItsTurnAwayFromTheEnemy_StillInSight()
    {
        var fight = Start("wizard", "fighter", "ogre", ("thorin", "c3"), ("friend", "h7"), ("0", "k7"));
        var wizard = fight.Companions[0];
        CompanionTactics.PlayTurn(fight, wizard);
        Assert.True(wizard.ActionUsed, Text(fight));
        Assert.True(fight.Distance(wizard, fight.Enemies[0]) >= 30, Text(fight));
        Assert.True(fight.InSight(wizard, fight.Enemies[0]), Text(fight));
    }

    [Fact]
    public void AHealer_WalksToWhereTheHealReaches_AndNoFarther()
    {
        // The hero is down at the other end, an ogre standing over them: Healing Word reaches 60 feet.
        var fight = Start("cleric", "support", "ogre", ("thorin", "u7"), ("friend", "e7"), ("0", "v7"));
        fight.Player.HitPoints = 0;
        var cleric = fight.Companions[0];
        Assert.True(fight.Distance(cleric, fight.Player) > 60);
        CompanionTactics.PlayTurn(fight, cleric);
        Assert.True(fight.Player.HitPoints > 0, Text(fight));
        Assert.True(fight.Distance(cleric, fight.Enemies[0]) > 10, Text(fight));
    }

    [Fact]
    public void ABodyguard_StrikesWhoeverThreatensTheHero()
    {
        // One goblin beside the bodyguard, another on the hero.
        foreach (var (tactics, struck) in new[] { ("guardian", 1), ("""[{"action":"attack","target":"nearest"}]""", 0) })
        {
            var fight = Start("fighter", tactics, "2 ogre", ("thorin", "c3"), ("friend", "h7"), ("0", "i7"), ("1", "d4"));
            // Free to go: the ogre beside them has used its Reaction.
            fight.Enemies[0].ReactionUsed = true;
            CompanionTactics.PlayTurn(fight, fight.Companions[0]);
            Assert.True(fight.InMelee(fight.Companions[0], fight.Enemies[struck]), Text(fight));
        }
    }

    [Fact]
    public void ABodyguard_WithNobodyToStrike_StaysBesideTheHero()
    {
        var fight = Start("fighter", "guardian", "ogre", ("thorin", "c3"), ("friend", "h3"), ("0", "x14"));
        fight.Companions[0].ActionUsed = true;
        new PartyTactics(fight, fight.Companions[0]).Withdraw();
        Assert.True(fight.Distance(fight.Companions[0], fight.Player) <= 10, Text(fight));
    }
}
