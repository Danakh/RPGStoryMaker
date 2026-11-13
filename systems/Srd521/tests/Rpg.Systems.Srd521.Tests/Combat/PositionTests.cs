using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Positions on the line of bands: a companion or an ally may go ahead of the party to reach an enemy; every distance is
/// measured between two combatants, the player character staying the party's anchor.
/// </summary>
public class PositionTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Thorin, Pip and a wolf that only bites, against goblins far away: the first seed where one of them went ahead on its own.</summary>
    private static Fight PipAhead()
    {
        var pip = FightTests.Pip() with { Name = "Pip" };
        for (ulong seed = 1; seed <= 80; seed++)
        {
            var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("goblin-warrior", 2, CombatRange.Far)], new SeededRandomSource(seed),
                companions: [new FightCompanion("pip", pip, CompanionTactics.Parse("""[{"action":"attack","target":"nearest"}]"""))],
                allies: [new FightAlly("Croc", "wolf")]);
            for (int turn = 0; turn < 3 && !fight.IsOver; turn++)
            {
                if (fight.PartySide.Any(Fight.Apart) && fight.Current.IsHero)
                    return fight;
                fight.EndTurn();
            }
        }
        throw new InvalidOperationException("Nobody of the party went ahead.");
    }

    [Fact]
    public void Distances_AreMeasuredBetweenTwoCombatants()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], new SeededRandomSource(1),
            allies: [new FightAlly("Varek", "guard")]);
        var (goblin, varek) = (fight.Enemies[0], fight.Allies[0]);

        Assert.Equal(CombatRange.Near, Fight.RangeBetween(fight.Player, goblin));
        Assert.Equal(CombatRange.Melee, Fight.RangeBetween(fight.Player, varek));
        Assert.Equal(CombatRange.Near, Fight.RangeBetween(varek, goblin));
        Assert.False(Fight.Apart(varek));

        // Gone ahead, the one in front is in melee with the goblin, the party a band behind.
        var ahead = PipAhead();
        var front = ahead.PartySide.First(Fight.Apart);
        Assert.Equal((CombatRange)front.Advance, Fight.RangeBetween(front, ahead.Player));
    }

    [Fact]
    public void ACompanion_GoesAheadToReachAnEnemy_AndTheRetreatGathersTheParty()
    {
        var fight = PipAhead();
        var ahead = fight.PartySide.First(Fight.Apart);
        var log = string.Join("\n", fight.Log.Select(e => e.Text.French));
        Assert.Contains($"{ahead.Name.French} s’avance vers", log);
        // An enemy in melee with the one ahead is not in melee with Thorin.
        Assert.All(fight.Enemies.Where(e => !e.Dead && Fight.RangeBetween(ahead, e) == CombatRange.Melee),
            e => Assert.NotEqual(CombatRange.Melee, Fight.RangeBetween(fight.Player, e)));

        // Saved with the fight.
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(9));
        Assert.Equal(ahead.Advance, restored.Find(ahead.Id).Advance);

        // Thorin backs away: everyone comes back with him.
        if (!fight.Player.ActionUsed && fight.Speed(fight.Player) > 0)
        {
            fight.Retreat();
            Assert.All(fight.PartySide.Where(p => !p.Dead), p => Assert.Equal(0, p.Advance));
        }
    }
}
