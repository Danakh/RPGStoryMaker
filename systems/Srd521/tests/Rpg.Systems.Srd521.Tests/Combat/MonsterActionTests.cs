using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The monsters' actions forcing a saving throw from the stat blocks of the whole bestiary (milestone 4): areas measured on
/// the line of zones, half damage on a success, recharge, uses per day, conditions ended by a repeated save.
/// </summary>
public class MonsterActionTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void ADragonWyrmling_Breathes_HalfOnASave_ThenWaitsForItsRecharge()
    {
        var breath = Catalog.Monsters["red-dragon-wyrmling"].SaveAttacks.Single();
        Assert.Equal((MonsterArea.Melee, 5, true, "7d6"), (breath.Area, breath.Recharge!.Value, breath.HalfOnSuccess, breath.Damage!));

        // The wyrmling acts first and breathes (Dex save 18: half of 7d6 [1 × 7]); next turn its breath recharges on a 6.
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("red-dragon-wyrmling", 1, CombatRange.Melee)],
            new ScriptedRandomSource([1, 20, /* save */ 18, 1, 1, 1, 1, 1, 1, 1, /* recharge */ 6, /* save */ 18, 1, 1, 1, 1, 1, 1, 1]));
        int max = fight.Player.MaxHitPoints;
        Assert.Equal(max - 3, fight.Player.HitPoints);
        Assert.Contains("Dragonnet rouge — Souffle de feu : Thorin.", Text(fight));

        fight.EndTurn();
        Assert.Contains("Dragonnet rouge : Souffle de feu se recharge (1d6 [6]).", Text(fight));
        Assert.Equal(2, fight.Log.Count(e => e.Text.French.StartsWith("Dragonnet rouge — Souffle de feu")));
        Assert.Equal(max - 6, fight.Player.HitPoints);
    }

    [Fact]
    public void AnActionsCondition_EndsWithARepeatedSave()
    {
        // The chuul’s tentacles: Poisoned (and paralyzed while so), a Constitution save at the end of each of its turns.
        var tentacles = Catalog.Monsters["chuul"].SaveAttacks.Single();
        Assert.Equal((Condition.Poisoned, true), (tentacles.Condition!.Value, tentacles.RepeatSave));

        var lion = Catalog.Monsters["lion"].SaveAttacks.Single(a => a.Id == "roar");
        Assert.Equal((MonsterArea.Single, 15, Condition.Frightened), (lion.Area, lion.RangeFeet, lion.Condition!.Value));
    }

    [Fact]
    public void LinesAndCones_ReachTheirZones()
    {
        Assert.Equal(MonsterArea.Near, Catalog.Monsters["black-dragon-wyrmling"].SaveAttacks.Single().Area); // a 30-foot Line
        Assert.Equal(MonsterArea.Melee, Catalog.Monsters["winter-wolf"].SaveAttacks.Single().Area);          // 15-foot Cone
        Assert.Equal(1, Catalog.Monsters["dretch"].SaveAttacks.Single().PerDay);
    }
}
