using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// The mummy's Rotting Fist: its curse keeps the character from regaining Hit Points, keeps the reduced maximum through a
/// Long Rest and lowers it every 24 hours, until Remove Curse or the GM's end_condition; dropping to 0 Hit Points from it kills.
/// </summary>
public class MummyRotTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static CharacterSheet Cursed(CharacterSheet sheet) => Curses.Lay(sheet, MonsterCurse.MummyRot);

    private static int Full => CharacterEvaluator.Evaluate(FightTests.Thorin(), Catalog).Stats!.MaxHitPoints;

    [Fact]
    public void TheRottingFist_IsData()
    {
        var mummy = Catalog.Monsters["mummy"];
        Assert.Equal(MonsterCurse.MummyRot, mummy.Attacks.Single(a => a.Id == "rotting-fist").Curse);
        Assert.DoesNotContain(mummy.Traits, t => t is TextTrait);
    }

    [Fact]
    public void ARottingFistThatHits_CursesTheCharacter()
    {
        // The mummy (20) acts before Thorin (1): a first Rotting Fist hits [19], 1d10 [5] + 3 and 3d6 [1, 1, 1] Necrotic; the
        // second misses [1]; Thorin resists Dreadful Glare [20].
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("mummy", 1, CombatRange.Melee)],
            new ScriptedRandomSource(1, 20, 19, 5, 1, 1, 1, 1, 20));
        Assert.Equal([Curses.MummyRot], Curses.Of(fight.ResultingSheet));
        Assert.Contains("Thorin est maudit (Poing putréfié)", Text(fight));
        Assert.Equal(Full - 11, fight.Player.HitPoints);
    }

    [Fact]
    public void ACharacterDroppedToZeroByARottingFist_DiesAndTurnsToDust()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin() with { CurrentHitPoints = 1 }, [new EnemyGroup("mummy", 1, CombatRange.Melee)],
            new ScriptedRandomSource(1, 20, 19, 5, 1, 1, 1, 1, 20));
        Assert.True(fight.Player.Dead, Text(fight));
        Assert.Contains("Poing putréfié : meurt, réduit en poussière", Text(fight));
        Assert.Equal(CombatOutcome.Defeat, fight.Outcome);
    }

    [Fact]
    public void ACursedCharacter_RegainsNoHitPoints_AndKeepsTheReducedMaximumOnALongRest()
    {
        var sheet = Cursed(FightTests.Thorin() with { CurrentHitPoints = 5, HitPointMaximumReduction = 4 });
        var stats = CharacterEvaluator.Evaluate(sheet, Catalog).Stats!;

        var shortRest = Rests.ShortRest(stats, new ScriptedRandomSource());
        Assert.Equal(5, shortRest.Sheet.CurrentHitPoints);
        Assert.Equal(0, shortRest.Sheet.ExpendedHitDice);
        Assert.Contains("Thorin ne peut pas récupérer de points de vie", shortRest.Text.French);

        var longRest = Rests.LongRest(stats).Sheet;
        Assert.Equal(5, longRest.CurrentHitPoints);
        Assert.Equal(4, longRest.HitPointMaximumReduction);
        Assert.Equal([Curses.MummyRot], Curses.Of(longRest));

        var thorin = Character(sheet);
        var heal = GmAction.Create(Srd521GameRules.Heal, new { hit_points = "2d8+3", reason = "prêtre du temple" });
        Assert.Contains("maudit", thorin.Validate(heal)!.French);
    }

    [Fact]
    public void TheCurse_LowersTheMaximumEvery24Hours_UntilTheCharacterDies()
    {
        var thorin = Character(Cursed(FightTests.Thorin()));
        Assert.DoesNotContain("Thorin — malédiction", thorin.Group.TimePasses(23 * 60).French);
        var day = thorin.Group.TimePasses(60).French;
        Assert.Contains($"Thorin — malédiction du Poing putréfié : maximum de points de vie {Full} → {Full - 10}.", day);
        Assert.Equal(10, thorin.Sheet.HitPointMaximumReduction);
        Assert.Equal(Full - 10, thorin.Sheet.CurrentHitPoints);
        Assert.Contains("malédiction du Poing putréfié (ne récupère aucun PV", thorin.Describe().French);

        thorin.Group.TimePasses(10 * 24 * 60);
        Assert.True(thorin.Sheet.Dead);
    }

    [Fact]
    public void EndCondition_LiftsTheCurse()
    {
        var thorin = Character(Cursed(FightTests.Thorin() with { CurrentHitPoints = 5 }));
        var end = GmAction.Create(Srd521GameRules.EndCondition, new { condition = "malédiction", reason = "Délivrance des malédictions du prêtre" });
        Assert.Null(thorin.Validate(end));
        Assert.IsType<GmActionApplied>(thorin.Apply(end));
        Assert.Empty(Curses.Of(thorin.Sheet));
        Assert.Contains("aucune malédiction", thorin.Validate(end)!.French);

        var stats = CharacterEvaluator.Evaluate(thorin.Sheet, Catalog).Stats!;
        Assert.Equal(stats.MaxHitPoints, Rests.LongRest(stats).Sheet.CurrentHitPoints);
    }

    [Fact]
    public void RemoveCurse_IsASpecialSpellOnAPartyMember()
    {
        Assert.True(Fight.TargetsAlly(Catalog.Spells["remove-curse"]));
        Assert.Equal("remove-curse", Assert.IsType<SpellSpecialEffect>(Catalog.Spells["remove-curse"].Effect).Id);
    }
}
