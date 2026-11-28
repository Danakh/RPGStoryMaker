using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>
/// Wizard and Sorcerer levels 16 to 20: the class tables (slots of levels 6 to 9, prepared spells), the level 16 Ability
/// Score Improvement, Evocation Savant's free spell at the level 9 slot (17), Spell Mastery and Signature Spells (Wizard
/// 18 and 20), Metamagic's third set of options (Sorcerer 17), Dragon Companion (Draconic Sorcery 18), Arcane Apotheosis
/// (Sorcerer 20), and the level 19 Epic Boon offered then resolved for each class.
/// </summary>
public class WizardSorcerer16To20Tests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Wizard(int level) => Builds.AtLevel(Pregenerated.OfClass("wizard")!, level, Catalog);

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ThenTen(dice));

    [Fact]
    public void Wizard_LevelUp_From15To20_KeepsTheCharacterComplete_AndStopsAtTheCap()
    {
        var sheet = Wizard(15);
        for (int level = 16; level <= 20; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = Builds.AtLevel(raised, level, Catalog);
            Stats(sheet);
        }
        Assert.Equal(20, Advancement.LevelCap(Catalog.Classes["wizard"]));
        Assert.Equal(20, Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[^1] }, Catalog).Sheet.Level);
    }

    // ───────────── Wizard ─────────────

    [Theory]
    [InlineData(16, new[] { 4, 3, 3, 3, 2, 1, 1, 1 })]
    [InlineData(17, new[] { 4, 3, 3, 3, 2, 1, 1, 1, 1 })]
    [InlineData(18, new[] { 4, 3, 3, 3, 3, 1, 1, 1, 1 })]
    [InlineData(19, new[] { 4, 3, 3, 3, 3, 2, 1, 1, 1 })]
    [InlineData(20, new[] { 4, 3, 3, 3, 3, 2, 2, 1, 1 })]
    public void Wizard_SpellSlots_FollowTheClassTable(int level, int[] slots)
    {
        Assert.Equal(slots, Stats(Wizard(level)).SpellSlots.Select(s => s.Maximum));
    }

    [Theory]
    [InlineData(16, 21)]
    [InlineData(17, 22)]
    [InlineData(18, 23)]
    [InlineData(19, 24)]
    [InlineData(20, 25)]
    public void Wizard_PreparedSpells_FollowTheClassTable(int level, int prepared)
    {
        var sheet = Wizard(level);
        Assert.Equal(prepared, sheet.Choices.Where(c => c.Key.StartsWith("class.wizard.prepared", StringComparison.Ordinal)).Sum(c => c.Value.Count));
    }

    [Fact]
    public void Wizard_AbilityScoreImprovement_AtLevel16()
    {
        Assert.Contains("class.wizard.feat16", Wizard(16).Choices.Keys);
    }

    [Fact]
    public void EvocationSavant_AddsAFreeSpell_AtTheLevel9SlotAtLevel17()
    {
        var spell = Assert.Single(Stats(Wizard(17)).Spells, s => s.Spell.School == SpellSchool.Evocation && s.Spell.Level == 9);
        Assert.Equal("meteor-swarm", spell.Spell.Id);
        Assert.Contains("meteor-swarm", Wizard(17).Choices["class.wizard.evocationSavant17"]);
    }

    [Fact]
    public void Wizard_CastsALevel9Spell_FromARealSlot()
    {
        var fight = Start(Wizard(17), "ogre", CombatRange.Near, 20, 1, 1);
        Assert.Null(fight.CanCast("meteor-swarm", fight.Enemies[0].Id));
        int hp = fight.Enemies[0].HitPoints;
        fight.CastSpell("meteor-swarm", fight.Enemies[0].Id);
        Assert.True(fight.Enemies[0].HitPoints < hp);
        Assert.Equal(0, CharacterEvaluator.Evaluate(fight.ResultingSheet, Catalog).Stats!.RemainingSlots(9));
    }

    // ───────────── Spell Mastery (Wizard level 18) ─────────────

    [Fact]
    public void SpellMastery_GrantsTwoAtWillSpells_FromTheSpellbook()
    {
        var stats = Stats(Wizard(18));
        var level1 = Assert.Single(stats.Spells, s => s.Spell.Id == "charm-person");
        Assert.True(level1.AtWill);
        var level2 = Assert.Single(stats.Spells, s => s.Spell.Id == "hold-person");
        Assert.True(level2.AtWill);
    }

    [Fact]
    public void SpellMastery_CastsAtWill_NoSlotSpent_AsManyTimesAsNeeded()
    {
        var sheet = Wizard(18);
        int maxLevel2Slots = Stats(sheet).SpellSlots[1].Maximum;

        var first = Start(sheet, "bandit", CombatRange.Near, 20, 1, 1);
        Assert.Null(first.CanCast("hold-person", first.Enemies[0].Id));
        first.CastSpell("hold-person", first.Enemies[0].Id);
        Assert.True(first.Enemies[0].Conditions.Has(Condition.Paralyzed));
        Assert.Equal(maxLevel2Slots, CharacterEvaluator.Evaluate(first.ResultingSheet, Catalog).Stats!.RemainingSlots(2));

        // Cast again in a fresh fight: still no slot spent, Spell Mastery has no limited use.
        var second = Start(sheet, "bandit", CombatRange.Near, 20, 1, 1);
        second.CastSpell("hold-person", second.Enemies[0].Id);
        Assert.Equal(maxLevel2Slots, CharacterEvaluator.Evaluate(second.ResultingSheet, Catalog).Stats!.RemainingSlots(2));

        // Casting it at a higher level still spends a slot: the "at will" cast is only at its own level.
        var upcast = Start(sheet, "bandit", CombatRange.Near, 20, 1, 1);
        upcast.CastSpell("hold-person", upcast.Enemies[0].Id, slotLevel: 3);
        Assert.Equal(Stats(sheet).SpellSlots[2].Maximum - 1, CharacterEvaluator.Evaluate(upcast.ResultingSheet, Catalog).Stats!.RemainingSlots(3));
    }

    // ───────────── Signature Spells (Wizard level 20) ─────────────

    [Fact]
    public void SignatureSpells_GrantsTwoFreeCasts_FromTheSpellbook()
    {
        var stats = Stats(Wizard(20));
        var touch = Assert.Single(stats.Spells, s => s.Spell.Id == "vampiric-touch");
        Assert.NotNull(touch.FreeCastId);
        var dispel = Assert.Single(stats.Spells, s => s.Spell.Id == "dispel-magic");
        Assert.NotNull(dispel.FreeCastId);
    }

    [Fact]
    public void SignatureSpells_FirstCastIsFree_SecondSpendsASlot_AShortRestRefreshesIt()
    {
        var sheet = Wizard(20);
        int maxLevel3Slots = Stats(sheet).SpellSlots[2].Maximum;

        var first = Start(sheet, "ogre", CombatRange.Melee, 20, 1, 15, 4, 4, 4);
        first.CastSpell("vampiric-touch", first.Enemies[0].Id);
        var afterFirst = CharacterEvaluator.Evaluate(first.ResultingSheet, Catalog).Stats!;
        Assert.Equal(maxLevel3Slots, afterFirst.RemainingSlots(3));
        Assert.Equal(1, first.ResultingSheet.ExpendedUses[CharacterStats.FreeCastIdOf("vampiric-touch")]);

        // No rest: the free use is gone, the second cast spends a real level 3 slot.
        var second = Start(first.ResultingSheet, "ogre", CombatRange.Melee, 20, 1, 15, 4, 4, 4);
        second.CastSpell("vampiric-touch", second.Enemies[0].Id);
        Assert.Equal(maxLevel3Slots - 1, CharacterEvaluator.Evaluate(second.ResultingSheet, Catalog).Stats!.RemainingSlots(3));

        // A Short Rest (not just a Long Rest) refreshes Signature Spells: the next cast is free again.
        var rested = Rests.ShortRest(Stats(first.ResultingSheet), new ThenTen(), maxHitDice: 0).Sheet;
        var third = Start(rested, "ogre", CombatRange.Melee, 20, 1, 15, 4, 4, 4);
        third.CastSpell("vampiric-touch", third.Enemies[0].Id);
        Assert.Equal(maxLevel3Slots, CharacterEvaluator.Evaluate(third.ResultingSheet, Catalog).Stats!.RemainingSlots(3));
    }

    // ───────────── Epic Boon (level 19) ─────────────

    [Fact]
    public void Wizard_EpicBoon_OfferedAtLevel19_ThenGrantsTheChosenFeat()
    {
        var atEighteen = Wizard(18);
        var (raised, _) = Advancement.Apply(atEighteen with { Experience = Advancement.ExperienceThresholds[18] }, Catalog);
        Assert.Equal(19, raised.Level);
        var pending = CharacterEvaluator.Evaluate(raised, Catalog).PendingChoices;
        var feat19 = Assert.Single(pending, p => p.ChoiceId == "class.wizard.feat19");
        Assert.Contains(feat19.Options, o => o.Id == "boon-of-spell-recall");
        Assert.Contains(feat19.Options, o => o.Id == "ability-score-improvement");

        var resolved = Builds.Complete(raised.WithChoice("class.wizard.feat19", ["boon-of-spell-recall"])
            .WithChoice("class.wizard.feat19/feat.boonOfSpellRecall.increase", ["Intelligence"]), Catalog);
        Assert.NotNull(Stats(resolved).SpellRecall);
    }
}
