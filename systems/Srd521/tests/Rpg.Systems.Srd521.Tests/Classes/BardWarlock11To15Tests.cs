using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>
/// Bard and Warlock levels 11 to 15: spell slots up to level 8 (Bard) / Mystic Arcanum (Warlock, no Pact Magic slot spent),
/// Peerless Skill, Hurl Through Hell. (The Warlock side is added once its class data lands: Jalon 2b.)
/// </summary>
public class BardWarlock11To15Tests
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

    [Fact]
    public void LevelUp_From10To15_KeepsTheCharacterComplete_AndStopsAtTheCap()
    {
        var sheet = Lirien(10);
        for (int level = 11; level <= 15; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = At(raised, level);
            Stats(sheet);
        }
        Assert.Equal(15, Advancement.LevelCap(Catalog.Classes["bard"]));
        Assert.Equal(15, Advancement.Apply(sheet with { Experience = 400000 }, Catalog).Sheet.Level);
    }

    // ───────────── Bard ─────────────

    [Fact]
    public void Bard_Table_FollowsTheClassTable()
    {
        Assert.Equal([4, 3, 3, 3, 2, 1], Stats(Lirien(11)).SpellSlots.Select(s => s.Maximum));
        Assert.Equal([4, 3, 3, 3, 2, 1, 1], Stats(Lirien(13)).SpellSlots.Select(s => s.Maximum));
        var fifteen = Stats(Lirien(15));
        Assert.Equal([4, 3, 3, 3, 2, 1, 1, 1], fifteen.SpellSlots.Select(s => s.Maximum));
        Assert.Equal("1d12", fifteen.BardicInspirationDie);
        Assert.Equal("1d10", Stats(Lirien(14)).BardicInspirationDie);
        // 15 prepared (level 10) + 3 more (11, 13, 15) + the two of Magical Discoveries.
        Assert.Equal(20, fifteen.Spells.Count(s => !s.Spell.IsCantrip));
        Assert.Equal(4, fifteen.Spells.Count(s => s.Spell.IsCantrip && s.Spell.Lists.Contains("bard")));
    }

    [Fact]
    public void MagicalSecrets_ContinuesPastLevel10_FromOtherLists()
    {
        Assert.Contains(Stats(Lirien(11)).Spells, s => s.Spell.Id == "heal" && s.Ability == Ability.Charisma);
        Assert.Contains(Stats(Lirien(13)).Spells, s => s.Spell.Id == "fire-storm" && s.Ability == Ability.Charisma);
        Assert.Contains(Stats(Lirien(15)).Spells, s => s.Spell.Id == "sunburst" && s.Ability == Ability.Charisma);
        Assert.DoesNotContain("heal", Catalog.Spells.Values.Where(s => s.Lists.Contains("bard")).Select(s => s.Id));
    }

    [Fact]
    public void Bard_CastsLevel6AndLevel7Spells_FromRealSlots()
    {
        var eleven = Start(Lirien(11), "gnoll-warrior", CombatRange.Near, 20, 1);
        eleven.CastSpell("heal", "gnoll-warrior");
        Assert.Contains("emplacement du niveau 6", Text(eleven));
        Assert.Equal(0, Stats(eleven.ResultingSheet).RemainingSlots(6));

        var thirteen = Start(Lirien(13), "gnoll-warrior", CombatRange.Near, 20, 1);
        thirteen.CastSpell("fire-storm", "gnoll-warrior");
        Assert.Contains("emplacement du niveau 7", Text(thirteen));
        Assert.Equal(0, Stats(thirteen.ResultingSheet).RemainingSlots(7));
    }

    [Fact]
    public void PeerlessSkill_IsAbsentBeforeLevel14()
    {
        Assert.Null(Stats(Lirien(13)).PeerlessSkillSource);
        Assert.NotNull(Stats(Lirien(14)).PeerlessSkillSource);
    }

    [Fact]
    public void PeerlessSkill_Boost_TurnsAFailedAttackOrCheck_IntoASuccess_UnlessItStillFails()
    {
        var stats = Stats(Lirien(14));
        var sheet = Lirien(14);
        int before = sheet.ExpendedUses.GetValueOrDefault(CharacterStats.BardicInspirationId);

        // Attack roll: a miss against a high Armor Class, turned into a hit by the Bardic Inspiration die; the use is spent.
        var missed = new D20TestResult(new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Charisma)), RollMode.Normal, [], 5, 12, false);
        Assert.NotNull(PeerlessSkill.BoostAttack(stats, ref sheet, ref missed, armorClass: 19, new ScriptedRandomSource([10])));
        Assert.True(missed.Total >= 19);
        Assert.Equal(before + 1, sheet.ExpendedUses.GetValueOrDefault(CharacterStats.BardicInspirationId));

        // A natural 1 is never boosted.
        var fumbleSheet = Lirien(14);
        var fumble = new D20TestResult(new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Charisma)), RollMode.Normal, [], 1, 1, false);
        Assert.Null(PeerlessSkill.BoostAttack(stats, ref fumbleSheet, ref fumble, armorClass: 5, new ScriptedRandomSource([10])));

        // Ability check: a failure that stays a failure even with the die is told, but does not spend the use.
        var farSheet = Lirien(14);
        int farBefore = farSheet.ExpendedUses.GetValueOrDefault(CharacterStats.BardicInspirationId);
        var farSetup = new D20TestSetup(D20TestSpec.Check(Ability.Charisma, 30));
        var far = D20TestResolver.Resolve(farSetup, new ScriptedRandomSource([2]));
        Assert.NotNull(PeerlessSkill.Boost(stats, ref farSheet, ref far, new ScriptedRandomSource([3])));
        Assert.False(far.Success);
        Assert.Equal(farBefore, farSheet.ExpendedUses.GetValueOrDefault(CharacterStats.BardicInspirationId));
    }

    [Fact]
    public void PeerlessSkill_BoostsAnAttackRoll_InAFight()
    {
        // Natural 3 against an Armor Class of 19 is a clear miss the Bardic Inspiration die (1d10, Lirien being level 14) can still turn into a hit.
        var fight = Start(Lirien(14), "adult-black-dragon", CombatRange.Melee, 20, 1, 3);
        var dagger = fight.AttacksOf(fight.Player).First(o => o.ItemId == "dagger");
        fight.Attack(dagger.Id, fight.Enemies[0].Id);
        Assert.Contains("Compétence hors pair", Text(fight));
        Assert.Contains("touché", Text(fight));
    }

    // ───────────── Automatic tactic ─────────────

    [Fact]
    public void AutomaticTurns_AtLevel15_Finish()
    {
        var sheet = Lirien(15);
        bool usedHighLevelMagic = false;
        for (int seed = 1; seed <= 6; seed++)
        {
            var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("ogre", 2, CombatRange.Near)], new SeededRandomSource((ulong)seed));
            CombatTactics.AutoResolve(fight);
            Assert.True(fight.IsOver);
            var text = Text(fight);
            usedHighLevelMagic |= text.Contains("sans emplacement (une fois par Repos long)", StringComparison.Ordinal)
                || text.Contains("Compétence hors pair", StringComparison.Ordinal)
                || text.Contains("emplacement du niveau 6", StringComparison.Ordinal)
                || text.Contains("emplacement du niveau 7", StringComparison.Ordinal)
                || text.Contains("emplacement du niveau 8", StringComparison.Ordinal);
        }
        Assert.True(usedHighLevelMagic, "the automatic turn never used a level 11-15 feature of the Bard");
    }
}
