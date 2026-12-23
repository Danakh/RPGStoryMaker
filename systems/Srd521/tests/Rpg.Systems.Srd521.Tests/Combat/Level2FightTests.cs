using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Level 2 features in a fight: the Fighter's Action Surge, the Rogue's Cunning Action.</summary>
public class Level2FightTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    internal static CharacterSheet Level2(CharacterSheet sheet) => Advancement.Apply(sheet with { Experience = 300 }, Catalog).Sheet;

    /// <summary>A gnoll warrior (27 HP: it survives two hits) at <paramref name="range"/>; the player character acts first.</summary>
    private static Fight Start(CharacterSheet sheet, CombatRange range) =>
        Fight.Start(Catalog, sheet, [new EnemyGroup("gnoll-warrior", 1, range)], new SeededRandomSource(7)) is var fight && fight.Current == fight.Player
            ? fight
            : throw new InvalidOperationException("The gnoll acted first with this seed.");

    [Fact]
    public void ActionSurge_GivesOneMoreAction_OncePerRest()
    {
        var fight = Start(Level2(FightTests.Thorin()), CombatRange.Melee);
        var pc = fight.Player;
        Assert.Equal(1, fight.RemainingActionSurges);
        // Before the action: nothing to add to.
        Assert.Throws<LocalizedException>(fight.ActionSurge);

        fight.Attack("greatsword", fight.Enemies[0].Id);
        Assert.True(pc.ActionUsed);
        fight.ActionSurge();
        Assert.False(pc.ActionUsed);
        Assert.Equal(0, fight.RemainingActionSurges);
        Assert.Contains("Thorin — Fougue : une action de plus ce tour-ci.", fight.Log.Select(e => e.Text.French));
        fight.Attack("greatsword", fight.Enemies[0].Id);
        Assert.Throws<LocalizedException>(fight.ActionSurge);

        // Expended on the sheet, regained by a Short Rest.
        var sheet = fight.ResultingSheet;
        Assert.Equal(1, sheet.ExpendedUses.GetValueOrDefault(CharacterStats.ActionSurgeId));
        var rested = Rests.ShortRest(CharacterEvaluator.Evaluate(sheet, Catalog).Stats!, new SeededRandomSource(1), maxHitDice: 0).Sheet;
        Assert.Equal(0, rested.ExpendedUses.GetValueOrDefault(CharacterStats.ActionSurgeId));
    }

    [Fact]
    public void ActionSurge_IsNotForTheMagicAction_AndNeedsTheFeature()
    {
        var level1 = Start(FightTests.Thorin(), CombatRange.Melee);
        level1.Attack("greatsword", level1.Enemies[0].Id);
        Assert.Contains("Fougue absente", Assert.Throws<LocalizedException>(level1.ActionSurge).Text.French);

        var surged = Fight.Restore(Catalog, Start(Level2(FightTests.Thorin()), CombatRange.Melee).Save(), new SeededRandomSource(1));
        surged.Attack("greatsword", surged.Enemies[0].Id);
        surged.ActionSurge();
        // Saved and restored mid-turn: the surge is remembered.
        var restored = Fight.Restore(Catalog, surged.Save(), new SeededRandomSource(1));
        Assert.Throws<LocalizedException>(restored.ActionSurge);
    }

    [Fact]
    public void CunningAction_DashesAndDisengagesAsABonusAction()
    {
        var fight = Start(Level2(FightTests.Pip()), CombatRange.Far);
        var pc = fight.Player;
        Assert.True(fight.HasCunningAction);
        int movement = pc.MovementLeft;

        fight.Dash(bonusAction: true);
        Assert.True(pc.BonusActionUsed);
        Assert.False(pc.ActionUsed);
        Assert.Equal(2 * movement, pc.MovementLeft);
        Assert.Contains("Pip entreprend l’action Pointe (Ruse).", fight.Log.Select(e => e.Text.French));
        Assert.Throws<LocalizedException>(() => fight.Disengage(bonusAction: true));

        var level1 = Start(FightTests.Pip(), CombatRange.Far);
        Assert.False(level1.HasCunningAction);
        Assert.Throws<LocalizedException>(() => level1.Dash(bonusAction: true));
    }

    [Fact]
    public void Commands_UseActionSurgeAndCunningAction()
    {
        var thorin = Start(Level2(FightTests.Thorin()), CombatRange.Melee);
        Assert.Contains("Fougue ×1", FightCommands.Status(thorin).French);
        FightCommands.Execute(thorin, "attaque 1 1");
        FightCommands.Execute(thorin, "action surge");
        Assert.False(thorin.Player.ActionUsed);
        Assert.DoesNotContain("Fougue ×", FightCommands.Status(thorin).French);

        var pip = Start(Level2(FightTests.Pip()), CombatRange.Near);
        FightCommands.Execute(pip, "désengagement bonus");
        Assert.True(pip.Player.Disengaged && pip.Player.BonusActionUsed && !pip.Player.ActionUsed);
    }

    [Fact]
    public void AutomaticTurns_UseActionSurge()
    {
        var fight = Start(Level2(FightTests.Thorin()), CombatRange.Melee);
        CombatTactics.PlayPlayerTurn(fight);
        Assert.Contains(fight.Log, e => e.Text.French.Contains("Fougue"));
    }

    private static CharacterSheet Mira2() => Level2(Game.SpellActionTests.Mira());

    [Fact]
    public void DivineSpark_HealsTheCharacter_OrBurnsAnEnemyWithinThirtyFeet()
    {
        var fight = Start(Mira2() with { CurrentHitPoints = 5 }, CombatRange.Far);
        var pc = fight.Player;
        Assert.Equal(2, fight.RemainingChannelDivinity);
        Assert.NotNull(fight.CanDivineSpark(fight.Enemies[0].Id)); // 60 ft away

        fight.DivineSpark(null);

        Assert.True(pc.HitPoints > 5);
        Assert.True(pc.ActionUsed);
        Assert.Equal(1, fight.RemainingChannelDivinity);
        Assert.Contains(fight.Log, e => e.Text.French.StartsWith("Mira — Conduit divin, Étincelle divine : 1d8 ["));
        Assert.NotNull(fight.CanDivineSpark(null)); // the action is used

        var melee = Start(Mira2(), CombatRange.Melee);
        Assert.NotNull(melee.CanDivineSpark(null)); // full Hit Points
        melee.DivineSpark(melee.Enemies[0].Id);
        Assert.Contains(melee.Log, e => e.Text.French == "Mira — Conduit divin, Étincelle divine → Combattant gnoll.");
        Assert.Contains(melee.Log, e => e.Text.French.Contains("jet de sauvegarde de Constitution"));
        Assert.Contains(melee.Log, e => e.Text.French.Contains("radiants"));
    }

    [Fact]
    public void TurnUndead_MakesAFailedUndeadFlee_UntilItTakesDamage()
    {
        // Initiative: Mira 20, zombie 1; the zombie's Wisdom save: 1; then attack and damage dice.
        var fight = Fight.Start(Catalog, Mira2(), [new EnemyGroup("zombie", 1, CombatRange.Melee)],
            new ScriptedRandomSource([20, 1, 1, 20, 6, 6, 6, 6, 6, 6]));
        var zombie = fight.Enemies[0];
        Assert.NotNull(Start(Mira2(), CombatRange.Melee).CanTurnUndead()); // a gnoll is no Undead

        fight.TurnUndead();
        Assert.True(zombie.Conditions.Has(Srd521.Conditions.Condition.Frightened) && zombie.Incapacitated);
        Assert.NotNull(fight.CanTurnUndead()); // already turned

        fight.EndTurn();
        Assert.Equal(30, fight.Distance(fight.Player, zombie));
        Assert.Contains(fight.Log, e => e.Text.French == "Zombi, renvoyé, s’enfuit (proche (9 m)).");
        var restored = Fight.Restore(Catalog, fight.Save(), new ScriptedRandomSource([20, 6, 6, 6, 6]));
        Assert.True(restored.Enemies[0].Incapacitated);

        // Damage ends it: Mira closes in and hits with her mace (a natural 20).
        var turned = restored.Enemies[0];
        restored.Approach(turned.Id);
        restored.Attack("mace", turned.Id);
        Assert.True(turned.HitPoints < turned.MaxHitPoints);
        Assert.False(turned.Incapacitated);
        Assert.Contains(restored.Log, e => e.Text.French == "  Zombi n’est plus renvoyé (dégâts).");
    }
}
