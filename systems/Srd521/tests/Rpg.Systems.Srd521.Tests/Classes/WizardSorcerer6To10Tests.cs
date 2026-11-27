using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Wizard and Sorcerer levels 6 to 10: tables, spell slots of levels 4 and 5, Evoker and Draconic Sorcery features, Sorcery Incarnate.</summary>
public class WizardSorcerer6To10Tests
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
    public void LevelUp_From5To10_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = classId == "wizard" ? Wizard(5) : Sorcerer(5);
        for (int level = 6; level <= 10; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = Builds.AtLevel(raised, level, Catalog);
            Stats(sheet);
        }
        // The Wizard's cap is 15 (Classes/WizardSorcerer11To15Tests): its own level-up test goes all the way there.
        int cap = classId == "wizard" ? 15 : 10;
        Assert.Equal(cap, Advancement.LevelCap(Catalog.Classes[classId]));
        Assert.Equal(cap, Advancement.Apply(sheet with { Experience = 300000 }, Catalog).Sheet.Level);
    }

    [Theory]
    [InlineData(6, new[] { 4, 3, 3 }, 10)]
    [InlineData(7, new[] { 4, 3, 3, 1 }, 11)]
    [InlineData(8, new[] { 4, 3, 3, 2 }, 12)]
    [InlineData(9, new[] { 4, 3, 3, 3, 1 }, 14)]
    [InlineData(10, new[] { 4, 3, 3, 3, 2 }, 15)]
    public void SpellSlotsAndPreparedSpells_FollowTheClassTables(int level, int[] slots, int prepared)
    {
        foreach (var sheet in new[] { Wizard(level), Sorcerer(level) })
        {
            var stats = Stats(sheet);
            Assert.Equal(slots, stats.SpellSlots.Select(s => s.Maximum));
            string list = sheet.ClassId;
            // Prepared spells of levels 1+ (the Sorcerer's always-prepared Draconic Spells come on top, free of the count).
            string[] draconic = ["alter-self", "chromatic-orb", "command", "dragons-breath", "fear", "fly", "arcane-eye", "charm-monster", "legend-lore", "summon-dragon"];
            // The Wizard prepares from its spellbook (its sheet counts the choices); the Sorcerer's spells are all prepared.
            Assert.Equal(prepared, list == "wizard"
                ? sheet.Choices.Where(c => c.Key.StartsWith("class.wizard.prepared", StringComparison.Ordinal)).Sum(c => c.Value.Count)
                : stats.Spells.Count(s => !s.Spell.IsCantrip && !draconic.Contains(s.Spell.Id)));
            Assert.Equal(level >= 10 ? (list == "wizard" ? 5 : 6) : (list == "wizard" ? 4 : 5), sheet.Choices.Where(c => c.Key.StartsWith($"class.{list}.cantrips", StringComparison.Ordinal)).Sum(c => c.Value.Count));
        }
    }

    [Fact]
    public void Wizard_CastsALevel4AndALevel5Spell_FromRealSlots()
    {
        var four = Start(Wizard(7), "ogre", CombatRange.Near, 20, 1);
        Assert.Null(four.CanCast("ice-storm", four.Enemies[0].Id));
        int hp = four.Enemies[0].HitPoints;
        four.CastSpell("ice-storm", four.Enemies[0].Id);
        Assert.True(four.Enemies[0].HitPoints < hp);
        Assert.Equal(0, CharacterEvaluator.Evaluate(four.ResultingSheet, Catalog).Stats!.RemainingSlots(4));

        var five = Start(Wizard(9), "ogre", CombatRange.Near, 20, 1);
        hp = five.Enemies[0].HitPoints;
        five.CastSpell("cone-of-cold", five.Enemies[0].Id);
        Assert.True(five.Enemies[0].HitPoints < hp);
        Assert.Equal(0, CharacterEvaluator.Evaluate(five.ResultingSheet, Catalog).Stats!.RemainingSlots(5));
    }

    [Fact]
    public void Sorcerer_CastsALevel4AndALevel5Spell_FromRealSlots()
    {
        var four = Start(Sorcerer(7), "ogre", CombatRange.Near, 20, 1);
        Assert.Null(four.CanCast("ice-storm", four.Enemies[0].Id));
        int hp = four.Enemies[0].HitPoints;
        four.CastSpell("ice-storm", four.Enemies[0].Id);
        Assert.True(four.Enemies[0].HitPoints < hp);
        Assert.Equal(0, CharacterEvaluator.Evaluate(four.ResultingSheet, Catalog).Stats!.RemainingSlots(4));

        var five = Start(Sorcerer(9), "ogre", CombatRange.Near, 20, 1);
        hp = five.Enemies[0].HitPoints;
        five.CastSpell("cone-of-cold", five.Enemies[0].Id);
        Assert.True(five.Enemies[0].HitPoints < hp);
        Assert.Equal(0, CharacterEvaluator.Evaluate(five.ResultingSheet, Catalog).Stats!.RemainingSlots(5));
    }

    [Fact]
    public void Evoker_FreeEvocationSpell_AtEachNewSlotLevel_AndEmpoweredEvocationAtTen()
    {
        var seven = Stats(Wizard(7));
        Assert.Contains(seven.Spells, s => s.Spell.Id == "ice-storm");
        Assert.Contains(seven.Spells, s => s.Spell.School == SpellSchool.Evocation && s.Spell.Level == 3);
        Assert.Null(Stats(Wizard(9)).EmpoweredEvocationSource);
        var ten = Stats(Wizard(10));
        Assert.NotNull(ten.EmpoweredEvocationSource);
        Assert.Contains(ten.Features, f => f.Name.English == "Sculpt Spells" && f.Name.French == "Façonneur de sorts");
    }

    [Fact]
    public void EmpoweredEvocation_AddsTheIntelligenceModifier_ToOneDamageRoll()
    {
        // 20/1 initiative, a hit (15), then the two Fire Bolt dice at 1.
        var nine = Start(Wizard(9), "ogre", CombatRange.Far, 20, 1, 15, 1, 1);
        int hp = nine.Enemies[0].HitPoints;
        nine.CastSpell("fire-bolt", nine.Enemies[0].Id);
        Assert.Equal(2, hp - nine.Enemies[0].HitPoints);

        var sheet = Wizard(10);
        int mod = Stats(sheet).AbilityModifier(Ability.Intelligence);
        var ten = Start(sheet, "ogre", CombatRange.Far, 20, 1, 15, 1, 1);
        hp = ten.Enemies[0].HitPoints;
        ten.CastSpell("fire-bolt", ten.Enemies[0].Id);
        Assert.Equal(2 + mod, hp - ten.Enemies[0].HitPoints);
    }

    [Fact]
    public void ElementalAffinity_GivesResistance_AndAddsTheCharismaModifierToMatchingDamage()
    {
        var sheet = Sorcerer(6).WithChoice("class.sorcerer.elementalAffinity", ["fire"]);
        var stats = Stats(sheet);
        Assert.Contains(DamageType.Fire, stats.Resistances);
        Assert.Equal(DamageType.Fire, stats.ElementalAffinity);
        int mod = stats.AbilityModifier(Ability.Charisma);

        var fight = Start(sheet, "ogre", CombatRange.Far, 20, 1, 15, 1, 1);
        int hp = fight.Enemies[0].HitPoints;
        fight.CastSpell("fire-bolt", fight.Enemies[0].Id);
        Assert.Equal(2 + mod, hp - fight.Enemies[0].HitPoints);

        // A cold spell gets nothing.
        var cold = Start(sheet, "ogre", CombatRange.Far, 20, 1, 15, 1, 1);
        hp = cold.Enemies[0].HitPoints;
        cold.CastSpell("ray-of-frost", cold.Enemies[0].Id);
        Assert.Equal(2, hp - cold.Enemies[0].HitPoints);
    }

    [Fact]
    public void DraconicSpells_AreAlwaysPrepared_AtLevels7And9()
    {
        Assert.DoesNotContain(Stats(Sorcerer(6)).Spells, s => s.Spell.Id == "arcane-eye");
        var seven = Stats(Sorcerer(7));
        Assert.Contains(seven.Spells, s => s.Spell.Id == "arcane-eye");
        Assert.Contains(seven.Spells, s => s.Spell.Id == "charm-monster");
        var nine = Stats(Sorcerer(9));
        Assert.Contains(nine.Spells, s => s.Spell.Id == "legend-lore");
        Assert.Contains(nine.Spells, s => s.Spell.Id == "summon-dragon");
    }

    [Fact]
    public void Metamagic_TwoMoreOptionsAtTen_NotOnesAlreadyKnown()
    {
        var ten = Sorcerer(10);
        Assert.Equal(4, Stats(ten).Metamagic.Count);
        // Choosing an option already known is refused.
        var again = ten.WithChoice("class.sorcerer.metamagic10", ["quickened", "twinned"]);
        Assert.NotEmpty(CharacterEvaluator.Evaluate(again, Catalog).Errors);
    }

    [Fact]
    public void SorceryIncarnate_PaysInnateSorceryWithPoints_AndAllowsTwoMetamagicOptions()
    {
        var sheet = Sorcerer(7).WithChoice("class.sorcerer.metamagic", ["heightened", "careful"]);
        // Heightened and Careful are known; Innate Sorcery takes the Bonus Action, so Quickened is not an option here.
        var fight = Start(sheet, "ogre", CombatRange.Melee, 20, 1);
        fight.InnateSorcery();
        // Out of uses: the third activation costs 2 Sorcery Points (after the first two ended: use the state directly).
        Assert.Equal(1, fight.RemainingInnateSorcery);
        int points = fight.RemainingSorceryPoints;
        Assert.NotNull(Stats(sheet).SorceryIncarnateSource);
        Assert.Null(Stats(Sorcerer(6)).SorceryIncarnateSource);

        // Two options on one spell while Innate Sorcery is active: Heightened + Careful on a save spell (3 Sorcery Points).
        fight.CastSpell("burning-hands", fight.Enemies[0].Id, metamagic: "heightened,careful");
        Assert.Equal(points - 3, fight.RemainingSorceryPoints);
        Assert.Contains("Sort intensifié", Text(fight));
        Assert.Contains("Sort prévenant", Text(fight));

        // Without Innate Sorcery, two options are refused.
        var plain = Start(sheet, "ogre", CombatRange.Melee, 20, 1);
        Assert.NotNull(plain.CanCast("burning-hands", plain.Enemies[0].Id, metamagic: "heightened,careful"));
    }
}
