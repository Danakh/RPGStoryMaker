using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Characters;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Spells in fights, with scripted dice. Elora: Wizard INT 17 (spell attack +5, DC 13), AC 12. Mira: Cleric WIS 17, AC 16.</summary>
public class FightSpellTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static Fight Start(CharacterSheet sheet, string monster, int count, CombatRange range, params int[] dice) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup(monster, count, range)], new ScriptedRandomSource(dice));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void FireBolt_IsASpellAttack()
    {
        var fight = Start(MagicTests.Elora(), "goblin-warrior", 1, CombatRange.Near, 20, 1, /* attack */ 15, /* 1d10 */ 8);
        fight.CastSpell("Trait de feu", "goblin-warrior");

        Assert.Equal(2, fight.Enemies[0].HitPoints);
        Assert.Contains("Elora lance Trait de feu (sort mineur) → Combattant gobelin.", Text(fight));
        Assert.Contains("Trait de feu : [15] +3 Int +2 Maîtrise = 20 contre CA 15 → touché", Text(fight));
        Assert.True(fight.Player.ActionUsed);
        Assert.NotNull(fight.CanCast("ray-of-frost", "goblin-warrior")); // the action is spent
    }

    [Fact]
    public void MagicMissile_HitsAutomatically_AndSpendsASlot()
    {
        var fight = Start(MagicTests.Elora(), "goblin-warrior", 1, CombatRange.Far, 20, 1, 3, 2, 4);
        fight.CastSpell("magic-missile", "goblin-warrior");

        Assert.True(fight.Enemies[0].Dead); // (3 + 1) + (2 + 1) + (4 + 1) = 12
        Assert.Equal(1, fight.ResultingSheet.ExpendedUses[CharacterStats.SpellSlotId(1)]);
    }

    [Fact]
    public void BurningHands_HitsEveryEnemyInMelee_HalfOnASuccess()
    {
        var fight = Start(MagicTests.Elora(), "goblin-warrior", 2, CombatRange.Melee, 20, 1, 1, /* 3d6 */ 4, 4, 4, /* saves */ 2, 18);
        fight.CastSpell("Mains brûlantes");

        Assert.True(fight.Enemies[0].Dead);
        Assert.Equal(10 - 6, fight.Enemies[1].HitPoints);
    }

    [Fact]
    public void Thunderwave_PushesThoseWhoFail()
    {
        var fight = Start(MagicTests.Elora() with { Choices = new Dictionary<string, IReadOnlyList<string>>(MagicTests.Elora().Choices)
            {
                ["class.wizard.prepared"] = ["magic-missile", "sleep", "thunderwave", "burning-hands"],
            } }, "skeleton", 1, CombatRange.Melee, 20, 1, /* 2d8 */ 1, 1, /* save */ 2);
        fight.CastSpell("thunderwave");

        Assert.Equal(30, fight.Distance(fight.Player, fight.Enemies[0]));
        Assert.Contains("est repoussé", Text(fight));
    }

    [Fact]
    public void Sleep_IncapacitatesThenPutsToSleep_AndDamageWakesUp()
    {
        var fight = Start(MagicTests.Elora(), "goblin-warrior", 1, CombatRange.Near, 20, 1, /* save */ 3, /* re-save at its turn */ 4,
            /* Shocking Grasp with Advantage */ 10, 10, /* Critical Hit: 2d8 */ 3, 3);
        fight.CastSpell("sleep", "goblin-warrior");
        Assert.True(fight.Enemies[0].Conditions.Has(Condition.Incapacitated));

        fight.EndTurn();
        var goblin = fight.Enemies[0];
        Assert.True(goblin.Conditions.Has(Condition.Unconscious));
        Assert.Contains("s’endort (Inconscient)", Text(fight));
        Assert.Equal(fight.Player, fight.Current);

        // A melee hit against an Unconscious creature is a Critical Hit, and wakes it up.
        fight.Approach("goblin-warrior");
        fight.CastSpell("shocking-grasp", "goblin-warrior");
        Assert.Contains("Coup critique !", Text(fight));
        Assert.False(goblin.Conditions.Has(Condition.Unconscious));
        Assert.Contains("se réveille", Text(fight));
    }

    [Fact]
    public void Sleep_DoesNotAffectCreaturesImmuneToExhaustion()
    {
        var fight = Start(MagicTests.Elora(), "skeleton", 1, CombatRange.Near, 20, 1);
        fight.CastSpell("sleep", "skeleton");
        Assert.Contains("immunisé contre l’Épuisement", Text(fight));
    }

    [Fact]
    public void Shield_IsCastAsAReaction_WhenItTurnsAHitIntoAMiss()
    {
        // The goblin acts first: 11 + 4 = 15 hits AC 12, but not AC 17.
        var fight = Start(MagicTests.Elora(), "goblin-warrior", 1, CombatRange.Melee, 1, 20, /* scimitar */ 11);

        Assert.Contains("Elora lance Bouclier en Réaction (sans emplacement (une fois par Repos long)) : CA 17.", Text(fight));
        Assert.Contains("contre CA 17 → raté", Text(fight));
        Assert.Equal(fight.Elora(), fight.Current);
        Assert.Equal(12, fight.Player.ArmorClass); // Shield ends at the start of the caster's turn
    }

    [Fact]
    public void Damage_BreaksConcentration_OnAFailedConstitutionSave()
    {
        var fight = Start(SpellActionTests.Mira(), "goblin-warrior", 1, CombatRange.Melee, 20, 1,
            /* goblin: Bless does not help its attack */ 18, /* 1d6 */ 3, /* Mira's save: Bless 1d4, then d20 */ 1, 2);
        fight.CastSpell("Bénédiction");
        Assert.Contains("bless", fight.ResultingSheet.ActiveSpells);
        fight.EndTurn();

        Assert.Contains("perd sa concentration (dégâts) : Bénédiction prend fin.", Text(fight));
        Assert.DoesNotContain("bless", fight.ResultingSheet.ActiveSpells);
    }

    [Fact]
    public void OnlyOneSpellSlotPerTurn_ButBonusActionAndActionSpellsAreFine()
    {
        var mira = SpellActionTests.Mira() with { CurrentHitPoints = 4 };
        var fight = Start(mira, "goblin-warrior", 1, CombatRange.Near, 20, 1, /* 2d4 */ 2, 2);

        fight.CastSpell("Mot de guérison");
        Assert.Equal(10, fight.Player.HitPoints); // 4 + 2d4 [2, 2] + 3, up to the maximum
        Assert.Equal("Un seul emplacement de sort peut être dépensé par tour.", fight.CanCast("guiding-bolt", "goblin-warrior")!.French);
        Assert.Null(fight.CanCast("sacred-flame", "goblin-warrior"));
    }

    [Fact]
    public void Command_MakesTheTargetSkipItsTurn_AndCharmPersonStopsItFighting()
    {
        var mira = SpellActionTests.Mira().WithChoice("class.cleric.prepared", ["cure-wounds", "guiding-bolt", "command", "shield-of-faith"]);
        var fight = Start(mira, "goblin-warrior", 1, CombatRange.Melee, 20, 1, /* Wisdom save */ 2);
        fight.CastSpell("Injonction", "goblin-warrior");
        fight.EndTurn();
        Assert.Contains("obéit à l’Injonction et ne fait rien", Text(fight));
        Assert.Equal(fight.Player, fight.Current);

        var charm = MagicTests.Elora().WithChoice("class.wizard.spellbook", ["magic-missile", "sleep", "mage-armor", "detect-magic", "charm-person", "burning-hands"])
            .WithChoice("class.wizard.prepared", ["magic-missile", "sleep", "charm-person", "burning-hands"]);
        fight = Start(charm, "bandit", 1, CombatRange.Near, 20, 1, /* save with Advantage */ 3, 4);
        fight.CastSpell("Charme-personne", "bandit");
        fight.EndTurn();
        Assert.Contains("charmé, ne combat pas", Text(fight));
    }

    /// <summary>Mira at level 3: four level 1 and two level 2 spell slots.</summary>
    internal static CharacterSheet MiraLevel3() => SpellActionTests.Mira().WithChoice("class.cleric.prepared2", ["command"])
        .WithChoice("class.cleric.prepared3", ["spiritual-weapon"]).WithChoice("class.cleric.subclass", ["life-domain"]) with { Level = 3, Experience = 2700 };

    [Fact]
    public void AHigherLevelSlot_StrengthensTheSpell()
    {
        var fight = Start(MiraLevel3(), "goblin-warrior", 1, CombatRange.Near, 20, 1, /* attack */ 15, /* 5d6 */ 1, 1, 1, 1, 1);
        Assert.Null(fight.CanCast("guiding-bolt", "goblin-warrior", 2));
        Assert.NotNull(fight.CanCast("guiding-bolt", "goblin-warrior", 3));
        Assert.NotNull(fight.CanCast("sacred-flame", "goblin-warrior", 2));

        fight.CastSpell("guiding-bolt", "goblin-warrior", 2);

        Assert.Contains("Mira lance Rayon traçant (emplacement du niveau 2) → Combattant gobelin.", Text(fight));
        Assert.Equal(10 - 5, fight.Enemies[0].HitPoints); // 4d6 + 1d6
        Assert.Equal(1, fight.ResultingSheet.ExpendedUses[CharacterStats.SpellSlotId(2)]);
        Assert.False(fight.ResultingSheet.ExpendedUses.ContainsKey(CharacterStats.SpellSlotId(1)));
    }

    [Fact]
    public void TheLowestSlotLeftIsUsed_ThenHigherOnes()
    {
        var mira = MiraLevel3() with { CurrentHitPoints = 1, ExpendedUses = new Dictionary<string, int> { [CharacterStats.SpellSlotId(1)] = 4 } };
        var fight = Start(mira, "goblin-warrior", 1, CombatRange.Far, 20, 1, /* 4d4 */ 1, 1, 1, 1);

        fight.CastSpell("healing-word");

        Assert.Contains("Mot de guérison (emplacement du niveau 2)", Text(fight));
        Assert.Contains("4d4 [1, 1, 1, 1] +3 +4 Disciple de la Vie = 11", Text(fight));
    }

    [Fact]
    public void UpcastCommand_AffectsOneMoreCreature_AndCommandsAcceptALevel()
    {
        var fight = Start(MiraLevel3(), "goblin-warrior", 2, CombatRange.Near, 20, 1, 1, /* Wisdom saves */ 2, 3);
        Assert.True(FightCommands.Execute(fight, "sort injonction 1 niveau 2"));

        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(Text(fight), "« Halte ! »").Count);
        Assert.Contains("Injonction (emplacement du niveau 2)", Text(fight));
    }

    [Fact]
    public void SpellEffects_SurviveASaveAndRestore()
    {
        var fight = Start(MagicTests.Elora(), "goblin-warrior", 1, CombatRange.Near, 20, 1, 3);
        fight.CastSpell("sleep", "goblin-warrior");

        var restored = Fight.Restore(Catalog, fight.Save(), new ScriptedRandomSource([4]));
        restored.EndTurn();
        Assert.True(restored.Enemies[0].Conditions.Has(Condition.Unconscious));
    }

    [Fact]
    public void AutomaticTurns_UseAttackCantrips()
    {
        var fight = Fight.Start(Catalog, MagicTests.Elora(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new SeededRandomSource(5));
        CombatTactics.PlayPlayerTurn(fight);
        Assert.Matches("Elora lance (Trait de feu|Rayon de givre)", Text(fight));
    }
}

internal static class FightTestExtensions
{
    public static Combatant Elora(this Fight fight) => fight.Player;
}
