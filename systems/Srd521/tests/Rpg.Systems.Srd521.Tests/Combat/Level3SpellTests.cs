using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Characters;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Level 3 spells, cast by level 5 characters with scripted dice. Mira: Cleric WIS 18 (spell attack +7, DC 15).
/// Elora: Wizard INT 18 (spell attack +7, DC 15).
/// </summary>
public class Level3SpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Mira at level 5: Life Domain, Ability Score Improvement (WIS +1, CON +1), Spirit Guardians and Dispel Magic prepared.</summary>
    internal static CharacterSheet Mira5(params string[] prepared5) => FightSpellTests.MiraLevel3()
        .WithChoice("class.cleric.feat4", ["ability-score-improvement"])
        .WithChoice("class.cleric.feat4/feat.abilityScoreImprovement.increases", ["Wisdom", "Constitution"])
        .WithChoice("class.cleric.cantrips4", ["resistance"])
        .WithChoice("class.cleric.prepared4", ["sanctuary"])
        .WithChoice("class.cleric.prepared5", prepared5.Length > 0 ? prepared5 : ["spirit-guardians", "dispel-magic"]) with { Level = 5, Experience = 6500 };

    /// <summary>Elora at level 5: Evoker, Ability Score Improvement (INT +1, CON +1), level 3 spells of her choice prepared.</summary>
    internal static CharacterSheet Elora5(string first = "fireball", string second = "haste") => MagicTests.Elora()
        .WithChoice("class.wizard.spellbook2", ["shield", "charm-person"])
        .WithChoice("class.wizard.prepared2", ["thunderwave"])
        .WithChoice("class.wizard.scholar", ["Investigation"])
        .WithChoice("class.wizard.spellbook3", ["web", "hold-person"])
        .WithChoice("class.wizard.prepared3", ["web"])
        .WithChoice("class.wizard.subclass", ["evoker"])
        .WithChoice("class.wizard.evocationSavant", ["shatter", "scorching-ray"])
        .WithChoice("class.wizard.feat4", ["ability-score-improvement"])
        .WithChoice("class.wizard.feat4/feat.abilityScoreImprovement.increases", ["Intelligence", "Constitution"])
        .WithChoice("class.wizard.cantrips4", ["minor-illusion"])
        .WithChoice("class.wizard.spellbook4", ["invisibility", "misty-step"])
        .WithChoice("class.wizard.prepared4", ["shatter"])
        .WithChoice("class.wizard.evocationSavant5", [first == "lightning-bolt" ? "fireball" : "lightning-bolt"])
        .WithChoice("class.wizard.spellbook5", [first, second])
        .WithChoice("class.wizard.prepared5", [first, second]) with { Level = 5, Experience = 6500 };

    private static Fight Start(CharacterSheet sheet, string monster, int count, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, count, range)], new ThenTen(dice));

    /// <summary>The scripted dice, then 10 (or the die's maximum when lower) for every later roll.</summary>
    private sealed class ThenTen(int[] dice) : IRandomSource
    {
        private readonly ScriptedRandomSource _scripted = new(dice);
        private int _used;

        public int NextInt(int minInclusive, int maxInclusive) =>
            _used++ < dice.Length ? _scripted.NextInt(minInclusive, maxInclusive) : Math.Clamp(10, minInclusive, maxInclusive);
    }

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    private static CharacterEvaluation Evaluate(CharacterSheet sheet) => CharacterEvaluator.Evaluate(sheet, Catalog);

    [Fact]
    public void Level5Casters_HaveLevel3Slots_AndPrepareSpellsOfLevels1To3()
    {
        var elora = Evaluate(Elora5());
        Assert.True(elora.IsComplete, string.Join(" ", elora.Errors.Select(e => e.English).Concat(elora.PendingChoices.Select(c => c.ChoiceId))));
        Assert.Equal([4, 3, 2], elora.Stats!.SpellSlots.Select(s => s.Maximum));
        Assert.Equal(15, elora.Stats.SpellSaveDc(Rpg.Systems.Srd521.Abilities.Ability.Intelligence));
        Assert.Contains(elora.Stats.Spells, s => s.Spell.Id == "fireball");

        var mira = Evaluate(Mira5());
        Assert.True(mira.IsComplete, string.Join(" ", mira.Errors.Select(e => e.English).Concat(mira.PendingChoices.Select(c => c.ChoiceId))));
        // Life Domain Spells of level 5.
        Assert.Contains(mira.Stats!.Spells, s => s.Spell.Id == "mass-healing-word");
        Assert.Contains(mira.Stats.Spells, s => s.Spell.Id == "revivify");
        Assert.DoesNotContain(Evaluate(FightSpellTests.MiraLevel3()).Stats!.Spells, s => s.Spell.Id == "revivify");

        var choice = Evaluate(Mira5() with { Choices = Mira5().Choices.Where(c => c.Key != "class.cleric.prepared5").ToDictionary() }).PendingChoices.Single();
        Assert.Contains(choice.Options, o => o.Id == "spirit-guardians");
        Assert.DoesNotContain(choice.Options, o => o.Id is "revivify" or "fireball");
    }

    [Fact]
    public void Fireball_HitsTheGroupAtTheTargetsDistance_HalfOnASuccess()
    {
        var fight = Start(Elora5(), "goblin-warrior", 2, CombatRange.Far, 20, 1, 1, /* 8d6 */ 1, 1, 1, 1, 1, 1, 1, 1, /* saves */ 2, 19);
        fight.CastSpell("boule de feu", fight.Enemies[0].Id);

        Assert.Contains("Elora lance Boule de feu (emplacement du niveau 3) → Combattant gobelin 1.", Text(fight));
        Assert.Equal(10 - 8, fight.Enemies[0].HitPoints);
        Assert.Equal(10 - 4, fight.Enemies[1].HitPoints);
    }

    [Fact]
    public void LightningBolt_ReachesALineOf100Feet()
    {
        var fight = Start(Elora5("lightning-bolt", "counterspell"), "goblin-warrior", 1, CombatRange.Far, 20, 1);
        Assert.Null(fight.CanCast("lightning-bolt", "goblin-warrior"));
        // A Reaction spell without an automatic use in fights.
        var error = fight.CanCast("counterspell", null)!;
        Assert.Equal("Contresort ne se lance pas ainsi en combat.", error.French);
    }

    [Fact]
    public void HypnoticPattern_CharmsTheGroup_UntilItTakesDamage()
    {
        var fight = Start(Elora5("hypnotic-pattern", "haste"), "goblin-warrior", 2, CombatRange.Near, 20, 1, 1, /* saves */ 2, 3, /* ray of frost */ 15, 1, 1);
        fight.CastSpell("hypnotic-pattern", fight.Enemies[0].Id);
        Assert.All(fight.Enemies, e => Assert.True(e.Conditions.Has(Condition.Charmed)));
        // No Advantage on the save (only Charm Person gives one when fighting).
        Assert.DoesNotContain("combat en cours", Text(fight));

        fight.EndTurn();
        Assert.Contains("Combattant gobelin 1, charmé, ne combat pas.", Text(fight));
        fight.CastSpell("ray-of-frost", fight.Enemies[0].Id);
        Assert.Contains("Combattant gobelin 1 n’est plus charmé.", Text(fight));
        Assert.True(fight.Enemies[1].Conditions.Has(Condition.Charmed));
    }

    [Fact]
    public void Haste_GivesAC_Speed_AnExtraAttack_ThenLethargy()
    {
        var elora = Elora5("haste", "hypnotic-pattern");
        var fight = Start(elora, "goblin-warrior", 1, CombatRange.Melee, 20, 1);
        int ac = fight.Player.ArmorClass;
        int speed = fight.Speed(fight.Player);
        fight.CastSpell("hâte");

        Assert.Equal(ac + 2, fight.Player.ArmorClass);
        Assert.Equal(2 * speed, fight.Speed(fight.Player));
        Assert.True(fight.CanUseHasteAction);
        fight.Draw("dagger"); // a free hand: the free interaction
        fight.Attack("dagger", "goblin-warrior");
        Assert.False(fight.CanUseHasteAction);
        Assert.Throws<Rpg.Localization.LocalizedException>(() => fight.Attack("dagger", "goblin-warrior"));

        // Another Concentration spell ends Haste: lethargy during the next turn.
        fight.EndTurn();
        fight.CastSpell("hypnotic-pattern", "goblin-warrior");
        Assert.Contains("Hâte", Text(fight));
        fight.EndTurn();
        Assert.Contains("léthargie de Hâte", Text(fight));
        Assert.False(fight.Player.Conditions.Has(Condition.Incapacitated));
        Assert.Equal(fight.Speed(fight.Player), fight.Player.MovementLeft);
    }

    [Fact]
    public void VampiricTouch_HealsHalfTheDamage_AndAttacksAgainOnLaterTurns()
    {
        var elora = Elora5("vampiric-touch", "fireball") with { CurrentHitPoints = 10 };
        var fight = Start(elora, "bandit", 1, CombatRange.Melee, 20, 1, /* attack */ 15, /* 3d6 */ 3, 3, 4);
        fight.CastSpell("caresse du vampire", "bandit");
        Assert.Equal(11 - 10, fight.Enemies[0].HitPoints);
        Assert.Equal(15, fight.Player.HitPoints);
        Assert.NotNull(fight.CanVampiricTouch("bandit")); // the action is used

        fight.EndTurn();
        Assert.Null(fight.CanVampiricTouch("bandit"));
        FightCommands.Execute(fight, "caresse 1");
        Assert.Equal(1, fight.Log.Count(e => e.Text.French.StartsWith("Elora lance Caresse du vampire")));
        Assert.Equal(2, fight.Log.Count(e => e.Text.French.StartsWith("Elora → Bandit, Caresse du vampire")));
        Assert.Equal(0, fight.ResultingSheet.ExpendedUses.GetValueOrDefault(CharacterStats.SpellSlotId(3)) - 1);
    }

    [Fact]
    public void SpiritGuardians_HurtsEnemiesInMelee_OncePerTurn()
    {
        var fight = Start(Mira5(), "goblin-warrior", 2, CombatRange.Near, 20, 1, 1);
        fight.Approach(fight.Enemies[0].Id);
        fight.CastSpell("esprits gardiens");
        // Goblin 1 is in melee: it saves at once (10 vs DC 15: failed, 3d8 = 30 with the default dice).
        Assert.Contains("Combattant gobelin 1, jet de sauvegarde de Sagesse", Text(fight));
        Assert.True(fight.Enemies[0].Dead);
        Assert.False(fight.Enemies[1].Dead);
        Assert.Contains("spirit-guardians", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void MassHealingWord_HealsWithDiscipleOfLife()
    {
        var mira = Mira5() with { CurrentHitPoints = 5 };
        var fight = Start(mira, "goblin-warrior", 1, CombatRange.Far, 20, 1, /* 2d4 */ 2, 3);
        fight.CastSpell("mot de guérison de groupe");
        // 2d4 (5) + WIS 4 + Disciple of Life 2 + 3.
        Assert.Equal(5 + 5 + 4 + 5, fight.Player.HitPoints);
        Assert.True(fight.Player.BonusActionUsed);
    }

    [Fact]
    public void LastingSpells_CastWithAHigherSlot_KeepTheirStrength()
    {
        // Aid with a level 3 slot: +10 Hit Points.
        var mira = Mira5();
        int max = Evaluate(mira).Stats!.MaxHitPoints;
        var fight = Start(mira, "goblin-warrior", 1, CombatRange.Far, 20, 1);
        fight.CastSpell("aid", null, 3);
        Assert.Equal(max + 10, fight.Player.MaxHitPoints);
        Assert.Equal(3, fight.ResultingSheet.ActiveSpellSlots["aid"]);
        Assert.Equal(max + 10, Evaluate(fight.ResultingSheet).Stats!.MaxHitPoints);

        // Spiritual Weapon with a level 3 slot: 2d8 on the later attacks too.
        var weapon = Start(Mira5(), "zombie", 1, CombatRange.Near, 20, 1, /* attack */ 15, /* 2d8 */ 1, 1);
        weapon.CastSpell("spiritual-weapon", "zombie", 3);
        weapon.EndTurn();
        weapon.SpiritualWeapon("zombie");
        Assert.Contains("2d8", weapon.Log.Last(e => e.Text.French.Contains("Dégâts")).Text.French);
    }

    [Fact]
    public void OffensiveLevel3Spells_AreRefusedOutsideFights_ButHasteIsNot()
    {
        var pc = (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(Elora5("fireball", "haste"));
        var refused = Assert.IsType<GmActionRejected>(pc.Apply(GmAction.Create(Srd521GameRules.CastSpell, new { spell = "Boule de feu", target = "les bandits", mode = "normal" })));
        Assert.Contains("start_combat", refused.Reason.English);

        var haste = Assert.IsType<GmActionApplied>(pc.Apply(GmAction.Create(Srd521GameRules.CastSpell, new { spell = "Hâte", target = "soi-même", mode = "normal" })));
        Assert.Contains("Vitesse doublée", haste.Note.French);
        Assert.Contains("haste", pc.Sheet.ActiveSpells);
    }
}
