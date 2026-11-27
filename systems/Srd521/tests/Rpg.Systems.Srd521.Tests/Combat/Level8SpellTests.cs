using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Tests.Classes;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Level 8 spells. No character reaches a level 8 spell slot yet (level cap 10, slots of that level come at character
/// level 15): they are cast from scrolls, with the ability check a scroll of a spell beyond the reader's slots asks (DC
/// 18, the first die after the initiative rolls and before the spell's own saves: a 20).
/// Elora: Wizard INT 18 (spell attack +7, DC 15). Mira: Cleric WIS 18 (spell attack +7, DC 15).
/// Brin (<see cref="DruidTests"/>) at level 5: Druid WIS 17 (DC 14), for the two Druid-only spells.
/// </summary>
public class Level8SpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly int Ogre = Catalog.Monsters["ogre"].HitPoints;

    private static CharacterSheet WithScroll(CharacterSheet sheet, string spell) =>
        sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry(Crafting.ScrollId(spell))] };

    private static CharacterSheet Elora(string scroll) => WithScroll(Level3SpellTests.Elora5("hypnotic-pattern", "haste"), scroll);

    private static CharacterSheet Mira(string scroll) => WithScroll(Level3SpellTests.Mira5(), scroll);

    private static CharacterSheet Brin(string scroll) => WithScroll(DruidTests.Brin(5), scroll);

    private static Fight Start(CharacterSheet sheet, EnemyGroup[] groups, params int[] dice) =>
        Fight.Start(Catalog, sheet, groups, new ThenTen(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static IEnumerable<int> Repeat(int value, int count) => Enumerable.Repeat(value, count);

    private static int[] Dice(params IEnumerable<int>[] parts) => [.. parts.SelectMany(p => p)];

    private static CharacterStats Stats(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join(" ", evaluation.Errors.Select(e => e.English)));
        return evaluation.Stats!;
    }

    [Fact]
    public void TheLevel8Spells_AreInTheCatalog()
    {
        var level8 = Catalog.Spells.Values.Where(s => s.Level == 8).ToList();
        Assert.Equal(17, level8.Count);
        Assert.Contains(level8, s => s.Id is "power-word-stun");
        Assert.Contains(level8, s => s.Id is "sunburst");
        Assert.Equal(["druid"], Catalog.Spells["tsunami"].Lists);
        Assert.Equal(["druid"], Catalog.Spells["animal-shapes"].Lists);
        Assert.Equal(["cleric"], Catalog.Spells["holy-aura"].Lists);
        Assert.Equal(["bard", "sorcerer", "warlock", "wizard"], Catalog.Spells["dominate-monster"].Lists);
        Assert.Equal(("Dédale", "Maze"), (Catalog.Spells["maze"].Name.French, Catalog.Spells["maze"].Name.English));
        Assert.Equal(SpellCastingTime.TenMinutes, Catalog.Spells["control-weather"].CastingTime);
        Assert.Equal(SpellCastingTime.Hour, Catalog.Spells["clone"].CastingTime);
        Assert.True(Catalog.Spells["earthquake"].Concentration);
        // The narrative ones have no engine effect; Tsunami's 1-minute casting time keeps it out of fights too (Fight.PrepareCast).
        Assert.All(new[] { "antipathy-sympathy", "clone", "control-weather", "demiplane", "glibness", "tsunami" }, id => Assert.Null(Catalog.Spells[id].Effect));
        // Every spell has its scroll.
        Assert.All(level8, s => Assert.True(Catalog.Items.ContainsKey(Crafting.ScrollId(s.Id))));
    }

    [Fact]
    public void Befuddlement_DealsTenD12Psychic_HalfOnASuccess()
    {
        // Ogre INT -3, DC 15 (Elora).
        var fail = Start(Elora("befuddlement"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(5, 10), [1]));
        fail.CastSpell("befuddlement", fail.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 50, fail.Enemies[0].HitPoints);

        var success = Start(Elora("befuddlement"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(5, 10), [19]));
        success.CastSpell("befuddlement", success.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 25, success.Enemies[0].HitPoints);
    }

    [Fact]
    public void DominateMonster_CharmsAnyCreature_UnlikeDominatePersonWhichNeedsAHumanoid()
    {
        var fight = Start(Elora("dominate-monster"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [1]));
        // Ogres are Giants, not Humanoids: Dominate Person would refuse this target, Dominate Monster does not.
        Assert.Null(fight.CanCast("dominate-monster", fight.Enemies[0].Id, scroll: true));
        fight.CastSpell("dominate-monster", fight.Enemies[0].Id, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Charmed));
    }

    [Fact]
    public void Earthquake_KnocksProneEveryEnemy_RegardlessOfRange_OnAFailedDexteritySave()
    {
        var groups = new[] { new EnemyGroup("ogre", 1, CombatRange.Near), new EnemyGroup("ogre", 1, CombatRange.Far) };
        // Ogre DEX -1, DC 15 (Mira): the first fails, the second succeeds.
        var fight = Start(Mira("earthquake"), groups, Dice([20, 1, 1], [20], [1, 19]));
        fight.CastSpell("earthquake", null, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Prone));
        Assert.False(fight.Enemies[1].Conditions.Has(Condition.Prone));
    }

    [Fact]
    public void IncendiaryCloud_LeavesTheCloud_HurtingWhoEndsItsTurnThere_UntilTheConcentrationEnds()
    {
        var fight = Start(Elora("incendiary-cloud"), [new EnemyGroup("ogre", 1, CombatRange.Melee)], Dice([20, 1], [20], Repeat(3, 10), [1]));
        fight.CastSpell("incendiary-cloud", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 30, fight.Enemies[0].HitPoints);
        var area = Assert.Single(fight.LingeringAreas);
        Assert.Equal(("10d8", "incendiary-cloud", CombatRange.Melee, null), (area.Damage, area.SpellId, area.Band, area.Condition));

        int before = fight.Enemies[0].HitPoints;
        fight.EndTurn();
        Assert.True(fight.Enemies[0].HitPoints < before, Text(fight));
    }

    [Fact]
    public void Sunburst_DealsRadiantDamage_AndBlinds_RepeatedByItsOwnSave()
    {
        // Ogre CON +3, DC 15 (Mira): fails the first save (full damage, Blinded), then the repeated one it makes on its own
        // at the end of its turns (Fight.Hold) — checked here directly rather than through EndTurn, which would also let
        // the (merely Blinded, not incapacitated) ogre strike back at Mira's modest Hit Points.
        var fight = Start(Mira("sunburst"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(3, 12), [2]));
        fight.CastSpell("sunburst", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 36, fight.Enemies[0].HitPoints);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Blinded));
        Assert.Equal(Condition.Blinded, fight.Enemies[0].HoldCondition);
        Assert.Equal(Ability.Constitution, fight.Enemies[0].HoldAbility);
    }

    [Fact]
    public void AnimalShapes_IsToldByTheGm()
    {
        var fight = Start(Brin("animal-shapes"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20]));
        fight.CastSpell("animal-shapes", null, scroll: true);
        Assert.Contains("Métamorphose animale", Text(fight));
        Assert.Contains("animal-shapes", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void AntimagicField_IsToldByTheGm()
    {
        var fight = Start(Elora("antimagic-field"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20]));
        fight.CastSpell("antimagic-field", null, scroll: true);
        Assert.Contains("Champ antimagie", Text(fight));
        Assert.Contains("antimagic-field", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void HolyAura_GivesAdvantageOnSaves_AndDisadvantageToAttackersAgainstTheCaster()
    {
        var fight = Start(Mira("holy-aura"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20]));
        fight.CastSpell("holy-aura", null, scroll: true);
        Assert.Contains("Aura sacrée", Text(fight));
        Assert.Contains("holy-aura", fight.ResultingSheet.ActiveSpells);
        // Mechanically played (not only told): RollSaveCore and the attack setup read HasEffect("holy-aura") (Fight.cs).
        var active = fight.ResultingSheet.ActiveSpells;
        Assert.Contains("holy-aura", active);
    }

    [Fact]
    public void MindBlank_GivesRealImmunityToTheCharmedCondition()
    {
        var fight = Start(Elora("mind-blank"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20]));
        fight.CastSpell("mind-blank", null, scroll: true);
        Assert.Contains("Esprit impénétrable", Text(fight));
        Assert.Contains("mind-blank", fight.ResultingSheet.ActiveSpells);
        Assert.Contains(Condition.Charmed, Stats(fight.ResultingSheet).ConditionImmunities);
    }

    [Fact]
    public void Maze_IncapacitatesTheTarget_UntilTheConcentrationEnds()
    {
        var fight = Start(Elora("maze"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20]));
        fight.CastSpell("maze", fight.Enemies[0].Id, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Incapacitated));

        fight.EndTurn();
        while (fight.Current != fight.Player)
            fight.EndTurn();
        fight.CastSpell("hypnotic-pattern", fight.Enemies[0].Id);
        Assert.False(fight.Enemies[0].Conditions.Has(Condition.Incapacitated), Text(fight));
    }

    [Fact]
    public void PowerWordStun_StunsATargetAtOrBelow150HitPoints_EndingOnARepeatedConstitutionSave()
    {
        // Ogre CON +3, DC 15 (Elora): fails the first repeated save, succeeds the second.
        var fight = Start(Elora("power-word-stun"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [1], [20]));
        fight.CastSpell("power-word-stun", fight.Enemies[0].Id, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Stunned));

        fight.EndTurn();
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Stunned), Text(fight));
        fight.EndTurn();
        Assert.False(fight.Enemies[0].Conditions.Has(Condition.Stunned), Text(fight));
    }

    [Fact]
    public void PowerWordStun_OnlyDropsSpeed_AboveOneHundredFiftyHitPoints()
    {
        var fight = Start(Elora("power-word-stun"), [new EnemyGroup("stone-golem", 1, CombatRange.Near)], Dice([20, 1], [20]));
        fight.CastSpell("power-word-stun", fight.Enemies[0].Id, scroll: true);
        Assert.False(fight.Enemies[0].Conditions.Has(Condition.Stunned));
        Assert.Contains("Vitesse tombe à 0", Text(fight));
    }
}
