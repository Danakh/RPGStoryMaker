using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Features;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Cleric (Life Domain) and Druid (Circle of the Land) levels 6 to 10.</summary>
public class ClericDruid6To10Tests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static CharacterSheet Cleric(int level, params (string Choice, string Option)[] overrides) => With(Builds.AtLevel(Pregenerated.OfClass("cleric")!, level, Catalog), overrides);

    private static CharacterSheet Druid(int level, params (string Choice, string Option)[] overrides) => With(Builds.AtLevel(DruidTests.Brin(5), level, Catalog), overrides);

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
    [InlineData("druid")]
    public void LevelUp_From5To10_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = classId == "cleric" ? Cleric(5) : Druid(5);
        for (int level = 6; level <= 10; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = Builds.AtLevel(raised, level, Catalog);
            Stats(sheet);
        }
        // The Cleric's cap is 15 since milestone 2b (levels 11 to 15): see Classes/ClericDruid11To15Tests.cs. The Druid's
        // follows once its own levels 11 to 15 are added.
        Assert.Equal(classId == "cleric" ? 15 : 10, Advancement.LevelCap(Catalog.Classes[classId]));
    }

    [Fact]
    public void Cleric_Table_FollowsTheClassTable()
    {
        var six = Stats(Cleric(6));
        Assert.Equal([4, 3, 3], six.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(3, six.ChannelDivinity!.Maximum);
        var ten = Stats(Cleric(10));
        Assert.Equal([4, 3, 3, 3, 2], ten.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(Stats(Cleric(9)).Spells.Count(s => s.Spell.IsCantrip) + 1, ten.Spells.Count(s => s.Spell.IsCantrip));
        // The prepared list grows by one at level 10 (14 → 15), the Life Domain's spells apart.
        int Prepared(CharacterStats s) => s.Spells.Count(x => !x.Spell.IsCantrip && x.Source.English != "Life Domain");
        Assert.Equal(Prepared(Stats(Cleric(9))) + 1, Prepared(ten));
        Assert.Equal(Prepared(Stats(Cleric(5))) + 1, Prepared(six));
        Assert.Contains(ten.Spells, s => s.Spell.Id == "death-ward");
        Assert.Contains(ten.Spells, s => s.Spell.Id == "mass-cure-wounds");
        Assert.DoesNotContain(Stats(Cleric(8)).Spells, s => s.Spell.Id == "greater-restoration");
    }

    [Fact]
    public void Druid_Table_FollowsTheClassTable()
    {
        var six = Stats(Druid(6));
        Assert.Equal(3, six.WildShape!.Maximum);
        Assert.Equal(6, six.WildShapeForms.Count);
        var ten = Stats(Druid(10));
        Assert.Equal([4, 3, 3, 3, 2], ten.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(8, ten.WildShapeForms.Count);
        Assert.Contains("eagle", ten.WildShapeForms);
        Assert.Equal(Stats(Druid(9)).Spells.Count(s => s.Spell.IsCantrip) + 1, ten.Spells.Count(s => s.Spell.IsCantrip));
        // Temperate Land circle spells of levels 7 and 9.
        Assert.Contains(ten.Spells, s => s.Spell.Id == "freedom-of-movement");
        Assert.Contains(ten.Spells, s => s.Spell.Id == "tree-stride");
    }

    [Fact]
    public void Cleric_CastsALevel4AndALevel5Spell_FromRealSlots()
    {
        var level9 = Cleric(9);
        var stats = Stats(level9);
        Assert.Contains(stats.Spells, s => s.Spell.Id == "banishment");
        Assert.Contains(stats.Spells, s => s.Spell.Id == "flame-strike");

        var four = Start(level9, "zombie", CombatRange.Near);
        four.CastSpell("banishment", four.Enemies[0].Id);
        Assert.Equal(2, four.Stats().RemainingSlots(4));
        Assert.Equal(1, four.Stats().RemainingSlots(5));

        var five = Start(level9, "zombie", CombatRange.Near);
        five.CastSpell("flame-strike", five.Enemies[0].Id);
        Assert.Equal(0, five.Stats().RemainingSlots(5));
        Assert.Equal(3, five.Stats().RemainingSlots(4));
        Assert.True(five.Enemies[0].HitPoints < five.Enemies[0].MaxHitPoints);
    }

    [Fact]
    public void Druid_CastsALevel4AndALevel5Spell_FromRealSlots()
    {
        var level9 = Druid(9);
        var four = Start(level9, "zombie", CombatRange.Near);
        four.CastSpell("wall-of-fire", four.Enemies[0].Id);
        Assert.Equal(2, four.Stats().RemainingSlots(4));

        var five = Start(level9, "zombie", CombatRange.Near);
        five.CastSpell("conjure-elemental", five.Enemies[0].Id);
        Assert.Equal(0, five.Stats().RemainingSlots(5));
    }

    [Fact]
    public void BlessedHealer_HealsTheCaster_WhenAHealingSpellFromASlotHealsSomeoneElse()
    {
        var cleric = Cleric(6);
        cleric = cleric with { CurrentHitPoints = 10 };
        var ally = Pregenerated.CompanionFor(Pregenerated.OfClass("cleric")!);
        var companion = new FightCompanion("c", (Builds.AtLevel(ally, 6, Catalog)) with { CurrentHitPoints = 1 }, CompanionTactics.Default);
        var fight = Start(cleric, "zombie", CombatRange.Far, [companion]);
        int before = fight.Player.HitPoints;
        fight.CastSpell("cure-wounds", fight.Companions[0].Id);
        Assert.Contains("Guérisseur béni", Text(fight));
        // Cure Wounds at level 1: 2 + 1.
        Assert.Equal(before + 3, fight.Player.HitPoints);
    }

    [Fact]
    public void DivineStrike_AddsD8_OncePerTurn_AndPotentSpellcastingAddsWisdomToCantrips()
    {
        var strike = Start(Cleric(7, ("class.cleric.blessedStrikes", "divine-strike")), "zombie", CombatRange.Melee);
        strike.Attack(strike.AttacksOf(strike.Player).First(o => o.ItemId is not null).Id, strike.Enemies[0].Id);
        Assert.Contains("Impact divin", Text(strike));

        var potentSheet = Cleric(7, ("class.cleric.blessedStrikes", "potent-spellcasting"));
        var plain = Cleric(7, ("class.cleric.blessedStrikes", "divine-strike"));
        var a = Start(plain, "ogre", CombatRange.Near);
        var b = Start(potentSheet, "ogre", CombatRange.Near);
        a.CastSpell("sacred-flame", a.Enemies[0].Id);
        b.CastSpell("sacred-flame", b.Enemies[0].Id);
        int wisdom = Stats(potentSheet).AbilityModifier(Ability.Wisdom);
        Assert.True(wisdom > 0, Text(a) + "\n" + Text(b));
        Assert.True(a.Enemies[0].HitPoints < a.Enemies[0].MaxHitPoints, Text(a));
        Assert.True(wisdom == a.Enemies[0].HitPoints - b.Enemies[0].HitPoints, Text(a) + "\n----\n" + Text(b) + string.Join(",", Stats(potentSheet).PotentSpellcastingLists));
    }

    [Fact]
    public void DivineSpark_RollsTwoDice_FromLevel7()
    {
        var fight = Start(Cleric(7), "zombie", CombatRange.Near);
        fight.DivineSpark(fight.Enemies[0].Id);
        Assert.Contains("2d8", Text(fight));
    }

    [Fact]
    public void DivineIntervention_CastsALevel5Spell_WithoutASlot_OncePerLongRest()
    {
        var sheet = Cleric(10);
        var fight = Start(sheet, "zombie", CombatRange.Near);
        var id = fight.Enemies[0].Id;
        Assert.Null(fight.CanUseAbility("divine-intervention", new AbilityUse(Option: "flame-strike") { EnemyId = id }));
        fight.UseAbility("divine-intervention", new AbilityUse(Option: "flame-strike") { EnemyId = id });
        Assert.Equal(2, fight.Stats().RemainingSlots(5));
        Assert.True(fight.Enemies[0].HitPoints < fight.Enemies[0].MaxHitPoints);
        Assert.Equal(0, fight.Stats().RemainingUses(fight.Stats().DivineIntervention!));
        Assert.NotNull(fight.CanUseAbility("divine-intervention", new AbilityUse(Option: "flame-strike") { EnemyId = id }));
        var rested = Rests.LongRest(fight.Stats()).Sheet;
        Assert.Equal(1, Stats(rested).RemainingUses(Stats(rested).DivineIntervention!));

        // No spell named: the most damaging one is chosen.
        var automatic = Start(sheet, "zombie", CombatRange.Near);
        automatic.UseAbility("divine-intervention", new AbilityUse { EnemyId = automatic.Enemies[0].Id });
        Assert.Contains("Intervention divine", Text(automatic));
    }

    [Fact]
    public void NaturalRecovery_FreeCastsACircleSpell_AndRecoversSlotsOnAShortRest()
    {
        var sheet = Druid(6);
        var stats = Stats(sheet);
        var mistyStep = stats.Spells.Single(s => s.Spell.Id == "misty-step");
        Assert.NotNull(mistyStep.FreeCastId);
        Assert.Equal(CastCost.FreeCast, Spellcasting.Plan(stats, mistyStep.Spell, ritual: false, null).Cost);
        // The other circle spells share the one free cast.
        Assert.Equal(mistyStep.FreeCastId, stats.Spells.Single(s => s.Spell.Id == "lightning-bolt").FreeCastId);
        var spent = Spellcasting.Cast(sheet, Spellcasting.Plan(stats, mistyStep.Spell, ritual: false, null));
        Assert.Equal(CastCost.Slot, Spellcasting.Plan(Stats(spent), stats.Spells.Single(s => s.Spell.Id == "lightning-bolt").Spell, ritual: false, null).Cost);

        // Short Rest: half the Druid level rounded up = 3 levels of slots, once until a Long Rest.
        spent = spent.WithExpendedUse(CharacterStats.SpellSlotId(3), 2).WithExpendedUse(CharacterStats.SpellSlotId(1), 2);
        var after = Rests.ShortRest(Stats(spent), new ThenTen()).Sheet;
        var afterStats = Stats(after);
        Assert.Equal(1, after.ExpendedUses.GetValueOrDefault(CharacterStats.SpellSlotId(3)));
        Assert.Equal(2, after.ExpendedUses.GetValueOrDefault(CharacterStats.SpellSlotId(1)));
        var again = Rests.ShortRest(afterStats, new ThenTen()).Sheet;
        Assert.Equal(1, again.ExpendedUses.GetValueOrDefault(CharacterStats.SpellSlotId(3)));
        Assert.Equal(0, Rests.LongRest(afterStats).Sheet.ExpendedUses.GetValueOrDefault(CharacterStats.NaturalRecoverySlotsId));
    }

    [Fact]
    public void NaturesWard_GivesPoisonImmunity_AndTheLandsResistance()
    {
        var temperate = Stats(Druid(10));
        Assert.Contains(Condition.Poisoned, temperate.ConditionImmunities);
        Assert.Contains(DamageType.Lightning, temperate.Resistances);
        var tropical = Stats(Druid(10, ("class.druid.land", "tropical")));
        Assert.Contains(DamageType.Poison, tropical.Resistances);
        Assert.DoesNotContain(DamageType.Lightning, tropical.Resistances);
        Assert.Empty(Stats(Druid(9)).ConditionImmunities);
    }

    [Fact]
    public void PrimalStrike_AddsD8_OnABeastAttack_AndLandsAidGrowsToThreeDice()
    {
        var fight = Start(Druid(7, ("class.druid.elementalFury", "primal-strike")), "zombie", CombatRange.Melee);
        fight.UseAbility("wild-shape", new AbilityUse(Option: "wolf"));
        fight.Attack(fight.AttacksOf(fight.Player)[0].Id, fight.Enemies[0].Id);
        Assert.Contains("Attaques primitives", Text(fight));

        var aid = Start(Druid(10), "zombie", CombatRange.Near);
        aid.LandsAid(aid.Enemies[0].Id);
        Assert.Contains("3d6", Text(aid));
    }
}
