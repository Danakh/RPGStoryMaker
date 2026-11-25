using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Bard and Warlock levels 6 to 10: slots up to level 5, Magical Discoveries and Secrets, Countercharm, Contact Patron, Dark One's Own Luck, invocations.</summary>
public class BardWarlock6To10Tests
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

    private sealed class LowDice : IRandomSource
    {
        public int NextInt(int minInclusive, int maxInclusive) => minInclusive;
    }

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static CharacterSheet Lirien(int level) => At(BardTests.Lirien(), level);
    private static CharacterSheet Morwen(int level) => At(WarlockTests.Morwen(), level);

    [Theory]
    [InlineData("bard")]
    [InlineData("warlock")]
    public void LevelUp_From5To10_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = classId == "bard" ? Lirien(5) : Morwen(5);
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

    // ───────────── Bard ─────────────

    [Fact]
    public void Bard_Table_FollowsTheClassTable()
    {
        Assert.Equal([4, 3, 3], Stats(Lirien(6)).SpellSlots.Select(s => s.Maximum));
        Assert.Equal([4, 3, 3, 1], Stats(Lirien(7)).SpellSlots.Select(s => s.Maximum));
        var ten = Stats(Lirien(10));
        Assert.Equal([4, 3, 3, 3, 2], ten.SpellSlots.Select(s => s.Maximum));
        Assert.Equal("1d10", ten.BardicInspirationDie);
        Assert.Equal("1d8", Stats(Lirien(9)).BardicInspirationDie);
        // 15 prepared spells + the two of Magical Discoveries; four cantrips of the Bard list.
        Assert.Equal(17, ten.Spells.Count(s => !s.Spell.IsCantrip));
        Assert.Equal(4, ten.Spells.Count(s => s.Spell.IsCantrip && s.Spell.Lists.Contains("bard")));
    }

    [Fact]
    public void MagicalDiscoveries_AndMagicalSecrets_TakeSpellsFromOtherLists()
    {
        var six = Stats(Lirien(6));
        Assert.Contains(six.Spells, s => s.Spell.Id == "fireball" && s.Ability == Ability.Charisma);
        Assert.DoesNotContain("fireball", Catalog.Spells.Values.Where(s => s.Lists.Contains("bard")).Select(s => s.Id));
        var ten = Stats(Lirien(10));
        Assert.Contains(ten.Spells, s => s.Spell.Id == "cone-of-cold" && s.Ability == Ability.Charisma);
        Assert.DoesNotContain("cone-of-cold", Catalog.Spells.Values.Where(s => s.Lists.Contains("bard")).Select(s => s.Id));
        // At level 9 the choice is still limited to the Bard list.
        var nine = At(BardTests.Lirien(), 9);
        var evaluation = CharacterEvaluator.Evaluate(nine.WithChoice("class.bard.prepared9", ["cone-of-cold", "hold-monster"]), Catalog);
        Assert.NotEmpty(evaluation.Errors);
    }

    [Fact]
    public void Bard_Level9_GainsExpertiseInTwoMoreSkills()
    {
        var stats = Stats(Lirien(9));
        Assert.Contains(Skill.Arcana, stats.Expertise);
        Assert.Contains(Skill.Insight, stats.Expertise);
    }

    [Fact]
    public void Bard_CastsLevel4AndLevel5Spells_FromRealSlots()
    {
        var seven = Start(Lirien(7), "gnoll-warrior", CombatRange.Near, 20, 1);
        seven.CastSpell("confusion", "gnoll-warrior");
        Assert.Contains("emplacement du niveau 4", Text(seven));
        Assert.Equal(0, Stats(seven.ResultingSheet).RemainingSlots(4));

        var ten = Start(Lirien(10), "gnoll-warrior", CombatRange.Near, 20, 1);
        ten.CastSpell("hold-monster", "gnoll-warrior");
        Assert.Contains("emplacement du niveau 5", Text(ten));
        Assert.Equal(1, Stats(ten.ResultingSheet).RemainingSlots(5));
    }

    [Fact]
    public void Countercharm_RerollsAFailedSaveAgainstFrightened_WithAdvantage()
    {
        // The save fails (10 + Wisdom 1 < 13); the Reaction rerolls it with Advantage.
        var fight = Fight.Start(Catalog, Lirien(7), [new EnemyGroup("sea-hag", 1, CombatRange.Near)], new LowDice());
        for (int i = 0; i < 8 && !Text(fight).Contains("Contre-charme", StringComparison.Ordinal) && !fight.IsOver; i++)
            fight.EndTurn();
        Assert.True(Text(fight).Contains("Contre-charme", StringComparison.Ordinal), Text(fight));
    }

    [Fact]
    public void Countercharm_IsAbsentBeforeLevel7()
    {
        Assert.Null(Stats(Lirien(6)).CountercharmSource);
        Assert.NotNull(Stats(Lirien(7)).CountercharmSource);
    }

    // ───────────── Warlock ─────────────

    [Fact]
    public void Warlock_PactSlots_FollowTheClassTable()
    {
        Assert.Equal([0, 0, 2], Stats(Morwen(6)).SpellSlots.Select(s => s.Maximum));
        Assert.Equal([0, 0, 0, 2], Stats(Morwen(7)).SpellSlots.Select(s => s.Maximum));
        Assert.Equal([0, 0, 0, 2], Stats(Morwen(8)).SpellSlots.Select(s => s.Maximum));
        var nine = Stats(Morwen(9));
        Assert.Equal([0, 0, 0, 0, 2], nine.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(2, nine.SpellSlots[4].ShortRestRecovery);
        Assert.Equal(4, Stats(Morwen(10)).Spells.Count(s => s.Spell.IsCantrip && (s.Spell.Lists.Contains("warlock"))));
    }

    [Fact]
    public void Warlock_CastsLevel4AndLevel5Spells_FromPactSlots()
    {
        var seven = Start(Morwen(7), "gnoll-warrior", CombatRange.Near, 20, 1);
        seven.CastSpell("banishment", "gnoll-warrior");
        Assert.Contains("emplacement du niveau 4", Text(seven));
        Assert.Equal(1, Stats(seven.ResultingSheet).RemainingSlots(4));

        var nine = Start(Morwen(9), "gnoll-warrior", CombatRange.Near, 20, 1);
        nine.CastSpell("hold-monster", "gnoll-warrior");
        Assert.Contains("emplacement du niveau 5", Text(nine));
        Assert.Equal(1, Stats(nine.ResultingSheet).RemainingSlots(5));
    }

    [Fact]
    public void FiendSpells_OfLevels7And9_AreAlwaysPrepared()
    {
        var six = Stats(Morwen(6));
        Assert.DoesNotContain(six.Spells, s => s.Spell.Id == "wall-of-fire");
        var seven = Stats(Morwen(7));
        Assert.Contains(seven.Spells, s => s.Spell.Id == "fire-shield");
        Assert.Contains(seven.Spells, s => s.Spell.Id == "wall-of-fire");
        var nine = Stats(Morwen(9));
        Assert.Contains(nine.Spells, s => s.Spell.Id == "geas");
        Assert.Contains(nine.Spells, s => s.Spell.Id == "insect-plague");
    }

    [Fact]
    public void Invocations_GrowTo6At7And7At9_WithNewOnes()
    {
        Assert.Equal(5, Invocations(Morwen(6)));
        Assert.Equal(6, Invocations(Morwen(7)));
        Assert.Equal(7, Invocations(Morwen(9)));
        var nine = Stats(Morwen(9));
        Assert.Contains(nine.Spells, s => s.Spell.Id == "arcane-eye" && s.AtWill);
        // Whispers of the Grave needs level 7.
        var six = Morwen(6).WithChoice("class.warlock.invocation5", ["whispers-of-the-grave"]);
        Assert.NotEmpty(CharacterEvaluator.Evaluate(six, Catalog).Errors);
        var seven = Morwen(7).WithChoice("class.warlock.invocation7", ["whispers-of-the-grave"]);
        Assert.Contains(Stats(seven).Spells, s => s.Spell.Id == "speak-with-dead" && s.AtWill);
    }

    private static int Invocations(CharacterSheet sheet) => sheet.Choices.Count(c => c.Key.StartsWith("class.warlock.invocation", StringComparison.Ordinal) && !c.Key.Contains('/'));

    [Fact]
    public void ContactPatron_CastsContactOtherPlaneOncePerLongRest_WithoutASlot()
    {
        Assert.DoesNotContain(Stats(Morwen(8)).Spells, s => s.Spell.Id == "contact-other-plane");
        var stats = Stats(Morwen(9));
        var known = stats.Spells.Single(s => s.Spell.Id == "contact-other-plane");
        Assert.NotNull(known.FreeCastId);
    }

    [Fact]
    public void DarkOnesOwnLuck_AddsD10_ToAFailedSave_UsesCharismaModifier()
    {
        Assert.Null(Stats(Morwen(5)).DarkOnesOwnLuck);
        var stats = Stats(Morwen(6));
        Assert.Equal(Math.Max(1, stats.AbilityModifier(Ability.Charisma)), stats.DarkOnesOwnLuck!.Maximum);
        // A save that fails by a few points is turned by the d10.
        var fight = Fight.Start(Catalog, Morwen(6), [new EnemyGroup("sea-hag", 1, CombatRange.Near)], new LowDice());
        for (int i = 0; i < 8 && !Text(fight).Contains("Chance du ténébreux", StringComparison.Ordinal) && !fight.IsOver; i++)
            fight.EndTurn();
        Assert.Contains("Chance du ténébreux", Text(fight));
    }

    [Fact]
    public void FiendishResilience_GivesResistanceToTheChosenType()
    {
        var ten = Morwen(10);
        Assert.Equal(["fire"], ten.Choices["class.warlock.fiendishResilience"]);
        Assert.Contains(DamageType.Fire, Stats(ten).Resistances);
        var cold = ten.WithChoice("class.warlock.fiendishResilience", ["cold"]);
        Assert.Contains(DamageType.Cold, Stats(cold).Resistances);
        Assert.DoesNotContain(DamageType.Fire, Stats(cold).Resistances);
    }

    [Fact]
    public void Lifedrinker_AddsNecroticDamage_OncePerTurn_WithThePactWeapon()
    {
        var sheet = Morwen(9);
        var choices = sheet.Choices.Where(c => !c.Key.StartsWith("class.warlock.invocation1", StringComparison.Ordinal)
            && !c.Key.StartsWith("class.warlock.invocation9", StringComparison.Ordinal)).ToDictionary();
        choices["class.warlock.invocation1"] = ["pact-of-the-blade"];
        choices["class.warlock.invocation9"] = ["lifedrinker"];
        sheet = sheet with { Choices = choices };
        var morwen = (Rpg.Systems.Srd521.Game.Srd521PlayerCharacter)Rpg.Systems.Srd521.Game.Srd521GameRules.Instance.CreateCharacter(sheet);
        morwen.Command("pacte épée longue");
        var fight = Start(morwen.Sheet, "gnoll-warrior", CombatRange.Melee, 20, 1, 15, 5, 5, 5, 5, 5);
        fight.Attack("longsword", "gnoll-warrior");
        Assert.Contains("Buveuse de vie", Text(fight));
    }

    // ───────────── Automatic tactic ─────────────

    [Theory]
    [InlineData("bard")]
    [InlineData("warlock")]
    public void AutomaticTurns_AtLevel10_Finish(string classId)
    {
        var sheet = classId == "bard" ? Lirien(10) : Morwen(10);
        bool cast = false;
        for (int seed = 1; seed <= 5; seed++)
        {
            var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("ogre", 2, CombatRange.Near)], new SeededRandomSource((ulong)seed));
            CombatTactics.AutoResolve(fight);
            Assert.True(fight.IsOver);
            cast |= Text(fight).Contains("emplacement du niveau 5", StringComparison.Ordinal) || Text(fight).Contains("emplacement du niveau 4", StringComparison.Ordinal);
        }
        Assert.True(cast, "the automatic turn never used a level 4 or 5 slot");
    }
}
