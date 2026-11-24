using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Features;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Barbarian, Fighter, Monk and Rogue levels 6 to 10: the class table, the new features and the level-ups from 5.</summary>
public class Levels6To10Tests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet At(CharacterSheet sheet, int level) => Builds.AtLevel(sheet, level, Catalog);

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    /// <summary>Level-up 5 → 10 through the pending choices: every level reached is complete, and the cap is 10.</summary>
    [Theory]
    [InlineData("barbarian")]
    [InlineData("fighter")]
    public void LevelUp_From5To10_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = At(Pregenerated.OfClass(classId)!, 5);
        for (int level = 6; level <= 10; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = At(raised, level);
            Stats(sheet);
        }
        Assert.Equal(10, Advancement.LevelCap(Catalog.Classes[classId]));
        Assert.Equal(10, Advancement.Apply(sheet with { Experience = 300000 }, Catalog).Sheet.Level);
    }

    // ───────────── Barbarian ─────────────

    private static CharacterSheet Korga(int level) => At(BarbarianTests.Korga(), level);

    [Fact]
    public void Barbarian_RageTable_FollowsTheClassTable()
    {
        Assert.Equal(3, Stats(Korga(5)).Rage!.Maximum);
        var six = Stats(Korga(6));
        Assert.Equal((4, 2), (six.Rage!.Maximum, six.RageDamage));
        var nine = Stats(Korga(9));
        Assert.Equal((4, 3), (nine.Rage!.Maximum, nine.RageDamage));
    }

    [Fact]
    public void FeralInstinct_GivesAdvantageOnInitiative_AndInstinctivePounceMovesWhenRaging()
    {
        var fight = Start(Korga(7), "gnoll-warrior", CombatRange.Far, 20, 3, 1, 1);
        Assert.Contains("Instinct sauvage", Text(fight));
        int before = fight.Player.MovementLeft;
        fight.Rage();
        Assert.Equal(before + 20, fight.Player.MovementLeft); // Speed 40, half
        Assert.Contains("Bond instinctif", Text(fight));
    }

    [Fact]
    public void BrutalStrike_ForgoesAdvantage_AddsD10_AndHamstringsTheTarget()
    {
        var korga = Korga(9);
        Assert.NotNull(Stats(korga).BrutalStrikeSource);
        var fight = Start(korga, "gnoll-warrior", CombatRange.Melee, 20, 1, /* gnoll */ 15, /* attack */ 15, /* axe, Savage Attacker */ 1, 1, /* d10 */ 7);
        Assert.NotNull(fight.CanBrutalStrike("hamstring")); // needs Reckless Attack first
        fight.RecklessAttack();
        Assert.Null(fight.CanBrutalStrike("hamstring"));
        fight.UseAbility("brutal-strike", new AbilityUse(Option: "hamstring"));
        Assert.NotNull(fight.CanBrutalStrike("forceful"));
        fight.Attack("greataxe", "gnoll-warrior");
        var text = Text(fight);
        Assert.DoesNotContain("[Avantage : Témérité]", text);
        Assert.Contains("Coup brutal 1d10 [7]", text);
        Assert.Contains("Vitesse de", text);
        Assert.NotNull(fight.CanBrutalStrike("forceful")); // once per turn
    }

    [Fact]
    public void BrutalStrike_ParsesItsCommand_InBothLanguages()
    {
        var fight = Start(Korga(9), "gnoll-warrior", CombatRange.Melee, 20, 1);
        fight.RecklessAttack();
        Assert.True(FightCommands.Execute(fight, "coup brutal jarret"));
        Assert.NotNull(fight.CanBrutalStrike("forceful")); // already planned
    }

    [Fact]
    public void MindlessRage_EndsFrightened_AndRetaliationAnswersDamage()
    {
        var korga = Korga(10) with { ActiveConditions = [Condition.Frightened] };
        var fight = Start(korga, "gnoll-warrior", CombatRange.Melee, 20, 1, /* gnoll */ 15);
        Assert.True(fight.Player.Conditions.Has(Condition.Frightened));
        fight.Rage();
        Assert.False(fight.Player.Conditions.Has(Condition.Frightened));
        fight.Dodge();
        fight.EndTurn();
        Assert.Contains("(Représailles, Réaction)", Text(fight));
    }

    // ───────────── Fighter ─────────────

    private static CharacterSheet Thorin(int level) => At(Pregenerated.OfClass("fighter")!, level);

    [Fact]
    public void Fighter_Level6To10_Table_AndChampionFeatures()
    {
        Assert.Equal(3, Stats(Thorin(9)).SecondWind!.Maximum);
        var ten = Stats(Thorin(10));
        Assert.Equal(4, ten.SecondWind!.Maximum);
        Assert.Equal(1, ten.Indomitable!.Maximum);
        Assert.Equal(0, ten.Indomitable.ShortRestRecovery);
        Assert.NotNull(ten.TacticalMasterSource);
        Assert.NotNull(ten.HeroicWarriorSource);
        // Additional Fighting Style (Champion, level 7): a second style.
        Assert.Equal(2, ten.Feats.Count(f => f.StartsWith("fighting-style-", StringComparison.Ordinal)));
        Assert.Contains(CharacterEvaluator.Evaluate(Thorin(7) with { Choices = Thorin(7).Choices.Where(c => c.Key != "class.fighter.fightingStyle2").ToDictionary() }, Catalog).PendingChoices,
            c => c.ChoiceId == "class.fighter.fightingStyle2");
    }

    [Fact]
    public void HeroicWarrior_GivesHeroicInspiration_AtTheStartOfTheTurn()
    {
        var thorin = Thorin(10) with { HeroicInspiration = false };
        var fight = Start(thorin, "gnoll-warrior", CombatRange.Near, 20, 1);
        Assert.True(fight.ResultingSheet.HeroicInspiration);
        Assert.Contains("Héros du champ d’honneur", Text(fight));
    }

    [Fact]
    public void TacticalMaster_ReplacesTheMastery_ForOneAttack()
    {
        var fight = Start(Thorin(9), "gnoll-warrior", CombatRange.Melee, 20, 1, 15);
        Assert.Null(fight.CanTacticalMaster("sap"));
        Assert.True(FightCommands.Execute(fight, "botte tactique sape"));
        Assert.NotNull(fight.CanTacticalMaster("push"));
        fight.Attack("greatsword", "gnoll-warrior");
        Assert.Contains("Sape", Text(fight));
        Assert.Null(fight.CanTacticalMaster("push")); // spent: a new one can be planned
    }

    [Fact]
    public void Indomitable_RerollsAFailedSave_WithTheFighterLevel()
    {
        // The constrictor snake's Constrict (Strength save): Thorin fails, then rerolls once with +9.
        var fight = Start(Thorin(9), "constrictor-snake", CombatRange.Melee, 1, 1, 15, /* bite */ 1, /* save */ 1, /* reroll */ 20);
        fight.Dodge();
        fight.EndTurn();
        var text = Text(fight);
        Assert.Contains("Inflexible : relance", text);
        Assert.Equal(0, fight.Stats().RemainingUses(fight.Stats().Indomitable!));
    }
}
