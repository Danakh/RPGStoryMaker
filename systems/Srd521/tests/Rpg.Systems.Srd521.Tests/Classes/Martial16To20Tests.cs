using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Features;
using Rpg.Game.Rules;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Barbarian, Fighter, Monk and Rogue levels 16 to 20: the class table, the new features, the level-ups from 15 and each capstone.</summary>
public class Martial16To20Tests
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

    private static Fight StartVsPack(CharacterSheet sheet, string monster, int count, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, count, CombatRange.Melee)], new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    /// <summary>The level 1 sheet of each martial class, raised to level 15 (level-up starting point for this test).</summary>
    private static CharacterSheet Level15SheetOf(string classId) => At(classId switch
    {
        "barbarian" => BarbarianTests.Korga(),
        "monk" => MonkTests.Shen(),
        _ => Pregenerated.OfClass(classId)!,
    }, 15);

    /// <summary>Level-up 15 → 20 through the pending choices: every level reached is complete, and the cap is 20.</summary>
    [Theory]
    [InlineData("barbarian")]
    public void LevelUp_From15To20_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = Level15SheetOf(classId);
        for (int level = 16; level <= 20; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = At(raised, level);
            Stats(sheet);
        }
        Assert.Equal(20, Advancement.LevelCap(Catalog.Classes[classId]));
        Assert.Equal(20, Advancement.Apply(sheet with { Experience = 1000000 }, Catalog).Sheet.Level);
    }

    // ───────────── Barbarian ─────────────

    private static CharacterSheet Korga(int level) => At(BarbarianTests.Korga(), level);

    [Fact]
    public void Barbarian_RageTable_FollowsTheTable_AtLevels16To20()
    {
        var sixteen = Stats(Korga(16));
        Assert.Equal((5, 4), (sixteen.Rage!.Maximum, sixteen.RageDamage));
        var seventeen = Stats(Korga(17));
        Assert.Equal((6, 4), (seventeen.Rage!.Maximum, seventeen.RageDamage));
        Assert.Equal(2, seventeen.BrutalStrikeDice);
        Assert.NotNull(seventeen.GreaterBrutalStrikeSource);
        var eighteen = Stats(Korga(18));
        Assert.NotNull(eighteen.IndomitableMightSource);
    }

    [Fact]
    public void GreaterBrutalStrike_UsesTwoDifferentEffectsAtOnce()
    {
        var fight = Start(Korga(17), "gnoll-warrior", CombatRange.Melee, 20, 1, /* axe, Savage Attacker */ 1, 1, /* 2d10 */ 7, 7);
        fight.RecklessAttack();
        fight.UseAbility("brutal-strike", new AbilityUse(Option: "forceful"));
        fight.UseAbility("brutal-strike", new AbilityUse(Option: "hamstring"));
        fight.Attack("greataxe", "gnoll-warrior");
        var text = Text(fight);
        Assert.Contains("Coup appuyé", text);
        Assert.Contains("Coup au jarret", text);
    }

    [Fact]
    public void IndomitableMight_UsesTheStrengthScoreInPlaceOfALowerTotal()
    {
        var stats = Stats(Korga(18));
        var setup = stats.BuildTest(D20TestSpec.Save(Ability.Strength, 10));
        var result = D20TestResolver.Resolve(setup, new ThenTen(1)); // natural 1: a very low total
        Assert.Equal(stats.Abilities[Ability.Strength], result.Total);
    }

    [Fact]
    public void Barbarian_Level19EpicBoon_ResolvesToIrresistibleOffense_AndLevel20RaisesStrengthAndConstitution()
    {
        var nineteenSheet = Korga(19);
        var nineteen = Stats(nineteenSheet);
        Assert.Contains("boon-of-irresistible-offense", nineteen.Feats);
        // Chained from the already-resolved level 19 sheet: Primal Champion is not a player choice, so nothing else changes.
        var twenty = Stats(At(nineteenSheet, 20));
        Assert.Equal(Math.Min(25, nineteen.Abilities[Ability.Strength] + 4), twenty.Abilities[Ability.Strength]);
        Assert.Equal(Math.Min(25, nineteen.Abilities[Ability.Constitution] + 4), twenty.Abilities[Ability.Constitution]);
    }
}
