using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Monster effects that outlast the fight on the sheet's clock: sleeps woken by damage or a shake (Sleep Breath, Nightmare),
/// conditions held by another one (Paralyzed while Poisoned), several conditions from one action (the lamia's curse), a
/// 24-hour charm (the vampire's), conditions given to a character dropped to 0 Hit Points (the phase spider's Bite).
/// </summary>
public class LastingMonsterEffectTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    /// <summary>Thorin acts first (natural 20 for Initiative, the monster a 1); then every die rolls <paramref name="rest"/>.</summary>
    private static Fight ThorinFirst(string monster, CharacterSheet? sheet = null, int rest = 1) =>
        Fight.Start(Catalog, sheet ?? FightTests.Thorin(), [new EnemyGroup(monster, 1, CombatRange.Melee)],
            new ScriptedRandomSource([20, 1, .. Enumerable.Repeat(rest, 200)]));

    private static MonsterSaveAttackDefinition Action(string monster, string id) => Catalog.Monsters[monster].SaveAttacks.Single(a => a.Id == id);

    private static Srd521PlayerCharacter Character(CharacterSheet sheet) => (Srd521PlayerCharacter)Srd521GameRules.Instance.CreateCharacter(sheet);

    private static GmAction End(string condition) => GmAction.Create(Srd521GameRules.EndCondition, new { condition, reason = "test" });

    [Theory]
    [InlineData("brass-dragon-wyrmling", 1)]
    [InlineData("young-brass-dragon", 1)]
    [InlineData("adult-brass-dragon", 10)]
    [InlineData("ancient-brass-dragon", 10)]
    public void SleepBreath_SleepsForItsMinutes_UntilDamageOrAShake(string dragon, int minutes)
    {
        var breath = Action(dragon, "sleep-breath");
        Assert.Equal((Condition.Unconscious, minutes, true), (breath.Worsens!.Value, breath.Lasting!.Minutes!.Value, breath.Lasting.Wakes));
    }

    [Fact]
    public void SleepBreath_SecondFailure_PutsToSleep_DamageWakes()
    {
        var fight = ThorinFirst("brass-dragon-wyrmling");
        var dragon = fight.Enemies[0];
        fight.MonsterSaveAttack(dragon, Action("brass-dragon-wyrmling", "sleep-breath"), fight.Player);
        Assert.True(fight.Player.Conditions.Has(Condition.Incapacitated), Text(fight));
        // The repeated save at the end of Thorin's turn fails again (the rest of the turn order is not played).
        fight.EndTurnSpells(fight.Player);
        Assert.True(fight.Player.Conditions.Has(Condition.Unconscious), Text(fight));
        Assert.Equal(Fight.SlumberId, fight.Player.PoisonSleep);

        // Still asleep when the fight ends: on the clock for a minute, woken by damage or a shake.
        var sheet = fight.ResultingSheet;
        Assert.True(sheet.Slumbers);
        Assert.Equal(1, sheet.MinutesLeft(TimedEffect.Of(Condition.Unconscious)));

        fight.OnDamaged(dragon, fight.Player, 1);
        Assert.False(fight.Player.Conditions.Has(Condition.Unconscious), Text(fight));
        Assert.DoesNotContain(Condition.Unconscious, fight.ResultingSheet.ActiveConditions);
    }

    [Fact]
    public void AMonstersSleep_OutsideFights_EndsWithDamageOrAShake()
    {
        var asleep = Tests.Game.SpellActionTests.Mira().WithLastingCondition(Condition.Unconscious, EffectEnd.Timer, 10, wakes: true);
        var shaken = Character(asleep);
        Assert.Null(shaken.Validate(End("Inconscient")));
        shaken.Apply(End("Inconscient"));
        Assert.DoesNotContain(Condition.Unconscious, shaken.Sheet.ActiveConditions);

        var hurt = Character(asleep);
        var bump = GmAction.Create(Srd521GameRules.Hazard, new { poison = "aucun", damage = "1d4", damage_type = "contondants", save = "aucun", dc = 10,
            on_success = "moitié des dégâts", condition = "aucun", until = "repos long", targets = "un personnage", reason = "une chute" });
        Assert.Contains("Mira se réveille.", hurt.Roll(bump, new ScriptedRandomSource([2])).Detail.French);
        Assert.DoesNotContain(Condition.Unconscious, hurt.Sheet.ActiveConditions);

        // A sleep carried into a fight: the sleeper's Initiative has Disadvantage (1, 1), the goblin acting first (20) hits it
        // (Advantage: 19 and 1), and it wakes up.
        var fight = Fight.Start(Catalog, FightTests.Thorin().WithLastingCondition(Condition.Unconscious, EffectEnd.Timer, 10, wakes: true),
            [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)], new ScriptedRandomSource([1, 1, 20, 19, .. Enumerable.Repeat(1, 200)]));
        Assert.Contains("Thorin se réveille.", Text(fight));
        Assert.False(fight.Player.Conditions.Has(Condition.Unconscious), Text(fight));
    }

    [Fact]
    public void PseudodragonsSting_FailedByFive_SleepsWhilePoisoned()
    {
        var fight = ThorinFirst("pseudodragon");
        fight.MonsterSaveAttack(fight.Enemies[0], Action("pseudodragon", "sting"), fight.Player);
        Assert.True(fight.Player.Conditions.Has(Condition.Poisoned), Text(fight));
        Assert.True(fight.Player.Conditions.Has(Condition.Unconscious), Text(fight));
        Assert.Equal(Fight.SlumberId, fight.Player.PoisonSleep);

        var sheet = fight.ResultingSheet;
        Assert.Equal(60, sheet.MinutesLeft(TimedEffect.Of(Condition.Poisoned)));
        Assert.Equal(TimedEffect.Of(Condition.Poisoned), sheet.Effect(TimedEffect.Of(Condition.Unconscious))!.Source);
        // Cured of the poison: the sleep it held ends too.
        Assert.DoesNotContain(Condition.Unconscious, sheet.WithoutCondition(Condition.Poisoned).ActiveConditions);
    }

    [Fact]
    public void AConditionHeldByAnother_EndsWithItInTheFight()
    {
        var fight = ThorinFirst("pseudodragon");
        fight.MonsterSaveAttack(fight.Enemies[0], Action("pseudodragon", "sting"), fight.Player);
        fight.Player.Conditions = fight.Player.Conditions.Without(Condition.Poisoned);
        fight.EndUnheldConditions();
        Assert.False(fight.Player.Conditions.Has(Condition.Unconscious), Text(fight));
        Assert.Contains("n’a plus l’état Inconscient (plus Empoisonné)", Text(fight));
    }

    [Theory]
    [InlineData("phase-spider", "bite")]
    [InlineData("vampire-familiar", "umbral-dagger")]
    public void DroppedToZero_ByAPoisonousBite_IsStable_PoisonedForAnHour_AndParalyzedWhilePoisoned(string monster, string attack)
    {
        var definition = Catalog.Monsters[monster].Attacks.Single(a => a.Id == attack);
        Assert.Null(definition.ConditionOnHit);
        Assert.Equal([Condition.Poisoned, Condition.Paralyzed], definition.OnDropToZero.Select(d => d.Condition));

        // The monster acts first (Initiative 20 against 1): its first attack hits (19) Thorin at 1 Hit Point, the rest misses (1).
        var fight = Fight.Start(Catalog, FightTests.Thorin() with { CurrentHitPoints = 1 }, [new EnemyGroup(monster, 1, CombatRange.Melee)],
            new ScriptedRandomSource([1, 20, 19, .. Enumerable.Repeat(1, 200)]));
        var thorin = fight.Player;
        Assert.Equal(0, thorin.HitPoints);
        Assert.True(thorin.Stable, Text(fight));
        Assert.True(thorin.Conditions.Has(Condition.Poisoned) && thorin.Conditions.Has(Condition.Paralyzed), Text(fight));

        var after = Srd521.Game.Srd521PlayerCharacter.AfterFight(fight.ResultingSheet, dead: false, heldTheField: false);
        Assert.Equal(60, after.MinutesLeft(TimedEffect.Of(Condition.Poisoned)));
        Assert.Contains(Condition.Paralyzed, after.ActiveConditions);
        Assert.DoesNotContain(Condition.Paralyzed, after.WithoutCondition(Condition.Poisoned).ActiveConditions);
    }

    [Fact]
    public void LamiasCorruptingTouch_CharmsAndPoisonsForAnHour_TheLamiasDamageDoesNotEndIt()
    {
        var fight = ThorinFirst("lamia");
        var lamia = fight.Enemies[0];
        fight.MonsterSaveAttack(lamia, Action("lamia", "corrupting-touch"), fight.Player);
        Assert.True(fight.Player.Conditions.Has(Condition.Charmed) && fight.Player.Conditions.Has(Condition.Poisoned), Text(fight));
        fight.OnDamaged(lamia, fight.Player, 5);
        Assert.True(fight.Player.Conditions.Has(Condition.Charmed), Text(fight));

        var sheet = fight.ResultingSheet;
        Assert.Equal(60, sheet.MinutesLeft(TimedEffect.Of(Condition.Charmed)));
        Assert.DoesNotContain(Condition.Poisoned, sheet.WithoutCondition(Condition.Charmed).ActiveConditions);
    }

    [Fact]
    public void IncubusNightmare_SleepsATargetOf20HitPointsOrFewer_DamagesTheOthers()
    {
        var nightmare = Action("incubus", "nightmare");
        Assert.True(nightmare.BonusAction);

        var low = ThorinFirst("incubus", FightTests.Thorin() with { CurrentHitPoints = 8 });
        low.MonsterSaveAttack(low.Enemies[0], nightmare, low.Player);
        Assert.Equal(8, low.Player.HitPoints);
        Assert.True(low.Player.Conditions.Has(Condition.Unconscious), Text(low));
        Assert.Equal(60, low.ResultingSheet.MinutesLeft(TimedEffect.Of(Condition.Unconscious)));

        var high = ThorinFirst("incubus", Builds.AtLevel(FightTests.Thorin(), 5, Catalog));
        int before = high.Player.HitPoints;
        Assert.True(before > 20);
        high.MonsterSaveAttack(high.Enemies[0], nightmare, high.Player);
        Assert.False(high.Player.Conditions.Has(Condition.Unconscious), Text(high));
        Assert.True(high.Player.HitPoints < before, Text(high));
    }

    [Fact]
    public void VampiresCharm_Lasts24Hours_ItsOwnBiteDoesNotEndIt()
    {
        var charm = Action("vampire", "charm");
        Assert.Equal((true, true, CharmBreak.NotByCharmer), (charm.Magical, charm.TargetAdvantage, charm.CharmBreak));

        var fight = ThorinFirst("vampire");
        var vampire = fight.Enemies[0];
        fight.MonsterSaveAttack(vampire, charm, fight.Player);
        Assert.True(fight.Player.Conditions.Has(Condition.Charmed), Text(fight));
        Assert.Equal(vampire.Id, fight.Player.CharmedBy);
        fight.OnDamaged(vampire, fight.Player, 5);
        Assert.True(fight.Player.Conditions.Has(Condition.Charmed), Text(fight));
        Assert.Equal(24 * 60, fight.ResultingSheet.MinutesLeft(TimedEffect.Of(Condition.Charmed)));
    }

    [Fact]
    public void PiratesEnthrallingPanache_EndsAtThePiratesNextTurn()
    {
        var panache = Action("pirate", "enthralling-panache");
        Assert.Equal((ConditionEnd.SourceTurnStart, false), (panache.Until!.Value, panache.RepeatSave));
    }
}
