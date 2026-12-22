using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Characters;

/// <summary>An evaluation is kept with its sheet: asked for again it costs nothing, and a changed sheet never gets an old one.</summary>
public class CharacterEvaluationTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    [Fact]
    public void ASheet_IsEvaluatedOnce_AndAChangedOneAgain()
    {
        var sheet = Pregenerated.OfClass("fighter")!;
        var stats = CharacterEvaluator.Evaluate(sheet, Catalog).Stats!;

        Assert.Same(stats, CharacterEvaluator.Evaluate(sheet, Catalog).Stats);
        var bare = CharacterEvaluator.Evaluate(sheet with { Inventory = [.. sheet.Inventory.Select(e => e with { Equipped = false })] }, Catalog).Stats!;
        Assert.NotEqual(stats.ArmorClass.Total, bare.ArmorClass.Total);
        Assert.Equal(stats.ArmorClass.Total, CharacterEvaluator.Evaluate(sheet, Catalog).Stats!.ArmorClass.Total);
    }

    /// <summary>A fight's statistics follow its hit points and conditions, not those of the sheet it started from.</summary>
    [Fact]
    public void AFightsStatistics_FollowItsHitPointsAndConditions()
    {
        var fight = Fight.Start(Catalog, Pregenerated.OfClass("fighter")!, [new EnemyGroup("goblin-minion", 1, CombatRange.Far)], new SeededRandomSource(1));
        var hero = fight.Player;
        var before = fight.StatsOf(hero);
        Assert.Same(before, fight.StatsOf(hero));

        hero.Conditions = hero.Conditions.With(Condition.Grappled);
        Assert.Contains(Condition.Grappled, fight.StatsOf(hero).Sheet.ActiveConditions);
        hero.HitPoints -= 1;
        Assert.Equal(before.Sheet.CurrentHitPoints - 1, fight.StatsOf(hero).Sheet.CurrentHitPoints);
        Assert.Contains(Condition.Grappled, fight.StatsOf(hero).Sheet.ActiveConditions);
    }
}
