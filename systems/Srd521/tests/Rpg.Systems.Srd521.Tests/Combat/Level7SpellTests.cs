using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Level 7 spells. No character reaches a level 7 spell slot yet (classes cap at level 10, but full casters only have slots up
/// to level 5 so far): they are cast from Spell Scrolls, with the ability check a scroll of a spell beyond the reader's slots
/// asks (DC 17 = 10 + the spell's level, the first die after the initiative rolls: a 20).
/// Elora: Wizard INT 18 (spell attack +7, DC 15). Mira: Cleric WIS 18 (spell attack +7, DC 15).
/// </summary>
public class Level7SpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly int Ogre = Catalog.Monsters["ogre"].HitPoints;

    private static CharacterSheet WithScroll(CharacterSheet sheet, string spell) =>
        sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry(Crafting.ScrollId(spell))] };

    private static CharacterSheet Elora(string scroll) => WithScroll(Level3SpellTests.Elora5("hypnotic-pattern", "haste"), scroll);

    private static CharacterSheet Mira(string scroll) => WithScroll(Level3SpellTests.Mira5(), scroll);

    /// <summary>At full Hit Points, regardless of what the sheet carried over from an earlier level.</summary>
    private static CharacterSheet AtFullHealth(CharacterSheet sheet) =>
        sheet with { CurrentHitPoints = CharacterEvaluator.Evaluate(sheet, Catalog).Stats!.MaxHitPoints };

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

    private static IEnumerable<int> Repeat(int value, int count) => Enumerable.Repeat(value, count);

    private static int[] Dice(params IEnumerable<int>[] parts) => [.. parts.SelectMany(p => p)];

    [Fact]
    public void TheLevel7Spells_AreInTheCatalog()
    {
        var level7 = Catalog.Spells.Values.Where(s => s.Level == 7).ToList();
        Assert.Equal(20, level7.Count);
        Assert.Contains(level7, s => s.Id is "resurrection");
        Assert.Equal(["bard", "wizard"], Catalog.Spells["arcane-sword"].Lists);
        Assert.Equal(["cleric"], Catalog.Spells["divine-word"].Lists);
        Assert.Equal(["bard", "cleric"], Catalog.Spells["resurrection"].Lists);
        Assert.Equal(SpellCastingTime.BonusAction, Catalog.Spells["divine-word"].CastingTime);
        Assert.Equal(SpellCastingTime.TwelveHours, Catalog.Spells["simulacrum"].CastingTime);
        Assert.Equal(("Doigt de mort", "Finger of Death"), (Catalog.Spells["finger-of-death"].Name.French, Catalog.Spells["finger-of-death"].Name.English));
        // The narrative ones have no engine effect.
        Assert.All(new[] { "magnificent-mansion", "mirage-arcane", "plane-shift", "project-image", "reverse-gravity", "sequester", "simulacrum", "symbol", "teleport" },
            id => Assert.Null(Catalog.Spells[id].Effect));
        // Every spell has its scroll.
        Assert.All(level7, s => Assert.True(Catalog.Items.ContainsKey(Crafting.ScrollId(s.Id))));
    }

    [Fact]
    public void ArcaneSword_StrikesInMelee_ThenAgainAsABonusAction()
    {
        // Initiative, scroll check (20), melee spell attack (15, hits AC 11), 4d12 (5 each = 20, +4 INT modifier).
        var fight = Start(Elora("arcane-sword"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [15], Repeat(5, 4)));
        fight.CastSpell("arcane-sword", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 24, fight.Enemies[0].HitPoints);
        Assert.Contains("arcane-sword", fight.ResultingSheet.ActiveSpells);

        while (fight.Current != fight.Player)
            fight.EndTurn();
        Assert.Null(fight.CanSpiritualWeapon(null));
        fight.SpiritualWeapon(null);
        Assert.True(fight.Enemies[0].HitPoints < Ogre - 24);
        Assert.True(fight.Player.BonusActionUsed);
    }

    [Fact]
    public void ConjureCelestial_HealsTheMostWoundedAlly_OrSearsTheNearestEnemy()
    {
        var mira = Mira("conjure-celestial") with { CurrentHitPoints = 5 };
        // 4d12 (4 each = 16) + 4 (WIS 18) = 20 Hit Points of healing light.
        var heal = Start(mira, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20], Repeat(4, 4)));
        heal.CastSpell("conjure-celestial", null, scroll: true);
        Assert.Equal(Math.Min(heal.Player.MaxHitPoints, 5 + 20), heal.Player.HitPoints);

        // Nobody is wounded: searing light on the nearest enemy, Dexterity save (2 fails against DC 15), 6d12 Radiant (5 each = 30).
        var burn = Start(AtFullHealth(Mira("conjure-celestial")), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [2], Repeat(5, 6)));
        burn.CastSpell("conjure-celestial", null, scroll: true);
        Assert.Equal(Ogre - 30, burn.Enemies[0].HitPoints);
    }

    [Fact]
    public void DelayedBlastFireball_DealsTwelveD6_HalfOnASuccess_ToTheGroup()
    {
        var groups = new[] { new EnemyGroup("ogre", 1, CombatRange.Near), new EnemyGroup("ogre", 1, CombatRange.Near) };
        // 12d6 (3 each = 36); the first ogre fails (CON +3, DC 15), the second succeeds.
        var fight = Start(Elora("delayed-blast-fireball"), groups, Dice([20, 1, 1], [20], Repeat(3, 12), [2, 19]));
        fight.CastSpell("delayed-blast-fireball", fight.Enemies[0].Id, scroll: true);
        Assert.Equal([Ogre - 36, Ogre - 18], fight.Enemies.Select(e => e.HitPoints));
    }

    [Fact]
    public void DivineWord_KillsAtLowHitPoints_AndBlindsDeafensAndStuns_AtTheHigherBands()
    {
        var kill = Start(Mira("divine-word"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)], Dice([20, 1], [20], [2]));
        kill.CastSpell("divine-word", kill.Enemies[0].Id, scroll: true);
        Assert.True(kill.Enemies[0].Dead);

        var stunned = Start(Mira("divine-word"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [2]));
        stunned.Enemies[0].HitPoints = 25;
        stunned.CastSpell("divine-word", stunned.Enemies[0].Id, scroll: true);
        Assert.True(stunned.Enemies[0].Conditions.Has(Condition.Blinded));
        Assert.True(stunned.Enemies[0].Conditions.Has(Condition.Deafened));
        Assert.True(stunned.Enemies[0].Conditions.Has(Condition.Stunned));

        // A successful save: no effect at all.
        var saved = Start(Mira("divine-word"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [19]));
        saved.Enemies[0].HitPoints = 25;
        saved.CastSpell("divine-word", saved.Enemies[0].Id, scroll: true);
        Assert.False(saved.Enemies[0].Conditions.Has(Condition.Blinded));
    }

    [Fact]
    public void Etherealness_MovesTheCasterTwoBandsAwayFromEveryEnemy()
    {
        var fight = Start(Elora("etherealness"), [new EnemyGroup("ogre", 1, CombatRange.Melee)], Dice([20, 1], [20]));
        fight.CastSpell("etherealness", null, scroll: true);
        Assert.Equal(60, fight.Distance(fight.Player, fight.Enemies[0]));
    }

    [Fact]
    public void FingerOfDeath_DealsSevenD8Plus30_HalfOnASuccess()
    {
        // 7d8 (4 each = 28) + 30 = 58.
        var fight = Start(Elora("finger-of-death"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(4, 7), [2]));
        fight.CastSpell("finger-of-death", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 58, fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void FireStorm_DealsSevenD10_HalfOnASuccess_ToTheGroup()
    {
        var groups = new[] { new EnemyGroup("ogre", 1, CombatRange.Near), new EnemyGroup("ogre", 1, CombatRange.Near) };
        // 7d10 (4 each = 28); the first ogre fails (DEX −1, DC 15), the second succeeds.
        var fight = Start(Mira("fire-storm"), groups, Dice([20, 1, 1], [20], Repeat(4, 7), [2, 19]));
        fight.CastSpell("fire-storm", fight.Enemies[0].Id, scroll: true);
        Assert.Equal([Ogre - 28, Ogre - 14], fight.Enemies.Select(e => e.HitPoints));
    }

    [Fact]
    public void Forcecage_RestrainsWithNoSavingThrow()
    {
        var fight = Start(Elora("forcecage"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20]));
        fight.CastSpell("forcecage", fight.Enemies[0].Id, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Restrained));
        Assert.Contains("forcecage", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void PrismaticSpray_AColorRayDealsTwelveD6_HalfOnASuccess()
    {
        // Color roll (1d8 = 1, Red/Fire), Dexterity save (2 fails against DC 15), 12d6 (3 each = 36).
        var fight = Start(Elora("prismatic-spray"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [1], [2], Repeat(3, 12)));
        fight.CastSpell("prismatic-spray", null, scroll: true);
        Assert.Equal(Ogre - 36, fight.Enemies[0].HitPoints);
    }

    [Fact]
    public void PrismaticSpray_IndigoRestrains_OnAFailedDexteritySave()
    {
        // Color roll (1d8 = 6, Indigo), Dexterity save (2 fails against DC 15).
        var fight = Start(Elora("prismatic-spray"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [6], [2]));
        fight.CastSpell("prismatic-spray", null, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Restrained));
    }

    [Fact]
    public void Regenerate_HealsFourD8Plus15_NoAbilityModifier_ButNeverInAFight()
    {
        var effect = Assert.IsType<SpellHealEffect>(Catalog.Spells["regenerate"].Effect);
        Assert.Equal(("4d8+15", false), (effect.Dice, effect.AddModifier));
        // A 1-minute casting time is never cast this way in a fight (like Resurrection's 1 hour).
        var fight = Start(Mira("regenerate"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20]));
        Assert.NotNull(fight.CanCast("regenerate", null, scroll: true));
    }

    [Fact]
    public void Resurrection_IsNeverCastInAFight()
    {
        var fight = Start(Mira("resurrection"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20]));
        Assert.NotNull(fight.CanCast("resurrection", null, scroll: true));
    }
}
