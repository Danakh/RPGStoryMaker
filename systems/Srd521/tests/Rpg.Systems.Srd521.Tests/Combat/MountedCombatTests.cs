using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>SRD "Mounted Combat" on zones: a controlled mount carries its rider at its Speed and acts on the rider's turn.</summary>
public class MountedCombatTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>A level 5 Paladin whose turn it is, with the steed of Find Steed at their side.</summary>
    private static Fight PaladinWithSteed()
    {
        var paladin = Builds.AtLevel(Pregenerated.OfClass("paladin")!, 5, Catalog);
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var fight = Fight.Start(Catalog, paladin, [new EnemyGroup("goblin-warrior", 2, CombatRange.Far)], new SeededRandomSource(seed),
                allies: [new FightAlly(Fight.SteedName(paladin.Name)[Rpg.Localization.Language.French], "otherworldly-steed-2", SummonKey: Fight.SteedKey(paladin))]);
            if (fight.Current.IsHero && !fight.IsOver)
                return fight;
        }
        throw new InvalidOperationException("No seed gives the Paladin the first turn.");
    }

    [Fact]
    public void ARider_MovesAtTheMountsSpeed_AndTheMountActsOnTheirTurn()
    {
        var fight = PaladinWithSteed();
        var steed = Assert.Single(fight.Allies);
        int onFoot = fight.Speed(fight.Player);
        Assert.Contains(steed, fight.Mountable());

        FightCommands.Execute(fight, "monter monture");

        Assert.Same(steed, fight.MountOf(fight.Player));
        Assert.Equal(Catalog.Monsters["otherworldly-steed-2"].Speed, fight.Speed(fight.Player));
        Assert.Equal(fight.Speed(steed) - onFoot / 2, fight.Player.MovementLeft);
        Assert.Empty(fight.Mountable());
        // The steed's action, on the rider's turn: Dash gives its Speed again, once.
        int before = fight.Player.MovementLeft;
        FightCommands.Execute(fight, "monture pointe");
        Assert.Equal(before + fight.Speed(steed), fight.Player.MovementLeft);
        Assert.NotNull(fight.CanMountAct(Fight.MountAction.Dodge));

        // Saved and restored in the saddle.
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(5));
        Assert.Equal(steed.Id, restored.MountOf(restored.Player)?.Id);

        // A controlled mount does not take a turn of its own.
        int logged = fight.Log.Count;
        fight.EndTurn();
        Assert.DoesNotContain(fight.Log.Skip(logged), e => e.Text.French.StartsWith(steed.Name.French + " →", StringComparison.Ordinal));
        if (!fight.IsOver && fight.MountOf(fight.Player) is not null)
        {
            Assert.Null(fight.CanMountAct(Fight.MountAction.Dash));
            FightCommands.Execute(fight, "descendre");
            Assert.Null(fight.MountOf(fight.Player));
            Assert.Equal(onFoot, fight.Speed(fight.Player));
        }
    }

    [Fact]
    public void AMountDown_ThrowsItsRider()
    {
        var fight = PaladinWithSteed();
        FightCommands.Execute(fight, "mount");
        var steed = fight.Allies[0];
        var state = fight.Save();
        var felled = state with
        {
            Combatants = [.. state.Combatants.Select(c => c.Id == steed.Id ? c with { HitPoints = 0, Dead = true } : c)],
        };
        var restored = Fight.Restore(Catalog, felled, new SeededRandomSource(2));

        restored.EndTurn();

        Assert.Null(restored.MountOf(restored.Player));
        Assert.Contains(restored.Log, e => e.Text.French.Contains("tombe de " + steed.Name.French, StringComparison.Ordinal));
    }

    [Fact]
    public void Mounting_NeedsALargerAllyWithinReach()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("goblin-warrior", 1, CombatRange.Far)], new SeededRandomSource(1),
            allies: [new FightAlly("Raton", "rat")]);
        Assert.NotNull(fight.CanMount(fight.Allies[0].Id));
        Assert.Empty(fight.Mountable());
    }
}
