using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>The battlefield without a map: three bands on a line whose origin is the player character.</summary>
public class LineFieldTests
{
    private readonly LineField _field = new();
    private readonly Combatant _hero = Someone(Fight.HeroId, CombatSide.Player);
    private readonly Combatant _pip = Someone("companion-pip", CombatSide.Player);
    private readonly Combatant _goblin = Someone("goblin", CombatSide.Enemy);
    private readonly Combatant _wolf = Someone("wolf", CombatSide.Enemy);

    public LineFieldTests()
    {
        _field.Place(_hero, CombatRange.Melee);
        _field.PlaceWith(_pip, _hero);
        _field.Place(_goblin, CombatRange.Near);
        _field.Place(_wolf, CombatRange.Far);
    }

    private static Combatant Someone(string id, CombatSide side) => new(id, LocalizedText.Invariant(id), side, null);

    [Fact]
    public void DistancesAreCounted_BetweenAnyTwoOfThem()
    {
        Assert.Equal((5, 30, 60, 30), (_field.Distance(_hero, _pip), _field.Distance(_hero, _goblin), _field.Distance(_pip, _wolf), _field.Distance(_goblin, _wolf)));
        Assert.Equal("proche (9 m)", _field.Describe(_hero, _goblin).French);
        Assert.Equal("in melee", _field.Describe(_pip, _hero).English);
        // The same group: at the same distance from who aims.
        Assert.False(_field.Together(_hero, _goblin, _wolf));
        Assert.True(_field.Together(_goblin, _hero, _wolf));
    }

    [Fact]
    public void ThePlayerCharactersSteps_BringTheOneTheyGoToward_AndTheOthersStay()
    {
        Assert.Equal([new FieldStep(30, 30), new FieldStep(25, 5)], _field.Toward(_hero, _wolf));
        _field.StepToward(_hero, _wolf);
        Assert.Equal((30, 30), (_field.Distance(_hero, _wolf), _field.Distance(_hero, _goblin)));
        _field.StepToward(_hero, _wolf);
        Assert.Equal((5, 30), (_field.Distance(_hero, _wolf), _field.Distance(_hero, _goblin)));
        Assert.Empty(_field.Toward(_hero, _wolf));
    }

    [Fact]
    public void AnyoneElse_WalksAlongTheLine_LeavingThoseInMelee()
    {
        _field.StepToward(_pip, _goblin);
        Assert.Equal((5, 30, 30), (_field.Distance(_pip, _goblin), _field.Distance(_pip, _hero), _field.Distance(_pip, _wolf)));
        // Coming back, Pip leaves the goblin, not the wolf who is a band away.
        Assert.Equal([_goblin], _field.LeftBehind(_pip, _hero, [_goblin, _wolf]));
        _field.StepToward(_pip, _hero);
        Assert.Equal(5, _field.Distance(_pip, _hero));
        // A step toward someone in melee goes nowhere.
        _field.StepToward(_pip, _hero);
        Assert.Equal(5, _field.Distance(_pip, _hero));
    }

    [Fact]
    public void GoingAway_IsUpTheLine_UpToItsEnd()
    {
        Assert.Equal(new FieldStep(30, 60), _field.Away(_goblin, [_hero]));
        _field.StepAway(_goblin, [_hero]);
        Assert.Equal(60, _field.Distance(_hero, _goblin));
        Assert.Null(_field.Away(_goblin, [_hero]));

        // From a companion gone ahead: farther from them too.
        _field.Place(_goblin, CombatRange.Near);
        _field.PlaceWith(_pip, _goblin);
        Assert.Equal(new FieldStep(30, 30), _field.Away(_goblin, [_pip]));
    }

    [Fact]
    public void ThePlayerCharacterGoesAway_AsFarAsTheLongestStretch()
    {
        _field.PlaceWith(_wolf, _hero);
        Assert.Equal(new FieldStep(25, 30), _field.Away(_hero, [_wolf]));
        Assert.Equal(new FieldStep(30, 30), _field.Away(_hero, [_wolf, _goblin]));
        _field.StepAway(_hero, [_wolf, _goblin]);
        Assert.Equal((30, 60, 5), (_field.Distance(_hero, _wolf), _field.Distance(_hero, _goblin), _field.Distance(_hero, _pip)));
        // Everyone far: there is nowhere to go on the battlefield.
        _field.StepAway(_hero, [_wolf, _goblin]);
        Assert.Null(_field.Away(_hero, [_wolf, _goblin]));
        Assert.Null(_field.Away(_hero, []));
    }

    [Fact]
    public void APush_TakesOutOfReach_OnTheSideWhereItStands()
    {
        _field.PlaceWith(_wolf, _hero);
        _field.Push(_hero, _wolf);
        Assert.Equal(30, _field.Distance(_hero, _wolf));
        // By a companion gone ahead: beyond them, away from the party.
        _field.PlaceWith(_pip, _goblin);
        _field.Push(_pip, _goblin);
        Assert.Equal((30, 60), (_field.Distance(_pip, _goblin), _field.Distance(_hero, _goblin)));
        // At the end of the line there is nowhere to go: it stays in melee.
        _field.PlaceWith(_pip, _goblin);
        _field.Push(_pip, _goblin);
        Assert.Equal((5, 60), (_field.Distance(_pip, _goblin), _field.Distance(_hero, _goblin)));
    }

    [Fact]
    public void WhoWasNeverPlaced_StandsNowhere() =>
        Assert.Contains("ghost", Assert.Throws<InvalidOperationException>(() => _field.Distance(_hero, Someone("ghost", CombatSide.Enemy))).Message);
}
