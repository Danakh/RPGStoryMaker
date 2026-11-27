using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>
/// Bard and Warlock levels 16 to 20, the last slice of both classes: spell slots up to level 9 (Bard, reaching it at level 17
/// per the SRD table) and Superior Inspiration (level 18), the Warlock's level 9 Mystic Arcanum (level 17) and tenth Eldritch
/// Invocation (level 18); Epic Boon (level 19) and the capstones Words of Creation (Bard) and Eldritch Master (Warlock).
/// Nothing here changes a turn through a player choice (Superior Inspiration triggers automatically when Initiative is
/// rolled, like Persistent Rage Refresh; Mystic Arcanum, the Epic Boon and Words of Creation's always-prepared spells are
/// cast through the ordinary spell commands), so <c>CombatTactics</c> and the fight's buttons need no new wiring for this
/// slice: <see cref="AutomaticTurns_AtLevel20_Finish"/> only checks the automatic player still completes fights with the
/// final sheet.
/// </summary>
public class BardWarlock16To20Tests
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

    private static CharacterSheet Lirien(int level) => At(BardTests.Lirien(), level);
    private static CharacterSheet Morwen(int level) => At(WarlockTests.Morwen(), level);

    private static int Invocations(CharacterSheet sheet) => sheet.Choices.Count(c => c.Key.StartsWith("class.warlock.invocation", StringComparison.Ordinal) && !c.Key.Contains('/'));

    [Theory]
    [InlineData("bard")]
    [InlineData("warlock")]
    public void LevelUp_From15To20_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = classId == "bard" ? Lirien(15) : Morwen(15);
        for (int level = 16; level <= 20; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = At(raised, level);
            Stats(sheet);
        }
        Assert.Equal(20, Advancement.LevelCap(Catalog.Classes[classId]));
        Assert.Equal(20, Advancement.Apply(sheet with { Experience = 999_999_999 }, Catalog).Sheet.Level);
    }

    // ───────────── Bard ─────────────

    [Fact]
    public void Bard_Table_FollowsTheClassTable_ThroughLevel20()
    {
        Assert.Equal([4, 3, 3, 3, 2, 1, 1, 1], Stats(Lirien(16)).SpellSlots.Select(s => s.Maximum));
        // Level 17: a level 9 slot (the SRD table's own level, not 19).
        Assert.Equal([4, 3, 3, 3, 2, 1, 1, 1, 1], Stats(Lirien(17)).SpellSlots.Select(s => s.Maximum));
        Assert.Equal([4, 3, 3, 3, 3, 1, 1, 1, 1], Stats(Lirien(18)).SpellSlots.Select(s => s.Maximum));
        Assert.Equal([4, 3, 3, 3, 3, 2, 1, 1, 1], Stats(Lirien(19)).SpellSlots.Select(s => s.Maximum));
        var twenty = Stats(Lirien(20));
        Assert.Equal([4, 3, 3, 3, 3, 2, 2, 1, 1], twenty.SpellSlots.Select(s => s.Maximum));
        Assert.Equal("1d12", twenty.BardicInspirationDie);
        // 18 prepared (level 15) + 4 more (17, 18, 19, 20) + Words of Creation's 2 always prepared + the 2 of Magical Discoveries.
        Assert.Equal(26, twenty.Spells.Count(s => !s.Spell.IsCantrip));
        Assert.Equal(4, twenty.Spells.Count(s => s.Spell.IsCantrip && s.Spell.Lists.Contains("bard")));
    }

    [Fact]
    public void SuperiorInspiration_IsAbsentBeforeLevel18()
    {
        Assert.Null(Stats(Lirien(17)).SuperiorInspirationSource);
        Assert.NotNull(Stats(Lirien(18)).SuperiorInspirationSource);
    }

    [Fact]
    public void SuperiorInspiration_RegainsBardicInspirationUses_WhenInitiativeIsRolled()
    {
        var sheet = Lirien(18);
        var feature = Stats(sheet).BardicInspiration!;
        var spent = sheet.WithExpendedUse(feature.Id, feature.Maximum);
        Assert.Equal(0, Stats(spent).RemainingUses(Stats(spent).BardicInspiration!));

        var fight = Start(spent, "goblin-warrior", CombatRange.Near, 20, 1);
        Assert.Contains("Inspiration supérieure", Text(fight));
        var after = Stats(fight.ResultingSheet);
        Assert.Equal(2, after.RemainingUses(after.BardicInspiration!));
    }

    [Fact]
    public void SuperiorInspiration_DoesNothing_WhenAlreadyAtTwoOrMore()
    {
        // A fresh sheet starts with every use available: Superior Inspiration has nothing to regain.
        var fight = Start(Lirien(18), "goblin-warrior", CombatRange.Near, 20, 1);
        Assert.DoesNotContain("Inspiration supérieure", Text(fight));
    }

    [Fact]
    public void WordsOfCreation_IsAbsentBeforeLevel20_ThenAlwaysPrepared()
    {
        Assert.DoesNotContain(Stats(Lirien(19)).Spells, s => s.Spell.Id == "power-word-heal");
        var twenty = Stats(Lirien(20));
        Assert.Contains(twenty.Spells, s => s.Spell.Id == "power-word-heal" && s.Ability == Ability.Charisma);
        Assert.Contains(twenty.Spells, s => s.Spell.Id == "power-word-kill" && s.Ability == Ability.Charisma);
    }

    [Fact]
    public void WordsOfCreation_PowerWordKill_KillsAWeakEnemyOutright_FromARealSlot()
    {
        // Initiative (player, enemy): the ogre has 68 Hit Points (100 or fewer), so it dies outright, no save involved.
        var fight = Start(Lirien(20), "ogre", CombatRange.Near, 20, 1);
        fight.CastSpell("power-word-kill", "ogre");
        Assert.Contains("meurt sur-le-champ", Text(fight));
        Assert.True(fight.Enemies[0].Dead);
        Assert.True(fight.IsOver);
        Assert.Equal(0, Stats(fight.ResultingSheet).RemainingSlots(9));
    }

    [Fact]
    public void EpicBoon_Bard_ResolvesThroughBuilds_AsSpellRecall()
    {
        // The recommended build picks Boon of Spell Recall (requires the Spellcasting feature, which the Bard has).
        // Since the SRD fix the boon is passive (a 1d4 per level 1-4 slot spent, in Spellcasting.Cast): the feat itself is what the sheet carries.
        Assert.Contains("boon-of-spell-recall", Stats(Lirien(19)).Feats);
    }

    // ───────────── Warlock ─────────────

    [Fact]
    public void Warlock_PactSlots_GrowToFour_AtLevel17()
    {
        Assert.Equal([0, 0, 0, 0, 3], Stats(Morwen(16)).SpellSlots.Select(s => s.Maximum));
        Assert.Equal([0, 0, 0, 0, 4], Stats(Morwen(17)).SpellSlots.Select(s => s.Maximum));
        Assert.Equal([0, 0, 0, 0, 4], Stats(Morwen(20)).SpellSlots.Select(s => s.Maximum));
    }

    [Fact]
    public void Invocations_GrowTo10AtLevel18()
    {
        Assert.Equal(9, Invocations(Morwen(17)));
        Assert.Equal(10, Invocations(Morwen(18)));
        Assert.Equal(10, Invocations(Morwen(20)));
    }

    [Fact]
    public void MysticArcanum_IsAbsentBeforeLevel17_ThenAnotherLevel9SpellFreeCastOnce()
    {
        Assert.DoesNotContain(Stats(Morwen(16)).Spells, s => s.Spell.Id == "power-word-kill");
        var seventeen = Stats(Morwen(17));
        var known = seventeen.Spells.Single(s => s.Spell.Id == "power-word-kill");
        Assert.NotNull(known.FreeCastId);
        // Pact Magic slots never reach level 6 (let alone 9): the arcanum spell is cast only through its free use.
        Assert.Equal(5, seventeen.SpellSlots.Count);

        var fight = Start(Morwen(17), "ogre", CombatRange.Near, 20, 1);
        fight.CastSpell("power-word-kill", "ogre");
        Assert.Contains("sans emplacement (une fois par Repos long)", Text(fight));
        Assert.True(fight.Enemies[0].Dead);
    }

    [Fact]
    public void EpicBoon_Warlock_ResolvesThroughBuilds_AsBoonOfFate()
    {
        Assert.NotNull(Stats(Morwen(19)).BoonOfFate);
    }

    [Fact]
    public void EldritchMaster_IsPurelyNarrative_MagicalCunningWasNeverModeledMechanically()
    {
        var feature = Catalog.Classes["warlock"].Features.Single(f => f.Level == 20).Feature;
        Assert.Equal("eldritch-master", feature.Id);
        Assert.Empty(feature.Grants);
    }

    // ───────────── Automatic tactic ─────────────

    [Theory]
    [InlineData("bard")]
    [InlineData("warlock")]
    public void AutomaticTurns_AtLevel20_Finish(string classId)
    {
        var sheet = classId == "bard" ? Lirien(20) : Morwen(20);
        for (int seed = 1; seed <= 6; seed++)
        {
            var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("ogre", 2, CombatRange.Near)], new SeededRandomSource((ulong)seed));
            CombatTactics.AutoResolve(fight);
            Assert.True(fight.IsOver, Text(fight));
        }
    }
}
