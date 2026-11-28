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

    private static CharacterSheet Sorcerer(int level) => Builds.AtLevel(SorcererTests.Vesper(5), level, Catalog);

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English).Concat(evaluation.PendingChoices.Select(c => c.ChoiceId))));
        return evaluation.Stats!;
    }

    private static Fight Start(CharacterSheet sheet, string monster, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, 1, range)], new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Theory]
    [InlineData("wizard")]
    [InlineData("sorcerer")]
    public void LevelUp_From15To20_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = classId == "wizard" ? Wizard(15) : Sorcerer(15);
        for (int level = 16; level <= 20; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = Builds.AtLevel(raised, level, Catalog);
            Stats(sheet);
        }
        Assert.Equal(20, Advancement.LevelCap(Catalog.Classes[classId]));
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

        // No rest: the free use is gone, the second cast spends a real level 3 slot — and the recommended build's Boon of Spell
        // Recall rolls its 1d4 first (a 1 is not the slot's level, so the slot is expended).
        var second = Start(first.ResultingSheet, "ogre", CombatRange.Melee, 20, 1, 1, 15, 4, 4, 4);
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
        // Since the SRD fix the boon is passive (a 1d4 per level 1-4 slot spent, in Spellcasting.Cast): the feat itself is what the sheet carries.
        Assert.Contains("boon-of-spell-recall", Stats(resolved).Feats);
    }

    // ───────────── Sorcerer ─────────────

    [Theory]
    [InlineData(16, new[] { 4, 3, 3, 3, 2, 1, 1, 1 }, 18)]
    [InlineData(17, new[] { 4, 3, 3, 3, 2, 1, 1, 1, 1 }, 19)]
    [InlineData(18, new[] { 4, 3, 3, 3, 3, 1, 1, 1, 1 }, 20)]
    [InlineData(19, new[] { 4, 3, 3, 3, 3, 2, 1, 1, 1 }, 21)]
    [InlineData(20, new[] { 4, 3, 3, 3, 3, 2, 2, 1, 1 }, 22)]
    public void Sorcerer_SpellSlotsAndPreparedSpells_FollowTheClassTable(int level, int[] slots, int prepared)
    {
        Assert.Equal(slots, Stats(Sorcerer(level)).SpellSlots.Select(s => s.Maximum));
        // The always-prepared Draconic Spells (and, from level 18, Summon Dragon's free cast) come on top, free of the count.
        string[] draconic = ["alter-self", "chromatic-orb", "command", "dragons-breath", "fear", "fly", "arcane-eye", "charm-monster", "legend-lore", "summon-dragon"];
        Assert.Equal(prepared, Stats(Sorcerer(level)).Spells.Count(s => !s.Spell.IsCantrip && !draconic.Contains(s.Spell.Id)));
    }

    [Fact]
    public void Sorcerer_AbilityScoreImprovement_AtLevel16()
    {
        Assert.Contains("class.sorcerer.feat16", Sorcerer(16).Choices.Keys);
    }

    [Fact]
    public void Metamagic_TwoMoreOptionsAtSeventeen_NotOnesAlreadyKnown()
    {
        var seventeen = Sorcerer(17);
        Assert.Equal(6, Stats(seventeen).Metamagic.Count);
        var again = seventeen.WithChoice("class.sorcerer.metamagic17", ["empowered", "twinned"]);
        Assert.NotEmpty(CharacterEvaluator.Evaluate(again, Catalog).Errors);
    }

    [Fact]
    public void Sorcerer_CastsALevel9Spell_FromARealSlot()
    {
        var fight = Start(Sorcerer(17), "ogre", CombatRange.Near, 20, 1, 1);
        int hp = fight.Enemies[0].HitPoints;
        fight.CastSpell("meteor-swarm", fight.Enemies[0].Id);
        Assert.True(fight.Enemies[0].HitPoints < hp);
        Assert.Equal(0, CharacterEvaluator.Evaluate(fight.ResultingSheet, Catalog).Stats!.RemainingSlots(9));
    }

    // ───────────── Dragon Companion (Draconic Sorcery, level 18) ─────────────

    [Fact]
    public void DragonCompanion_GrantsAFreeCast_OfSummonDragon()
    {
        var spell = Assert.Single(Stats(Sorcerer(18)).Spells, s => s.Spell.Id == "summon-dragon");
        Assert.NotNull(spell.FreeCastId);
        // Already always prepared since level 9 (Draconic Spells): not granted twice.
        Assert.Single(Stats(Sorcerer(18)).Spells, s => s.Spell.Id == "summon-dragon");
    }

    [Fact]
    public void DragonCompanion_FirstCastIsFree_ThenSpendsASlot()
    {
        var sheet = Sorcerer(18);
        int maxLevel5Slots = Stats(sheet).SpellSlots[4].Maximum;

        var first = Start(sheet, "ogre", CombatRange.Near, 20, 1);
        first.CastSpell("summon-dragon", null);
        var afterFirst = CharacterEvaluator.Evaluate(first.ResultingSheet, Catalog).Stats!;
        Assert.Equal(maxLevel5Slots, afterFirst.RemainingSlots(5));
        Assert.Equal(1, first.ResultingSheet.ExpendedUses[CharacterStats.FreeCastIdOf("summon-dragon")]);

        var second = Start(first.ResultingSheet, "ogre", CombatRange.Near, 20, 1);
        second.CastSpell("summon-dragon", null);
        Assert.Equal(maxLevel5Slots - 1, CharacterEvaluator.Evaluate(second.ResultingSheet, Catalog).Stats!.RemainingSlots(5));
    }

    // ───────────── Arcane Apotheosis (level 20) ─────────────

    [Fact]
    public void ArcaneApotheosis_FreesOneMetamagicOptionPerTurn_WhileInnateSorceryIsActive()
    {
        var sheet = Sorcerer(20);
        Assert.NotNull(Stats(sheet).ArcaneApotheosisSource);
        var fight = Start(sheet, "ogre", CombatRange.Melee, 20, 1, 1, 1, 1);
        fight.InnateSorcery();
        int points = fight.RemainingSorceryPoints;

        // Empowered (1) + Heightened (2) = 3; Arcane Apotheosis makes the first option (Empowered) free: cost 2.
        fight.CastSpell("burning-hands", fight.Enemies[0].Id, metamagic: "empowered,heightened");
        Assert.Equal(points - 2, fight.RemainingSorceryPoints);
        Assert.Contains("Sort renforcé (gratuite : Apothéose arcanique)", Text(fight));
        Assert.Contains("Sort intensifié (2 point(s)", Text(fight));

        // A new turn resets the free use.
        fight.EndTurn();
        int beforeSecond = fight.RemainingSorceryPoints;
        fight.CastSpell("burning-hands", fight.Enemies[0].Id, metamagic: "empowered,heightened");
        Assert.Equal(beforeSecond - 2, fight.RemainingSorceryPoints);
    }

    [Fact]
    public void AutomaticTurn_UsesArcaneApotheosis_EvenWithFewerThanTwoSorceryPointsLeft()
    {
        var sheet = Sorcerer(20).WithExpendedUse(CharacterStats.SorceryPointsId, Stats(Sorcerer(20)).SorceryPoints!.Maximum - 1);
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 4, CombatRange.Near)], new ThenTen(3));
        Assert.Equal(1, fight.RemainingSorceryPoints);
        fight.InnateSorcery();
        CombatTactics.PlayPlayerTurn(fight);
        Assert.Contains("Apothéose arcanique", Text(fight));
        // The free use did not require spending the last Sorcery Point.
        Assert.Equal(1, fight.RemainingSorceryPoints);
    }

    // ───────────── Epic Boon (level 19) ─────────────

    [Fact]
    public void Sorcerer_EpicBoon_OfferedAtLevel19_ThenGrantsTheChosenFeat()
    {
        var atEighteen = Sorcerer(18);
        var (raised, _) = Advancement.Apply(atEighteen with { Experience = Advancement.ExperienceThresholds[18] }, Catalog);
        Assert.Equal(19, raised.Level);
        var pending = CharacterEvaluator.Evaluate(raised, Catalog).PendingChoices;
        var feat19 = Assert.Single(pending, p => p.ChoiceId == "class.sorcerer.feat19");
        Assert.Contains(feat19.Options, o => o.Id == "boon-of-dimensional-travel");

        var resolved = Builds.Complete(raised.WithChoice("class.sorcerer.feat19", ["boon-of-dimensional-travel"])
            .WithChoice("class.sorcerer.feat19/feat.boonOfDimensionalTravel.increase", ["Charisma"]), Catalog);
        Assert.Contains(Stats(resolved).Spells, s => s.Spell.Id == "misty-step" && s.AtWill);
    }
}
