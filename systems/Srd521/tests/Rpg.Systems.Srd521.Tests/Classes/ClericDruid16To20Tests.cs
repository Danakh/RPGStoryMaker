using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Features;

namespace Rpg.Systems.Srd521.Tests.Classes;

/// <summary>Cleric (Life Domain) and Druid (Circle of the Land) levels 16 to 20: the last tranche, up to the level 20 capstone.</summary>
public class ClericDruid16To20Tests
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
    public void LevelUp_From15To20_KeepsTheCharacterComplete_AndStopsAtTheCap(string classId)
    {
        var sheet = classId == "cleric" ? Cleric(15) : Druid(15);
        for (int level = 16; level <= 20; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = Builds.AtLevel(raised, level, Catalog);
            Stats(sheet);
        }
        int cap = Advancement.LevelCap(Catalog.Classes[classId]);
        Assert.Equal(20, cap);
        Assert.Equal(cap, Advancement.Apply(sheet with { Experience = 1000000 }, Catalog).Sheet.Level);
    }

    [Fact]
    public void Cleric_Table_FollowsTheClassTable_AtLevels16To20()
    {
        int Prepared(CharacterStats s) => s.Spells.Count(x => !x.Spell.IsCantrip && x.Source.English != "Life Domain");
        var fifteen = Stats(Cleric(15));
        var sixteen = Stats(Cleric(16));
        // Level 16 is Ability Score Improvement only: no change to slots or prepared spells.
        Assert.Equal(fifteen.SpellSlots.Select(s => s.Maximum), sixteen.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(Prepared(fifteen), Prepared(sixteen));

        var seventeen = Stats(Cleric(17));
        Assert.Equal([4, 3, 3, 3, 2, 1, 1, 1, 1], seventeen.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(Prepared(sixteen) + 1, Prepared(seventeen));
        Assert.NotNull(seventeen.SupremeHealingSource); // Life Domain, level 17

        var eighteen = Stats(Cleric(18));
        Assert.Equal([4, 3, 3, 3, 3, 1, 1, 1, 1], eighteen.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(4, eighteen.ChannelDivinity!.Maximum);
        Assert.Equal(Prepared(seventeen) + 1, Prepared(eighteen));

        var nineteen = Stats(Cleric(19, ("class.cleric.feat19", "boon-of-fate"), ("class.cleric.feat19/feat.boonOfFate.increase", "Wisdom")));
        Assert.Equal([4, 3, 3, 3, 3, 2, 1, 1, 1], nineteen.SpellSlots.Select(s => s.Maximum));
        Assert.NotNull(nineteen.BoonOfFate);

        var twenty = Stats(Cleric(20, ("class.cleric.feat19", "boon-of-fate"), ("class.cleric.feat19/feat.boonOfFate.increase", "Wisdom")));
        Assert.Equal([4, 3, 3, 3, 3, 2, 2, 1, 1], twenty.SpellSlots.Select(s => s.Maximum));
    }

    [Fact]
    public void Druid_Table_FollowsTheClassTable_AtLevels16To20()
    {
        int Prepared(CharacterStats s) => s.Spells.Count(x => !x.Spell.IsCantrip && x.Source.English != "Circle of the Land");
        var fifteen = Stats(Druid(15));
        var sixteen = Stats(Druid(16));
        Assert.Equal(fifteen.SpellSlots.Select(s => s.Maximum), sixteen.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(Prepared(fifteen), Prepared(sixteen));
        Assert.Equal(3, sixteen.WildShape!.Maximum);

        var seventeen = Stats(Druid(17));
        Assert.Equal([4, 3, 3, 3, 2, 1, 1, 1, 1], seventeen.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(Prepared(sixteen) + 1, Prepared(seventeen));
        Assert.Equal(4, seventeen.WildShape!.Maximum); // Wild Shape's third increase

        var eighteen = Stats(Druid(18));
        Assert.Equal([4, 3, 3, 3, 3, 1, 1, 1, 1], eighteen.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(Prepared(seventeen) + 1, Prepared(eighteen));
        Assert.NotNull(eighteen.BeastSpellsSource);

        var nineteen = Stats(Druid(19, ("class.druid.feat19", "boon-of-dimensional-travel"), ("class.druid.feat19/feat.boonOfDimensionalTravel.increase", "Wisdom")));
        Assert.Equal([4, 3, 3, 3, 3, 2, 1, 1, 1], nineteen.SpellSlots.Select(s => s.Maximum));

        var twenty = Stats(Druid(20, ("class.druid.feat19", "boon-of-dimensional-travel"), ("class.druid.feat19/feat.boonOfDimensionalTravel.increase", "Wisdom")));
        Assert.Equal([4, 3, 3, 3, 3, 2, 2, 1, 1], twenty.SpellSlots.Select(s => s.Maximum));
        Assert.NotNull(twenty.EvergreenWildShapeSource);
        Assert.NotNull(twenty.NatureMagician);
    }

    [Fact]
    public void EpicBoon_PendingAtLevel19_AndResolved_ForBothClasses()
    {
        // A sheet built up to level 18 (every earlier choice resolved), then raised to 19 without resolving its own choices.
        var clericRaised = Advancement.Apply(Cleric(18) with { Experience = Advancement.ExperienceThresholds[18] }, Catalog).Sheet;
        Assert.Equal(19, clericRaised.Level);
        Assert.Contains(CharacterEvaluator.Evaluate(clericRaised, Catalog).PendingChoices, c => c.ChoiceId == "class.cleric.feat19");
        var cleric = Stats(Cleric(19, ("class.cleric.feat19", "boon-of-fate"), ("class.cleric.feat19/feat.boonOfFate.increase", "Wisdom")));
        Assert.NotNull(cleric.BoonOfFate);

        var druidRaised = Advancement.Apply(Druid(18) with { Experience = Advancement.ExperienceThresholds[18] }, Catalog).Sheet;
        Assert.Equal(19, druidRaised.Level);
        Assert.Contains(CharacterEvaluator.Evaluate(druidRaised, Catalog).PendingChoices, c => c.ChoiceId == "class.druid.feat19");
        var druid = Stats(Druid(19, ("class.druid.feat19", "boon-of-dimensional-travel"), ("class.druid.feat19/feat.boonOfDimensionalTravel.increase", "Wisdom")));
        Assert.Contains(druid.Spells, s => s.Spell.Id == "misty-step"); // Boon of Dimensional Travel's Blink Steps, at will
    }

    [Fact]
    public void SupremeHealing_MaxesTheHealingDiceOfASpell()
    {
        var sheet = Cleric(17);
        var fight = Start(sheet, "zombie", CombatRange.Melee);
        fight.Player.HitPoints -= 10;
        int before = fight.Player.HitPoints;
        fight.CastSpell("cure-wounds", fight.Player.Id);
        Assert.Contains("(max)", Text(fight));
        var cureWounds = Stats(sheet).Spells.Single(s => s.Spell.Id == "cure-wounds");
        int wisdom = Stats(sheet).AbilityModifier(Ability.Wisdom);
        // Cast with the lowest slot available (level 1): Disciple of Life (Life Domain) adds 2 + the slot's level.
        int maxHeal = cureWounds.Spell.Effect is SpellHealEffect heal ? DiceExpression.Parse(heal.Dice).Maximum + wisdom + (2 + 1) : 0;
        Assert.Equal(Math.Min(before + maxHeal, fight.Player.MaxHitPoints), fight.Player.HitPoints);
    }

    [Fact]
    public void SupremeHealing_MaxesTheHealingDiceOfASpell_OutsideFights()
    {
        var sheet = Cleric(17);
        var stats = Stats(sheet);
        var cleric = (Rpg.Systems.Srd521.Game.Srd521PlayerCharacter)Rpg.Systems.Srd521.Game.Srd521GameRules.Instance.CreateCharacter(sheet with { CurrentHitPoints = 1 });
        var cast = GmAction.Create(Rpg.Systems.Srd521.Game.Srd521GameRules.CastSpell, new { spell = "Cure Wounds", target = "soi-même", mode = "normal" });
        Assert.IsType<GmRollRequired>(cleric.Apply(cast));
        var resolution = cleric.Roll(cast, new MinDice());
        Assert.Contains("(max)", resolution.Detail.English);
        var heal = (SpellHealEffect)Catalog.Spells["cure-wounds"].Effect!;
        // The lowest slot (level 1): Disciple of Life adds 2 + 1; Blessed Healer gives nothing for a spell on oneself.
        int maxHeal = DiceExpression.Parse(heal.Dice).Maximum + stats.AbilityModifier(Ability.Wisdom) + 3;
        Assert.Equal(Math.Min(1 + maxHeal, stats.MaxHitPoints), cleric.Sheet.CurrentHitPoints);
    }

    /// <summary>Every roll comes back as the minimum, to contrast with Supreme Healing's maximum.</summary>
    private sealed class MinDice : IRandomSource
    {
        public int NextInt(int minInclusive, int maxInclusive) => minInclusive;
    }

    [Fact]
    public void SupremeHealing_MaxesDivineSparksHealing_ButNotItsDamage()
    {
        var sheet = Cleric(18); // Divine Spark rolls 4d8 from Cleric level 18
        int wisdom = Stats(sheet).AbilityModifier(Ability.Wisdom);

        var heal = Fight.Start(Catalog, sheet, [new EnemyGroup("zombie", 1, CombatRange.Near)], new MinDice());
        heal.Player.HitPoints -= 10;
        int before = heal.Player.HitPoints;
        heal.DivineSpark(null);
        // 4d8 (level 18+) maxed by Supreme Healing: 32 + Wisdom, even though every other roll is scripted to the minimum.
        Assert.Equal(Math.Min(before + 32 + wisdom, heal.Player.MaxHitPoints), heal.Player.HitPoints);

        var damage = Fight.Start(Catalog, sheet, [new EnemyGroup("zombie", 1, CombatRange.Near)], new MinDice());
        damage.DivineSpark(damage.Enemies[0].Id);
        // Damage keeps rolling normally (not maxed by Supreme Healing): 4d8 at the minimum (1 each) = 4 + Wisdom,
        // well under the maxed 32 + Wisdom (a successful save would halve it further).
        Assert.True(damage.Enemies[0].HitPoints >= damage.Enemies[0].MaxHitPoints - (4 + wisdom));
    }

    [Fact]
    public void BeastSpells_LetsADruidCastASpell_WhileShapeShifted()
    {
        var sheet = Druid(18);
        var fight = Start(sheet, "zombie", CombatRange.Melee);
        fight.UseAbility("wild-shape", new AbilityUse(Option: "wolf"));
        Assert.NotNull(fight.Player.WildShapeForm);
        Assert.Null(Record.Exception(() => fight.CastSpell("druidcraft"))); // a cantrip, no slot, no target needed
        Assert.NotNull(fight.Player.WildShapeForm); // casting does not end the Wild Shape form
    }

    [Fact]
    public void BeastSpells_Absent_StillForbidsCastingInWildShape()
    {
        var sheet = Druid(15); // no Beast Spells yet
        var fight = Start(sheet, "zombie", CombatRange.Melee);
        fight.UseAbility("wild-shape", new AbilityUse(Option: "wolf"));
        Assert.Throws<Rpg.Localization.LocalizedException>(() => fight.CastSpell("druidcraft"));
    }

    [Fact]
    public void EvergreenWildShape_RegainsAUse_AtTheStartOfAFight_WhenNoneIsLeft()
    {
        var sheet = Druid(20, ("class.druid.feat19", "boon-of-dimensional-travel"), ("class.druid.feat19/feat.boonOfDimensionalTravel.increase", "Wisdom"));
        var maximum = Stats(sheet).WildShape!.Maximum;
        var exhausted = sheet.WithExpendedUse(CharacterStats.WildShapeId, maximum);
        Assert.Equal(0, Stats(exhausted).RemainingUses(Stats(exhausted).WildShape!));
        var fight = Start(exhausted, "zombie", CombatRange.Melee);
        Assert.Equal(1, fight.RemainingWildShapes);
        Assert.Contains("Forme sauvage immarcescible", Text(fight));
    }

    [Fact]
    public void NatureMagician_ConvertsWildShapeUses_IntoASpellSlot_OncePerLongRest()
    {
        var sheet = Druid(20, ("class.druid.feat19", "boon-of-dimensional-travel"), ("class.druid.feat19/feat.boonOfDimensionalTravel.increase", "Wisdom"));
        var fight = Start(sheet, "zombie", CombatRange.Melee);
        int wildShapesBefore = fight.RemainingWildShapes;
        int slot4Before = fight.Stats().RemainingSlots(4);

        Assert.Null(fight.CanNatureMagician("2"));
        fight.NatureMagician("2");
        Assert.Equal(wildShapesBefore - 2, fight.RemainingWildShapes);
        Assert.Equal(slot4Before + 1, fight.Stats().RemainingSlots(4));
        Assert.Contains("Mage de dame Nature", Text(fight));

        // Once per Long Rest.
        Assert.NotNull(fight.CanNatureMagician("1"));
    }

    [Fact]
    public void GreaterDivineIntervention_LeavesTheBaseDivineInterventionFeature_Unchanged()
    {
        // Intervention divine suprême (level 20) only adds a narrated Wish option: the engine's Divine Intervention still
        // casts a level 5 or lower Cleric spell for free, once per Long Rest, exactly like at level 10.
        var sheet = Cleric(20, ("class.cleric.feat19", "boon-of-fate"), ("class.cleric.feat19/feat.boonOfFate.increase", "Wisdom"));
        var fight = Start(sheet, "zombie", CombatRange.Near);
        var id = fight.Enemies[0].Id;
        Assert.Null(fight.CanUseAbility("divine-intervention", new AbilityUse(Option: "flame-strike") { EnemyId = id }));
        fight.UseAbility("divine-intervention", new AbilityUse(Option: "flame-strike") { EnemyId = id });
        Assert.Equal(0, fight.Stats().RemainingUses(fight.Stats().DivineIntervention!));
        Assert.NotNull(fight.CanUseAbility("divine-intervention", new AbilityUse(Option: "flame-strike") { EnemyId = id }));
    }
}
