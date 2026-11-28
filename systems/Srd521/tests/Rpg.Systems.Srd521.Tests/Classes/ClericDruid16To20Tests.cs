using Rpg.Core.Dice;
using Rpg.Game.Rules;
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

    [Fact]
    public void Cleric_LevelUp_From15To20_KeepsTheCharacterComplete_AndStopsAtTheCap()
    {
        var sheet = Cleric(15);
        for (int level = 16; level <= 20; level++)
        {
            var (raised, note) = Advancement.Apply(sheet with { Experience = Advancement.ExperienceThresholds[level - 1] }, Catalog);
            Assert.Equal(level, raised.Level);
            Assert.NotNull(note);
            sheet = Builds.AtLevel(raised, level, Catalog);
            Stats(sheet);
        }
        int cap = Advancement.LevelCap(Catalog.Classes["cleric"]);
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
    public void Cleric_EpicBoon_PendingAtLevel19_AndResolved()
    {
        // A sheet built up to level 18 (every earlier choice resolved), then raised to 19 without resolving its own choices.
        var raised = Advancement.Apply(Cleric(18) with { Experience = Advancement.ExperienceThresholds[18] }, Catalog).Sheet;
        Assert.Equal(19, raised.Level);
        Assert.Contains(CharacterEvaluator.Evaluate(raised, Catalog).PendingChoices, c => c.ChoiceId == "class.cleric.feat19");
        var cleric = Stats(Cleric(19, ("class.cleric.feat19", "boon-of-fate"), ("class.cleric.feat19/feat.boonOfFate.increase", "Wisdom")));
        Assert.NotNull(cleric.BoonOfFate);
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
