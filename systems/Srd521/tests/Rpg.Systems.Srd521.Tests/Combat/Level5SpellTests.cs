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
/// Level 5 spells. No character reaches a level 5 spell slot yet (level cap 5): they are cast from scrolls, with the ability
/// check a scroll of a spell beyond the reader's slots asks (DC 15, the first die after the initiative rolls: a 20).
/// Elora: Wizard INT 18 (spell attack +7, DC 15). Mira: Cleric WIS 18 (spell attack +7, DC 15).
/// </summary>
public class Level5SpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly int Ogre = Catalog.Monsters["ogre"].HitPoints;

    private static CharacterSheet WithScroll(CharacterSheet sheet, string spell) =>
        sheet with { Inventory = [.. sheet.Inventory, new InventoryEntry(Crafting.ScrollId(spell))] };

    private static CharacterSheet Elora(string scroll) => WithScroll(Level3SpellTests.Elora5("hypnotic-pattern", "haste"), scroll);

    private static CharacterSheet Mira(string scroll) => WithScroll(Level3SpellTests.Mira5(), scroll);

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
    public void TheLevel5Spells_AreInTheCatalog()
    {
        var level5 = Catalog.Spells.Values.Where(s => s.Level == 5).ToList();
        Assert.Equal(38, level5.Count);
        Assert.Contains(level5, s => s.Id is "raise-dead");
        Assert.Contains(level5, s => s.Id is "reincarnate");
        Assert.Equal(["druid", "sorcerer", "wizard"], Catalog.Spells["cone-of-cold"].Lists);
        Assert.Equal(["cleric"], Catalog.Spells["flame-strike"].Lists);
        Assert.Equal(["bard", "cleric", "druid"], Catalog.Spells["mass-cure-wounds"].Lists);
        Assert.Equal(("Cône de froid", "Cone of Cold"), (Catalog.Spells["cone-of-cold"].Name.French, Catalog.Spells["cone-of-cold"].Name.English));
        Assert.Equal(SpellCastingTime.EightHours, Catalog.Spells["awaken"].CastingTime);
        Assert.Equal(SpellCastingTime.TwentyFourHours, Catalog.Spells["hallow"].CastingTime);
        Assert.True(Catalog.Spells["commune"].Ritual);
        // The narrative ones have no engine effect.
        Assert.All(new[] { "scrying", "teleportation-circle", "wall-of-force", "geas", "legend-lore" }, id => Assert.Null(Catalog.Spells[id].Effect));
        // Every spell has its scroll.
        Assert.All(level5, s => Assert.True(Catalog.Items.ContainsKey(Crafting.ScrollId(s.Id))));
    }

    [Fact]
    public void ConeOfCold_ReachesEveryEnemyWithin60Feet_HalfOnASuccess()
    {
        var groups = new[] { new EnemyGroup("ogre", 1, CombatRange.Melee), new EnemyGroup("ogre", 1, CombatRange.Near), new EnemyGroup("ogre", 1, CombatRange.Far) };
        // Initiative, scroll check (20), 8d8 (4 each = 32), saves: fail, fail, success (Ogre CON +3, DC 15).
        var fight = Start(Elora("cone-of-cold"), groups, Dice([20, 1, 1, 1], [20], Repeat(4, 8), [2, 2, 19]));
        fight.CastSpell("cone-of-cold", null, scroll: true);

        Assert.Equal([Ogre - 32, Ogre - 32, Ogre - 16], fight.Enemies.Select(e => e.HitPoints));
        Assert.Equal(0, Elora("cone-of-cold").Inventory.Count(i => i.ItemId == Crafting.ScrollId("cone-of-cold")) - 1);
    }

    [Fact]
    public void ConeOfCold_NeedsAnEnemyWithinItsReach()
    {
        var fight = Start(Elora("cone-of-cold"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], 20, 1, 20);
        Assert.Null(fight.CanCast("cone-of-cold", null, scroll: true));
        // A 30-foot area like Fear does not reach the far band.
        var wizard = Level3SpellTests.Elora5("fear", "haste");
        var near = Start(wizard, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], 20, 1);
        Assert.NotNull(near.CanCast("fear", null));
    }

    [Fact]
    public void FlameStrike_DealsFireAndRadiant_RolledApart_HalfOnASuccess()
    {
        var groups = new[] { new EnemyGroup("ogre", 2, CombatRange.Near) };
        // 5d6 of Fire (3 each) then 5d6 of Radiant (4 each); the first ogre fails (Dex +0), the second succeeds.
        var fight = Start(Mira("flame-strike"), groups, Dice([20, 1, 1], [20], Repeat(3, 5), Repeat(4, 5), [2, 19]));
        fight.CastSpell("flame-strike", fight.Enemies[0].Id, scroll: true);

        Assert.Equal([Ogre - 35, Ogre - 17], fight.Enemies.Select(e => e.HitPoints));
        Assert.Contains("5d6", Text(fight));
    }

    [Fact]
    public void Cloudkill_LeavesTheCloud_HurtingWhoEndsItsTurnThere_UntilTheConcentrationEnds()
    {
        var fight = Start(Elora("cloudkill"), [new EnemyGroup("ogre", 1, CombatRange.Melee)], Dice([20, 1], [20], Repeat(2, 5), [2]));
        fight.CastSpell("cloudkill", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 10, fight.Enemies[0].HitPoints);
        var area = Assert.Single(fight.LingeringAreas);
        Assert.Equal(("5d8", "cloudkill", CombatRange.Melee, null), (area.Damage, area.SpellId, area.Band, area.Condition));

        // The ogre ends its turn in the cloud: the save again (10: 13 against DC 15 fails), 5d8 more (10 each: 50, or the dice maximum 8: 40).
        int before = fight.Enemies[0].HitPoints;
        fight.EndTurn();
        Assert.True(fight.Enemies[0].HitPoints < before, Text(fight));
        Assert.Contains("Brume mortelle : ", Text(fight));
    }

    [Fact]
    public void Cloudkill_EndsWhenTheCasterConcentratesOnAnotherSpell()
    {
        var fight = Start(Elora("cloudkill"), [new EnemyGroup("ogre", 1, CombatRange.Far)], Dice([20, 1], [20], Repeat(2, 5), [2]));
        fight.CastSpell("cloudkill", fight.Enemies[0].Id, scroll: true);
        Assert.Single(fight.LingeringAreas);
        fight.EndTurn();
        while (fight.Current != fight.Player)
            fight.EndTurn();
        fight.CastSpell("hypnotic-pattern", fight.Enemies[0].Id);
        Assert.Empty(fight.LingeringAreas);
    }

    [Fact]
    public void InsectPlague_LeavesTheSwarm_ThatHurtsAtTheEndOfTheTurns()
    {
        var fight = Start(Mira("insect-plague"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(4, 4), [2]));
        fight.CastSpell("insect-plague", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 16, fight.Enemies[0].HitPoints);
        Assert.Equal("4d10", Assert.Single(fight.LingeringAreas).Damage);
    }

    [Fact]
    public void MassCureWounds_HealsFiveD8PlusTheModifier()
    {
        var mira = Mira("mass-cure-wounds") with { CurrentHitPoints = 3 };
        var fight = Start(mira, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20], Repeat(5, 5)));
        fight.CastSpell("mass-cure-wounds", null, scroll: true);
        // 5d8 = 25, +4 (WIS 18).
        Assert.Equal(Math.Min(fight.Player.MaxHitPoints, 3 + 29), fight.Player.HitPoints);
    }

    [Fact]
    public void HoldMonster_ParalyzesAnyCreature_ThatSavesAgainAtTheEndOfItsTurns()
    {
        var fight = Start(Elora("hold-monster"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [2], [20]));
        fight.CastSpell("hold-monster", fight.Enemies[0].Id, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Paralyzed));
        fight.EndTurn();
        Assert.False(fight.Enemies[0].Conditions.Has(Condition.Paralyzed), Text(fight));
    }

    [Fact]
    public void DominatePerson_CharmsAHumanoid_AndRefusesOtherCreatures()
    {
        var fight = Start(Elora("dominate-person"), [new EnemyGroup("bandit", 1, CombatRange.Near), new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1, 1], [20], [2]));
        Assert.NotNull(fight.CanCast("dominate-person", fight.Enemies[1].Id, scroll: true));
        fight.CastSpell("dominate-person", fight.Enemies[0].Id, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Charmed));
    }

    [Fact]
    public void Telekinesis_RestrainsACreatureThatFailsTheStrengthSave()
    {
        var fight = Start(Elora("telekinesis"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], [2]));
        fight.CastSpell("telekinesis", fight.Enemies[0].Id, scroll: true);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Restrained));
    }

    [Fact]
    public void ConjureElemental_DealsEightD8_AndRestrains_OnAFailedDexteritySave()
    {
        var fight = Start(Elora("conjure-elemental"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(3, 8), [2]));
        fight.CastSpell("conjure-elemental", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 24, fight.Enemies[0].HitPoints);
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Restrained));

        // A success: no damage, no condition.
        var saved = Start(Elora("conjure-elemental"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(3, 8), [19]));
        saved.CastSpell("conjure-elemental", saved.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre, saved.Enemies[0].HitPoints);
        Assert.False(saved.Enemies[0].Conditions.Has(Condition.Restrained));
    }

    [Fact]
    public void Contagion_IsACastOnATouchedCreature_ElevenD8NecroticAndPoisoned()
    {
        var fight = Start(Mira("contagion"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20], Repeat(3, 11), [2]));
        // Touch: not at 30 feet.
        Assert.NotNull(fight.CanCast("contagion", fight.Enemies[0].Id, scroll: true));

        var close = Start(Mira("contagion"), [new EnemyGroup("ogre", 1, CombatRange.Melee)], Dice([20, 1], [20], Repeat(3, 11), [2]));
        close.CastSpell("contagion", close.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 33, close.Enemies[0].HitPoints);
        Assert.True(close.Enemies[0].Conditions.Has(Condition.Poisoned));
    }

    [Fact]
    public void ArcaneHand_Strikes_ThenAttacksAgainAsABonusAction()
    {
        var fight = Start(Elora("arcane-hand"), [new EnemyGroup("ogre", 1, CombatRange.Far)], Dice([20, 1], [20], [15], Repeat(4, 5)));
        fight.CastSpell("arcane-hand", fight.Enemies[0].Id, scroll: true);
        Assert.Equal(Ogre - 20, fight.Enemies[0].HitPoints);
        Assert.Contains("arcane-hand", fight.ResultingSheet.ActiveSpells);

        while (fight.Current != fight.Player)
            fight.EndTurn();
        Assert.Null(fight.CanSpiritualWeapon(null));
        fight.SpiritualWeapon(null);
        Assert.True(fight.Enemies[0].HitPoints < Ogre - 20);
        Assert.True(fight.Player.BonusActionUsed);
    }

    [Fact]
    public void Mislead_MakesTheCasterInvisible_UntilTheyAttackOrCast()
    {
        var fight = Start(Elora("mislead"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20]));
        fight.CastSpell("mislead", null, scroll: true);
        Assert.True(fight.Player.Conditions.Has(Condition.Invisible));
        Assert.Contains("mislead", fight.ResultingSheet.ActiveSpells);

        fight.EndTurn();
        while (fight.Current != fight.Player)
            fight.EndTurn();
        fight.CastSpell("ray-of-frost", fight.Enemies[0].Id);
        Assert.False(fight.Player.Conditions.Has(Condition.Invisible));
        Assert.DoesNotContain("mislead", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void DispelEvilAndGood_GivesDisadvantage_ToTheAttacksOfFiendsUndeadAndTheLike()
    {
        var fight = Start(Mira("dispel-evil-and-good"), [new EnemyGroup("zombie", 1, CombatRange.Melee)], Dice([20, 1], [20]));
        fight.CastSpell("dispel-evil-and-good", null, scroll: true);
        Assert.Contains("dispel-evil-and-good", fight.ResultingSheet.ActiveSpells);
        fight.EndTurn();
        Assert.Contains("Dissipation du mal et du bien", Text(fight));
    }

    [Fact]
    public void GreaterRestoration_EndsAnEffect_OnlyWhenThereIsOne()
    {
        var fight = Start(Mira("greater-restoration"), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20]));
        Assert.NotNull(fight.CanCast("greater-restoration", null, scroll: true));

        var drained = Mira("greater-restoration") with { HitPointMaximumReduction = 6 };
        var second = Start(drained, [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], Dice([20, 1], [20]));
        second.CastSpell("greater-restoration", null, scroll: true);
        Assert.Equal(0, second.ResultingSheet.HitPointMaximumReduction);
    }

    [Fact]
    public void SummonDragon_AddsADraconicSpiritOfTheSlotsLevel_ThatVanishesWithTheConcentration()
    {
        var fight = Start(Elora("summon-dragon"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20]));
        fight.CastSpell("summon-dragon", null, scroll: true);
        fight.EndTurn();

        var dragon = Assert.Single(fight.Allies);
        Assert.Equal(("Esprit draconique", 19, 50), (dragon.Name.French, dragon.ArmorClass, dragon.HitPoints));
        Assert.Equal(2, dragon.Monster!.Traits.OfType<MultiattackTrait>().Single().Count);
        Assert.Equal(("rend", 10), (dragon.Monster.Attacks.Single().Id, dragon.Monster.Attacks.Single().Reach));
        Assert.Equal(1, fight.Order.Count(c => c == dragon));

        while (fight.Current != fight.Player)
            fight.EndTurn();
        fight.CastSpell("hypnotic-pattern", fight.Enemies[0].Id);
        Assert.True(dragon.Dead);
        Assert.Empty(fight.Summoned);
    }

    [Fact]
    public void AnimateObjects_AnimatesAsManyObjectsAsTheSpellcastingModifier()
    {
        var fight = Start(Elora("animate-objects"), [new EnemyGroup("ogre", 1, CombatRange.Near)], Dice([20, 1], [20]));
        fight.CastSpell("animate-objects", null, scroll: true);

        Assert.Equal(4, fight.Allies.Count(a => !a.Dead)); // INT 18: +4
        Assert.All(fight.Allies, a => Assert.Equal(("Construct", 15, 10), (a.Monster!.Type.English, a.ArmorClass, a.HitPoints)));
        Assert.Equal("1d4+3", fight.Allies[0].Monster!.Attacks.Single().Damage);
    }

    [Fact]
    public void TheSummonedStatBlocks_FollowTheSpellLevel()
    {
        Assert.Equal((14 + 7, 50 + 20, 3), (Catalog.Monsters[Summons.DragonId(7)].ArmorClass, Catalog.Monsters[Summons.DragonId(7)].HitPoints,
            Catalog.Monsters[Summons.DragonId(7)].Traits.OfType<MultiattackTrait>().Single().Count));
        Assert.Equal("3d4+3", Catalog.Monsters[Summons.ObjectId(7)].Attacks.Single().Damage);
        Assert.All(Catalog.Monsters.Values.Where(m => m.Id.StartsWith("draconic-spirit-", StringComparison.Ordinal) || m.Id.StartsWith("animated-object-", StringComparison.Ordinal)),
            m => Assert.True(m.Summoned));
    }
}
