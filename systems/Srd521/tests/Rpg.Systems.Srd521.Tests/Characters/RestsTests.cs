using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;

namespace Rpg.Systems.Srd521.Tests.Characters;

public class RestsTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterStats Stats(CharacterSheet sheet) => CharacterEvaluator.Evaluate(sheet, Catalog).Stats!;

    /// <summary>Thorin (Dwarf Fighter, 13 HP, CON +2, 1 Hit Point Die d10) after a hard fight: 3 HP, both Second Winds used.</summary>
    private static CharacterSheet Wounded() => FightTests.Thorin().WithExpendedUse(CharacterStats.SecondWindId, 2) with { CurrentHitPoints = 3 };

    [Fact]
    public void ShortRest_SpendsHitPointDice_AndRegainsOneSecondWind()
    {
        var result = Rests.ShortRest(Stats(Wounded()), new ScriptedRandomSource([4]));

        Assert.Equal(9, result.Sheet.CurrentHitPoints); // 3 + 1d10 [4] + 2
        Assert.Equal(1, result.Sheet.ExpendedHitDice);
        Assert.Equal(1, result.Sheet.ExpendedUses[CharacterStats.SecondWindId]);
        Assert.Equal(
            "Dé de vie : 1d10 [4] +2 → +6 PV (9/13).\nDés de vie restants : 0/1.\nSecond souffle : 1/2 utilisation(s).",
            result.Text.French);
        Assert.Equal(
            "Hit Point Die: 1d10 [4] +2 → +6 HP (9/13).\nHit Point Dice left: 0/1.\nSecond Wind: 1/2 use(s).",
            result.Text.English);

        // No die left: nothing healed, but another Short Rest still regains a Second Wind use.
        var again = Rests.ShortRest(Stats(result.Sheet), new ScriptedRandomSource([]));
        Assert.Equal(9, again.Sheet.CurrentHitPoints);
        Assert.Equal(0, again.Sheet.ExpendedUses[CharacterStats.SecondWindId]);
        Assert.Contains("Aucun dé de vie dépensé (0/1 restants, PV 9/13).", again.Text.French);
    }

    [Fact]
    public void ShortRest_HealingIsCappedAtMaximum_AndNoDieIsSpentAtFullHitPoints()
    {
        var nearlyFull = Rests.ShortRest(Stats(FightTests.Thorin() with { CurrentHitPoints = 12 }), new ScriptedRandomSource([10]));
        Assert.Equal(13, nearlyFull.Sheet.CurrentHitPoints);
        Assert.Contains("+1 PV (13/13)", nearlyFull.Text.French);

        var full = Rests.ShortRest(Stats(FightTests.Thorin()), new ScriptedRandomSource([]));
        Assert.Equal(0, full.Sheet.ExpendedHitDice);

        var limited = Rests.ShortRest(Stats(Wounded()), new ScriptedRandomSource([]), maxHitDice: 0);
        Assert.Equal(3, limited.Sheet.CurrentHitPoints);
    }

    [Fact]
    public void ShortRest_NeedsAtLeastOneHitPoint()
    {
        var down = Wounded() with { CurrentHitPoints = 0 };

        Assert.NotNull(Rests.CannotRest(down, RestKind.Short));
        Assert.Null(Rests.CannotRest(down, RestKind.Long));
        Assert.Throws<LocalizedException>(() => Rests.ShortRest(Stats(down), new ScriptedRandomSource([5])));
    }

    [Fact]
    public void LongRest_RestoresEverything_ReducesExhaustion_AndWakesAStableCharacter()
    {
        var down = Wounded() with
        {
            CurrentHitPoints = 0,
            TemporaryHitPoints = 4,
            ExpendedHitDice = 1,
            ActiveConditions = [Condition.Poisoned, Condition.Prone, Condition.Unconscious],
            ExhaustionLevel = 2,
        };

        var result = Rests.LongRest(Stats(down));

        Assert.Equal(13, result.Sheet.CurrentHitPoints);
        Assert.Equal(0, result.Sheet.TemporaryHitPoints);
        Assert.Equal(0, result.Sheet.ExpendedHitDice);
        Assert.Empty(result.Sheet.ExpendedUses);
        Assert.Equal([Condition.Poisoned], result.Sheet.ActiveConditions);
        Assert.Equal(1, result.Sheet.ExhaustionLevel);
        Assert.Equal(
            "Thorin reprend connaissance (Stabilisé, 1 PV après 1d4 heures).\nPoints de vie : 13/13 (+13).\nDés de vie : 1/1.\nÉpuisement : 2 → 1.\nSecond souffle : 2/2 utilisation(s).",
            result.Text.French);
        Assert.Contains("Exhaustion: 2 → 1.", result.Text.English);
    }

    [Fact]
    public void RestAction_ShortRestRollsHitDiceAfterConfirmation_LongRestAppliesAtOnce()
    {
        var character = (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(Wounded());
        var shortRest = GmAction.Create(Srd521GameRules.Rest, new { kind = "court" });

        var required = Assert.IsType<GmRollRequired>(character.Apply(shortRest));
        Assert.Equal("Repos court : dés de vie (d10, 1 restant(s), PV 3/13)", required.Description.French);
        var resolution = character.Roll(shortRest, new ScriptedRandomSource([7]));
        Assert.Null(resolution.Success);
        Assert.StartsWith("Repos court terminé.\nDé de vie : 1d10 [7] +2 → +9 PV (12/13).", resolution.GmReport.French);
        Assert.Equal(12, character.Sheet.CurrentHitPoints);

        // No die left: the Short Rest only recharges features, without a roll.
        var noDice = Assert.IsType<GmActionApplied>(character.Apply(shortRest));
        Assert.Contains("Second souffle : 2/2", noDice.Note.French);

        var longRest = Assert.IsType<GmActionApplied>(character.Apply(GmAction.Create(Srd521GameRules.Rest, new { kind = "long" })));
        Assert.StartsWith("Long Rest finished.", longRest.Note.English);
        Assert.Equal(13, character.Sheet.CurrentHitPoints);
        Assert.Equal(0, character.Sheet.ExpendedHitDice);
        Assert.Contains("Dés de vie : 1/1 (d10), Second souffle 2/2.", character.Describe().French);
    }

    [Fact]
    public void RestAction_IsValidated()
    {
        var character = Srd521GameRules.Instance.CreateCharacter(Wounded() with { CurrentHitPoints = 0 });

        Assert.NotNull(character.Validate(GmAction.Create(Srd521GameRules.Rest, new { kind = "sieste" })));
        Assert.Contains("Repos court", character.Validate(GmAction.Create(Srd521GameRules.Rest, new { kind = "short" }))!.French);
        Assert.Null(character.Validate(GmAction.Create(Srd521GameRules.Rest, new { kind = "long" })));
        Assert.Equal(["court", "long"], Srd521GameRules.Instance.Actions(Language.French).Single(a => a.Type == Srd521GameRules.Rest)
            .Parameters.Single().Schema["enum"]!.AsArray().Select(v => v!.GetValue<string>()));
    }
}
