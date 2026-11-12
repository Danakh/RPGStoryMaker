using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>The automatic turn of a cleric (a game of the automatic player lost by a cleric punching skeletons, lamp in hand).</summary>
public class ClericTacticsTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Mira with her lamp lit in hand: with the shield, no hand is left for the mace.</summary>
    private static CharacterSheet MiraWithLamp()
    {
        var mira = SpellActionTests.Mira();
        mira = mira with { Inventory = [.. mira.Inventory, new InventoryEntry("lamp")] };
        return Equipment.Equip(mira, Catalog, "lamp").Sheet;
    }

    /// <summary>A fight where the character plays first (no enemy acts before their turn).</summary>
    private static Fight FirstTurn(CharacterSheet sheet, EnemyGroup[] groups) => Enumerable.Range(1, 200)
        .Select(seed => Fight.Start(Catalog, sheet, groups, new SeededRandomSource((ulong)seed)))
        .First(f => f.Round == 1 && f.Current == f.Player && f.Log.All(e => !e.Text.French.Contains(" → Mira", StringComparison.Ordinal)));

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    [Fact]
    public void TheLamp_IsSetDown_ToFightWithTheMace()
    {
        // Without her Holy Water: against a skeleton she would throw it first (see below).
        var sheet = MiraWithLamp();
        sheet = sheet with { Inventory = [.. sheet.Inventory.Where(e => e.ItemId != "holy-water")] };
        Assert.Empty(Equipment.WeaponsInHand(sheet, Catalog));
        var fight = FirstTurn(sheet, [new EnemyGroup("skeleton", 1, CombatRange.Melee)]);

        CombatTactics.PlayPlayerTurn(fight);

        var log = Text(fight);
        Assert.Contains("(gratuit)", log);
        Assert.Contains("Masse d’armes", log);
        Assert.DoesNotContain("mains nues", log);
        Assert.Contains("mace", fight.WeaponsInHand.Select(w => w.Id));
    }

    [Fact]
    public void HolyWater_IsThrownAtTheUndead_NotAtOtherCreatures()
    {
        Assert.Contains(MiraWithLamp().Inventory, e => e.ItemId == "holy-water");
        // A zombie: the skeleton is Vulnerable to the mace, which then does better.
        var undead = FirstTurn(MiraWithLamp(), [new EnemyGroup("zombie", 1, CombatRange.Melee)]);
        CombatTactics.PlayPlayerTurn(undead);
        Assert.Contains("Mira lance Eau bénite sur ", Text(undead));
        Assert.DoesNotContain(undead.ResultingSheet.Inventory, e => e.ItemId == "holy-water");

        var goblin = FirstTurn(MiraWithLamp(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Melee)]);
        CombatTactics.PlayPlayerTurn(goblin);
        Assert.DoesNotContain("Eau bénite", Text(goblin));
    }

    [Fact]
    public void AnEnemyFarFromTheMace_GetsSacredFlame()
    {
        var fight = FirstTurn(MiraWithLamp(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Near)]);

        CombatTactics.PlayPlayerTurn(fight);

        var log = Text(fight);
        Assert.Contains("lance Flamme sacrée", log);
        Assert.DoesNotContain("mains nues", log);
        Assert.Contains(fight.HeldLights, l => l.Id == "lamp"); // nothing to gain by setting it down
    }

    [Fact]
    public void SeveralUndead_AreTurned()
    {
        var fight = FirstTurn(Level2FightTests.Level2(MiraWithLamp()),
            [new EnemyGroup("zombie", 2, CombatRange.Near), new EnemyGroup("skeleton", 1, CombatRange.Near)]);

        CombatTactics.PlayPlayerTurn(fight);

        Assert.Contains("Renvoi des morts-vivants", Text(fight));
        Assert.Equal(1, fight.RemainingChannelDivinity);
    }
}
