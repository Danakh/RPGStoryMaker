using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Localization;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Tests.Classes;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Level 6 spells. No character reaches a level 6 spell slot yet (level cap 10, highest slots at 9): they are cast from
/// Spell Scrolls, with the ability check a scroll of a spell beyond the reader's slots asks (DC 16, the first die after
/// the initiative rolls: a 20). Elora: Wizard INT 18 (spell attack +7, DC 15). Mira: Cleric WIS 18 (spell attack +7, DC 15).
/// Brin: Druid WIS 17 (DC 14). Ogre: STR 19, DEX 8 (-1), CON 16 (+3), WIS 7 (-2), no saving throw proficiencies.
/// </summary>
public class Level6SpellTests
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

    /// <summary>The scripted dice, then 10 (or the die's maximum when lower) for every later roll.</summary>
    private sealed class ThenTen(int[] dice) : IRandomSource
    {
        private readonly ScriptedRandomSource _scripted = new(dice);
        private int _used;

        public int NextInt(int minInclusive, int maxInclusive) =>
            _used++ < dice.Length ? _scripted.NextInt(minInclusive, maxInclusive) : Math.Clamp(10, minInclusive, maxInclusive);
    }

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static IEnumerable<int> Repeat(int value, int count) => Enumerable.Repeat(value, count);

    private static int[] Dice(params IEnumerable<int>[] parts) => [.. parts.SelectMany(p => p)];

    [Fact]
    public void TheLevel6Spells_AreInTheCatalog()
    {
        var level6 = Catalog.Spells.Values.Where(s => s.Level == 6).ToList();
        Assert.Equal(31, level6.Count);
        Assert.Contains(level6, s => s.Id is "heal");
        Assert.Contains(level6, s => s.Id is "harm");
        Assert.Equal(["cleric"], Catalog.Spells["blade-barrier"].Lists);
        Assert.Equal(["druid"], Catalog.Spells["conjure-fey"].Lists);
        Assert.Equal(("Vision suprême", "True Seeing"), (Catalog.Spells["true-seeing"].Name.French, Catalog.Spells["true-seeing"].Name.English));
        Assert.Equal(SpellCastingTime.Minute, Catalog.Spells["magic-jar"].CastingTime);
        Assert.Equal(SpellCastingTime.TenMinutes, Catalog.Spells["heroes-feast"].CastingTime);
        Assert.True(Catalog.Spells["forbiddance"].Ritual);
        Assert.True(Catalog.Spells["instant-summons"].Ritual);
        // The narrative ones have no engine effect.
        Assert.All(new[] { "contingency", "create-undead", "find-the-path", "forbiddance", "guards-and-wards", "heroes-feast", "instant-summons",
            "magic-jar", "move-earth", "planar-ally", "programmed-illusion", "transport-via-plants", "wind-walk", "word-of-recall" },
            id => Assert.Null(Catalog.Spells[id].Effect));
        // Every spell has its scroll.
        Assert.All(level6, s => Assert.True(Catalog.Items.ContainsKey(Crafting.ScrollId(s.Id))));
    }

    [Fact]
    public void BladeBarrier_HitsEveryCreatureAtTheTargetsRange_LingeringThere()
    {
        var fight = Start(Mira("blade-barrier"), [new EnemyGroup("ogre", 2, CombatRange.Melee)], Dice([20, 1, 1], [20], Repeat(3, 6), [2, 19]));
        fight.CastSpell("blade-barrier", fight.Enemies[0].Id, scroll: true);

        Assert.Equal([Ogre - 18, Ogre - 9], fight.Enemies.Select(e => e.HitPoints));
        var area = Assert.Single(fight.LingeringAreas);
        Assert.Equal(("6d10", "blade-barrier", CombatRange.Melee), (area.Damage, area.SpellId, area.Band));
    }

    [Fact]
    public void ChainLightning_ChainsToTheNearestOtherEnemies()
    {
        var groups = new[] { new EnemyGroup("ogre", 1, CombatRange.Melee), new EnemyGroup("ogre", 1, CombatRange.Near), new EnemyGroup("ogre", 1, CombatRange.Far) };
        // Initiative, scroll check (20), 10d8 (2 each = 20), saves: fail, fail, success.
        var fight = Start(Elora("chain-lightning"), groups, Dice([20, 1, 1, 1], [20], Repeat(2, 10), [2, 2, 19]));
        fight.CastSpell("chain-lightning", fight.Enemies[0].Id, scroll: true);

        Assert.Equal([Ogre - 20, Ogre - 20, Ogre - 10], fight.Enemies.Select(e => e.HitPoints));
    }

    [Fact]
    public void CircleOfDeath_HitsEveryCreatureAtTheTargetsRange_HalfOnASuccess()
    {
        var fight = Start(Elora("circle-of-death"), [new EnemyGroup("ogre", 2, CombatRange.Near)], Dice([20, 1, 1], [20], Repeat(3, 8), [2, 12]));
        fight.CastSpell("circle-of-death", fight.Enemies[0].Id, scroll: true);

        Assert.Equal([Ogre - 24, Ogre - 12], fight.Enemies.Select(e => e.HitPoints));
    }

    [Fact]
    public void ConjureFey_Strikes_ThenAttacksAgainAsABonusAction()
    {
        var fight = Start(Brin("conjure-fey"), [new EnemyGroup("ogre", 1, CombatRange.Far)], Dice([20, 1], [20], [15], Repeat(4, 3)));
        fight.CastSpell("conjure-fey", fight.Enemies[0].Id, scroll: true);

        // 3d12 (4 each = 12) + 3 (WIS modifier).
        Assert.Equal(Ogre - 15, fight.Enemies[0].HitPoints);
        Assert.Contains("conjure-fey", fight.ResultingSheet.ActiveSpells);

        while (fight.Current != fight.Player)
            fight.EndTurn();
        Assert.Null(fight.CanSpiritualWeapon(null));
        fight.SpiritualWeapon(null);
        Assert.True(fight.Enemies[0].HitPoints < Ogre - 15);
        Assert.True(fight.Player.BonusActionUsed);
    }

    [Fact]
    public void Disintegrate_DealsTenDSixPlusForty_NoDamageOnASuccess()
    {
        // The damage dice come before the save, like every other save spell: 10d6 (2 each = 20) + 40 = 60.
        var failed = Start(Elora("disintegrate"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(2, 10), [2]));
        failed.CastSpell("disintegrate", failed.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 60, failed.Enemies[0].HitPoints);

        var saved = Start(Elora("disintegrate"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(2, 10), [19]));
        saved.CastSpell("disintegrate", saved.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre, saved.Enemies[0].HitPoints);
    }

    [Fact]
    public void Eyebite_FrightensAndSendsFleeing_WithinSixtyFeet()
    {
        var fight = Start(Elora("eyebite"), [new EnemyGroup("ogre", 1, CombatRange.Far)], Dice([20, 1], [20], [2]));
        fight.CastSpell("eyebite", fight.Enemies[0].Id, scroll: true);

        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Frightened));
        Assert.True(fight.Enemies[0].Fleeing);
    }

    [Fact]
    public void FleshToStone_Restrains_ThenPetrifiesOnAFailedRepeat()
    {
        var fight = Start(Elora("flesh-to-stone"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [2]));
        fight.CastSpell("flesh-to-stone", fight.Enemies[0].Id, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Restrained));

        // The repeated save defaults to a roll of 10 (CON +3 = 13), below DC 15: it fails and turns Restrained into Petrified.
        fight.EndTurn();
        Assert.False(fight.Enemies[0].Conditions.Has(Condition.Restrained), Text(fight));
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Petrified), Text(fight));
    }

    [Fact]
    public void Harm_DealsFourteenDSix_AndReducesTheHitPointMaximumByTheSameAmount()
    {
        var fight = Start(Mira("harm"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [2], Repeat(3, 14)));
        fight.CastSpell("harm", fight.Enemies[0].Id, scroll: true);

        Assert.Equal(Ogre - 42, fight.Enemies[0].HitPoints);
        Assert.Equal(Ogre - 42, fight.Enemies[0].MaxHitPoints);
    }

    [Fact]
    public void Heal_Restores70HitPoints_AndEndsBlindedDeafenedAndPoisoned()
    {
        var mira = Mira("heal") with { CurrentHitPoints = 3 };
        // Poisoned gives Disadvantage on the scroll's ability check: two 20s keep the roll high despite it.
        var fight = Start(mira, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20, 20]));
        fight.Player.Conditions = fight.Player.Conditions.With(Condition.Blinded).With(Condition.Deafened).With(Condition.Poisoned);
        fight.CastSpell("heal", null, scroll: true);

        Assert.Equal(Math.Min(fight.Player.MaxHitPoints, 3 + 70), fight.Player.HitPoints);
        Assert.False(fight.Player.Conditions.Has(Condition.Blinded));
        Assert.False(fight.Player.Conditions.Has(Condition.Deafened));
        Assert.False(fight.Player.Conditions.Has(Condition.Poisoned));
    }

    [Fact]
    public void IrresistibleDance_Charms_AndGivesAdvantageToAttacksAgainstTheDancer()
    {
        var fight = Start(Elora("irresistible-dance"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [2]));
        fight.CastSpell("irresistible-dance", fight.Enemies[0].Id, scroll: true);

        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Charmed));
        Assert.True(fight.Enemies[0].Shining);
        Assert.Contains("irresistible-dance", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void GlobeOfInvulnerability_BlocksAMonstersSpellOfLevelFiveOrLower()
    {
        var fight = Start(Elora("globe-of-invulnerability"), [new EnemyGroup("mage", 1, CombatRange.Near)], Dice([20, 1], [20]));
        // The mage's Reaction already used: no Counterspell (Protective Magic) against the globe.
        fight.Enemies[0].ReactionUsed = true;
        fight.CastSpell("globe-of-invulnerability", null, scroll: true);
        Assert.Contains("globe-of-invulnerability", fight.ResultingSheet.ActiveSpells);

        int before = fight.Player.HitPoints;
        fight.MonsterCastSpell(fight.Enemies[0], Catalog.Monsters["mage"].Spells.Single(s => s.Spell == "cone-of-cold"), fight.Player);
        Assert.Equal(before, fight.Player.HitPoints);
        Assert.False(fight.Player.Conditions.Has(Condition.Blinded));
    }

    [Fact]
    public void MassSuggestion_CharmsAnEnemyWithinSixtyFeet()
    {
        var fight = Start(Elora("mass-suggestion"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20], [2]));
        fight.CastSpell("mass-suggestion", null, scroll: true);

        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Charmed));
    }

    [Fact]
    public void Sunbeam_ReachesEveryEnemyWithinSixtyFeet_BlindingOnAFailure()
    {
        var groups = new[] { new EnemyGroup("ogre", 1, CombatRange.Near), new EnemyGroup("ogre", 1, CombatRange.Far) };
        var fight = Start(Mira("sunbeam"), groups, Dice([20, 1, 1], [20], Repeat(4, 6), [2, 12]));
        fight.CastSpell("sunbeam", null, scroll: true);

        Assert.Equal([Ogre - 24, Ogre - 12], fight.Enemies.Select(e => e.HitPoints));
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Blinded));
        Assert.False(fight.Enemies[1].Conditions.Has(Condition.Blinded));
    }

    [Fact]
    public void TrueSeeing_RemovesTheDisadvantageOfAttackingAnInvisibleTarget()
    {
        var fight = Start(Elora("true-seeing"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], Dice([20, 1], [20]));
        fight.Enemies[0].Conditions = fight.Enemies[0].Conditions.With(Condition.Invisible);
        var option = new AttackOption
        {
            Id = "test",
            Name = LocalizedText.Invariant("Test"),
            Melee = true,
            BuildTest = () => new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Strength)),
            DamageBonus = 0,
            DamageType = DamageType.Bludgeoning,
        };
        Assert.Contains(fight.BuildAttack(fight.Player, option, fight.Enemies[0], CombatRange.Melee).AdvantageSources, a => a.Mode == RollMode.Disadvantage);

        fight.CastSpell("true-seeing", null, scroll: true);
        Assert.DoesNotContain(fight.BuildAttack(fight.Player, option, fight.Enemies[0], CombatRange.Melee).AdvantageSources, a => a.Mode == RollMode.Disadvantage);
    }

    [Fact]
    public void WallOfIce_DealsTenDSix_LingeringAsAFrigidSheet()
    {
        var fight = Start(Elora("wall-of-ice"), [new EnemyGroup("ogre", 1, CombatRange.Melee)], Dice([20, 1], [20], Repeat(3, 10), [2]));
        fight.CastSpell("wall-of-ice", fight.Enemies[0].Id, scroll: true);

        Assert.Equal(Ogre - 30, fight.Enemies[0].HitPoints);
        var area = Assert.Single(fight.LingeringAreas);
        Assert.Equal(("10d6", "wall-of-ice", CombatRange.Melee), (area.Damage, area.SpellId, area.Band));
    }

    [Fact]
    public void WallOfThorns_DealsSevenDEight_LingeringOnTheGround()
    {
        var fight = Start(Brin("wall-of-thorns"), [new EnemyGroup("ogre", 1, CombatRange.Melee)], Dice([20, 1], [20], Repeat(3, 7), [2]));
        fight.CastSpell("wall-of-thorns", fight.Enemies[0].Id, scroll: true);

        Assert.Equal(Ogre - 21, fight.Enemies[0].HitPoints);
        var area = Assert.Single(fight.LingeringAreas);
        Assert.Equal(("7d8", "wall-of-thorns", CombatRange.Melee), (area.Damage, area.SpellId, area.Band));
    }
}
