using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Features;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Cleric (Life Domain) levels 11 to 15.</summary>
public class ClericDruid11To15Tests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Cleric(int level, params (string Choice, string Option)[] overrides) => With(Builds.AtLevel(Pregenerated.OfClass("cleric")!, level, Catalog), overrides);

    private static CharacterSheet With(CharacterSheet sheet, (string Choice, string Option)[] overrides)
    {
        foreach (var (choice, option) in overrides)
            sheet = sheet.WithChoice(choice, [option]);
        return CharacterCreation.WithFullHitPoints(sheet, Catalog);
    }

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, IReadOnlyList<FightCompanion>? companions = null) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ThenTen(20, 1), companions: companions);

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Theory]
    [InlineData("cleric")]
    public void LevelUp_From10To15_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = Cleric(10);
        for (int level = 11; level <= 15; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = Builds.AtLevel(raised, level, Catalog);
            Stats(sheet);
        }
        Assert.Equal(15, Advancement.LevelCap(Catalog.Classes[classId]));
        Assert.Equal(15, Advancement.Apply(sheet with { Experience = 300000 }, Catalog).Sheet.Level);
    }

    [Fact]
    public void Cleric_Table_FollowsTheClassTable_AtLevels11To15()
    {
        int Prepared(CharacterStats s) => s.Spells.Count(x => !x.Spell.IsCantrip && x.Source.English != "Life Domain");
        var eleven = Stats(Cleric(11));
        Assert.Equal([4, 3, 3, 3, 2, 1], eleven.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(Prepared(Stats(Cleric(10))) + 1, Prepared(eleven));
        var thirteen = Stats(Cleric(13));
        Assert.Equal([4, 3, 3, 3, 2, 1, 1], thirteen.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(Prepared(eleven) + 1, Prepared(thirteen)); // level 12 (Ability Score Improvement) adds no spell
        var fifteen = Stats(Cleric(15));
        Assert.Equal([4, 3, 3, 3, 2, 1, 1, 1], fifteen.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(Prepared(thirteen) + 1, Prepared(fifteen)); // level 14 (Improved Blessed Strikes) adds no spell
        Assert.NotNull(fifteen.ImprovedBlessedStrikesSource);
    }

    [Fact]
    public void Cleric_CastsALevel6AndALevel7Spell_FromRealSlots()
    {
        var level13 = Cleric(13);
        var stats = Stats(level13);
        Assert.Contains(stats.Spells, s => s.Spell.Id == "blade-barrier");
        Assert.Contains(stats.Spells, s => s.Spell.Id == "fire-storm");

        var six = Start(level13, "zombie", CombatRange.Melee);
        six.CastSpell("blade-barrier", six.Enemies[0].Id);
        Assert.Equal(0, six.Stats().RemainingSlots(6));

        var seven = Start(level13, "zombie", CombatRange.Melee);
        seven.CastSpell("fire-storm", seven.Enemies[0].Id);
        Assert.Equal(0, seven.Stats().RemainingSlots(7));
        Assert.True(seven.Enemies[0].HitPoints < seven.Enemies[0].MaxHitPoints);
    }

    [Fact]
    public void DivineSpark_RollsThreeDice_FromLevel13()
    {
        var fight = Start(Cleric(13), "zombie", CombatRange.Near);
        fight.DivineSpark(fight.Enemies[0].Id);
        Assert.Contains("3d8", Text(fight));
    }

    [Fact]
    public void ImprovedBlessedStrikes_DoublesDivineStrikeDice_AndGivesTemporaryHitPoints()
    {
        var strikeSheet = Cleric(14, ("class.cleric.blessedStrikes", "divine-strike"));
        Assert.NotNull(Stats(strikeSheet).ImprovedBlessedStrikesSource);
        var strike = Start(strikeSheet, "zombie", CombatRange.Melee);
        strike.Attack(strike.AttacksOf(strike.Player).First(o => o.ItemId is not null).Id, strike.Enemies[0].Id);
        Assert.Contains("Impact divin", Text(strike));
        Assert.Contains("2d8", Text(strike));

        var potentSheet = Cleric(14, ("class.cleric.blessedStrikes", "potent-spellcasting"));
        var fight = Start(potentSheet, "ogre", CombatRange.Near);
        fight.CastSpell("sacred-flame", fight.Enemies[0].Id);
        Assert.Contains("points de vie temporaires", Text(fight));
        int wisdom = Stats(potentSheet).AbilityModifier(Ability.Wisdom);
        Assert.Equal(2 * wisdom, fight.Player.TemporaryHitPoints);
    }
}
