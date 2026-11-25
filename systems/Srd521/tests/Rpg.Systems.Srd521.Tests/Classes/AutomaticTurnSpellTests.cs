using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Spells the automatic turn casts for free (Natural Recovery) and Metamagic it adds to a slot spell.</summary>
public class AutomaticTurnSpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private sealed class Fixed(int value) : IRandomSource
    {
        public int NextInt(int minInclusive, int maxInclusive) => Math.Clamp(value, minInclusive, maxInclusive);
    }

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.English));

    [Fact]
    public void Druid_FreeCastsACircleSpell_WithNoSlotLeft()
    {
        var druid = Builds.AtLevel(DruidTests.Brin(5), 6, Catalog);
        var stats = CharacterEvaluator.Evaluate(druid, Catalog).Stats!;
        for (int level = 1; level <= stats.SpellSlots.Count; level++)
            druid = druid.WithExpendedUse(CharacterStats.SpellSlotId(level), stats.SpellSlots[level - 1].Maximum);
        var fight = Fight.Start(Catalog, druid, [new EnemyGroup("goblin-warrior", 3, CombatRange.Near)], new Fixed(10));
        CombatTactics.PlayPlayerTurn(fight);
        var free = CharacterEvaluator.Evaluate(fight.ResultingSheet, Catalog).Stats!;
        var freeCast = stats.Spells.First(s => s.FreeCastId is not null).FreeCastId!;
        Assert.Equal(0, free.RemainingUses(free.FreeCasts.Single(f => f.Id == freeCast)));
        Assert.Contains("no spell slot", Text(fight));
    }

    [Fact]
    public void Sorcerer_AddsEmpoweredSpell_ToASlotSpell()
    {
        var sheet = Builds.AtLevel(SorcererTests.Vesper(5), 6, Catalog).WithChoice("class.sorcerer.metamagic", ["empowered", "careful"]);
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 4, CombatRange.Near)], new Fixed(3));
        int points = fight.RemainingSorceryPoints;
        CombatTactics.PlayPlayerTurn(fight);
        Assert.Contains("Empowered Spell", Text(fight));
        Assert.Equal(points - 1, fight.RemainingSorceryPoints);
        // No Metamagic known: nothing is added.
        var plain = Fight.Start(Catalog, sheet.WithChoice("class.sorcerer.metamagic", ["careful", "quickened"]), [new EnemyGroup("goblin-warrior", 4, CombatRange.Near)], new Fixed(3));
        CombatTactics.PlayPlayerTurn(plain);
        Assert.DoesNotContain("Empowered Spell", Text(plain));
    }
}
