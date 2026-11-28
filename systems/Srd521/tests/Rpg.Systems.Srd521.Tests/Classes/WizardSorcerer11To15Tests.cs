using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>
/// Wizard and Sorcerer levels 11 to 15: the class tables (slots of levels 6 to 8, prepared spells, spellbook), Evocation
/// Savant's free spell at each new slot level (11, 13, 15), Overchannel (Evoker level 14) and Dragon Wings (Draconic
/// Sorcery level 14).
/// </summary>
public class WizardSorcerer11To15Tests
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
    public void LevelUp_From10To15_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = classId == "wizard" ? Wizard(10) : Sorcerer(10);
        for (int level = 11; level <= 15; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = Builds.AtLevel(raised, level, Catalog);
            Stats(sheet);
        }
        // The class's own cap (Classes/WizardSorcerer16To20Tests goes further): huge Experience never exceeds it.
        int cap = Advancement.LevelCap(Catalog.Classes[classId]);
        Assert.Equal(cap, Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[^1] }, Catalog).Sheet.Level);
    }

    [Theory]
    [InlineData(11, new[] { 4, 3, 3, 3, 2, 1 })]
    [InlineData(12, new[] { 4, 3, 3, 3, 2, 1 })]
    [InlineData(13, new[] { 4, 3, 3, 3, 2, 1, 1 })]
    [InlineData(15, new[] { 4, 3, 3, 3, 2, 1, 1, 1 })]
    public void Wizard_SpellSlots_FollowTheClassTable(int level, int[] slots)
    {
        Assert.Equal(slots, Stats(Wizard(level)).SpellSlots.Select(s => s.Maximum));
    }

    [Theory]
    [InlineData(11, 16)]
    [InlineData(12, 16)]
    [InlineData(13, 17)]
    [InlineData(14, 18)]
    [InlineData(15, 19)]
    public void Wizard_PreparedSpells_FollowTheClassTable(int level, int prepared)
    {
        var sheet = Wizard(level);
        Assert.Equal(prepared, sheet.Choices.Where(c => c.Key.StartsWith("class.wizard.prepared", StringComparison.Ordinal)).Sum(c => c.Value.Count));
    }

    [Fact]
    public void Wizard_AbilityScoreImprovement_AtLevel12()
    {
        Assert.Contains("class.wizard.feat12", Wizard(12).Choices.Keys);
    }

    [Theory]
    [InlineData(11, new[] { 4, 3, 3, 3, 2, 1 }, 16)]
    [InlineData(12, new[] { 4, 3, 3, 3, 2, 1 }, 16)]
    [InlineData(13, new[] { 4, 3, 3, 3, 2, 1, 1 }, 17)]
    [InlineData(15, new[] { 4, 3, 3, 3, 2, 1, 1, 1 }, 18)]
    public void Sorcerer_SpellSlotsAndPreparedSpells_FollowTheClassTable(int level, int[] slots, int prepared)
    {
        Assert.Equal(slots, Stats(Sorcerer(level)).SpellSlots.Select(s => s.Maximum));
        // The always-prepared Draconic Spells come on top, free of the count.
        string[] draconic = ["alter-self", "chromatic-orb", "command", "dragons-breath", "fear", "fly", "arcane-eye", "charm-monster", "legend-lore", "summon-dragon"];
        Assert.Equal(prepared, Stats(Sorcerer(level)).Spells.Count(s => !s.Spell.IsCantrip && !draconic.Contains(s.Spell.Id)));
    }

    [Fact]
    public void Sorcerer_AbilityScoreImprovement_AtLevel12()
    {
        Assert.Contains("class.sorcerer.feat12", Sorcerer(12).Choices.Keys);
    }

    [Fact]
    public void EvocationSavant_AddsAFreeSpell_AtEachNewSlotLevel_11_13_15()
    {
        Assert.Contains(Stats(Wizard(11)).Spells, s => s.Spell.School == SpellSchool.Evocation && s.Spell.Level == 6);
        Assert.Contains(Stats(Wizard(13)).Spells, s => s.Spell.School == SpellSchool.Evocation && s.Spell.Level == 7);
        Assert.Contains(Stats(Wizard(15)).Spells, s => s.Spell.School == SpellSchool.Evocation && s.Spell.Level == 8);
    }

    [Fact]
    public void Wizard_CastsALevel6Spell_FromARealSlot()
    {
        var fight = Start(Wizard(11), "ogre", CombatRange.Near, 20, 1, 1);
        Assert.Null(fight.CanCast("chain-lightning", fight.Enemies[0].Id));
        int hp = fight.Enemies[0].HitPoints;
        fight.CastSpell("chain-lightning", fight.Enemies[0].Id);
        Assert.True(fight.Enemies[0].HitPoints < hp);
        Assert.Equal(0, CharacterEvaluator.Evaluate(fight.ResultingSheet, Catalog).Stats!.RemainingSlots(6));
    }

    [Fact]
    public void Sorcerer_CastsALevel6Spell_FromARealSlot()
    {
        var fight = Start(Sorcerer(11), "ogre", CombatRange.Near, 20, 1, 1);
        int hp = fight.Enemies[0].HitPoints;
        fight.CastSpell("chain-lightning", fight.Enemies[0].Id);
        Assert.True(fight.Enemies[0].HitPoints < hp);
        Assert.Equal(0, CharacterEvaluator.Evaluate(fight.ResultingSheet, Catalog).Stats!.RemainingSlots(6));
    }

    // ───────────── Overchannel ─────────────

    [Fact]
    public void Overchannel_DealsMaximumDamage_FreeTheFirstTime()
    {
        var sheet = Wizard(14);
        Assert.NotNull(Stats(sheet).OverchannelSource);
        int empowered = Math.Max(0, Stats(sheet).AbilityModifier(Ability.Intelligence));
        // 20/1: player first, ogre's Initiative; 1: the ogre's failed Dexterity save (full damage).
        var fight = Start(sheet, "ogre", CombatRange.Near, 20, 1, 1);
        int pcHp = fight.Player.HitPoints;
        int hp = fight.Enemies[0].HitPoints;
        fight.CastSpell("fireball", fight.Enemies[0].Id, slotLevel: 3, overchannel: true);
        // 8d6 maxed = 48, a failed save (no half), plus Empowered Evocation's Intelligence modifier (an Evoker, Evocation spell).
        Assert.Equal(48 + empowered, hp - fight.Enemies[0].HitPoints);
        Assert.Contains("dégâts maximaux", Text(fight));
        // The first use is free: no self-damage.
        Assert.Equal(pcHp, fight.Player.HitPoints);
        Assert.Equal(1, fight.ResultingSheet.OverchannelUses);
    }

    [Fact]
    public void Overchannel_SecondUseBeforeALongRest_DealsEscalatingNecroticSelfDamage()
    {
        // A level 3 slot, second use this rest: 2 x 3 = 6d12 Necrotic (clamped to 10 each by ThenTen beyond its scripted dice).
        var sheet = Wizard(14) with { OverchannelUses = 1 };
        var fight = Start(sheet, "ogre", CombatRange.Near, 20, 1, 1);
        int pcHp = fight.Player.HitPoints;
        fight.CastSpell("fireball", fight.Enemies[0].Id, slotLevel: 3, overchannel: true);
        Assert.Equal(60, pcHp - fight.Player.HitPoints);
        Assert.Contains("Surcharge magique (6d12", Text(fight));
        Assert.False(fight.Player.Dead);
        Assert.Equal(2, fight.ResultingSheet.OverchannelUses);
    }

    [Fact]
    public void Overchannel_OnlyAppliesToAWizardSpell_WithASlotOfLevels1To5_ThatDealsDamage()
    {
        var sheet = Wizard(14);
        var fight = Start(sheet, "ogre", CombatRange.Near, 20, 1, 1);
        // Chain Lightning is a level 6 spell: beyond Overchannel's reach.
        var error = Assert.Throws<Rpg.Localization.LocalizedException>(() => fight.CastSpell("chain-lightning", fight.Enemies[0].Id, overchannel: true));
        Assert.Contains("1er au 5e niveau", error.Text.French);
    }

    private sealed class Fixed(int value) : Rpg.Core.Dice.IRandomSource
    {
        public int NextInt(int minInclusive, int maxInclusive) => Math.Clamp(value, minInclusive, maxInclusive);
    }

    [Fact]
    public void AutomaticTurn_UsesOverchannel_OnlyTheFreeUseSinceTheLastLongRest()
    {
        var sheet = Wizard(14);
        var fight = Fight.Start(Catalog, sheet, [new EnemyGroup("goblin-warrior", 4, CombatRange.Near)], new Fixed(3));
        CombatTactics.PlayPlayerTurn(fight);
        Assert.Contains("Surcharge magique", Text(fight));
        Assert.Equal(1, fight.ResultingSheet.OverchannelUses);

        // Already used once this rest: the automatic turn does not spend a Long Rest's worth of Necrotic damage again.
        var usedOnce = sheet with { OverchannelUses = 1 };
        var again = Fight.Start(Catalog, usedOnce, [new EnemyGroup("goblin-warrior", 4, CombatRange.Near)], new Fixed(3));
        CombatTactics.PlayPlayerTurn(again);
        Assert.DoesNotContain("Surcharge magique", Text(again));
    }

    // ───────────── Dragon Wings ─────────────

    [Fact]
    public void DragonWings_GivesAFlySpeed_OncePerLongRest()
    {
        var sheet = Sorcerer(14);
        Assert.NotNull(Stats(sheet).DragonWings);
        var fight = Start(sheet, "ogre", CombatRange.Near, 20, 1);
        int baseSpeed = fight.Speed(fight.Player);
        Assert.True(baseSpeed < 60);
        Assert.Null(fight.CanDragonWings());
        fight.DragonWings();
        Assert.True(fight.Player.BonusActionUsed);
        Assert.Equal(60, fight.Speed(fight.Player));
        Assert.Contains("Ailes de dragon", Text(fight));
        // Already active: refused.
        Assert.NotNull(fight.CanDragonWings());

        // No use left (a fresh fight, the use already spent): refused.
        var spent = sheet.WithExpendedUse(CharacterStats.DragonWingsId);
        var again = Start(spent, "ogre", CombatRange.Near, 20, 1);
        Assert.NotNull(again.CanDragonWings());
        Assert.Contains("Repos long", again.CanDragonWings()!.French);
    }
}
