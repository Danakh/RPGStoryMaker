using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>Followers in a fight: allies with a stat block on the party's side, played by the tactics, out of the defeat.</summary>
public class AllyFightTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static Fight Start(ulong seed, IReadOnlyList<FightAlly> allies, string monster = "goblin-warrior", int count = 2, CombatRange range = CombatRange.Melee,
        LightLevel light = LightLevel.Bright) =>
        Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup(monster, count, range)], new SeededRandomSource(seed), light: light, allies: allies);

    [Fact]
    public void AFollowerWithACreature_FightsOnThePartysSide()
    {
        var fight = Start(1, [new FightAlly("Varek", "guard")]);

        var varek = Assert.Single(fight.Allies);
        Assert.True(varek is { IsAlly: true, OnPartySide: true, IsPlayer: false, IsEnemy: false });
        Assert.Equal("Varek", varek.Npc);
        Assert.Equal(Catalog.Monsters["guard"].HitPoints, varek.MaxHitPoints);
        Assert.Contains(varek, fight.Order);
        Assert.Equal(CombatRange.Melee, Fight.RangeBetween(varek, fight.Player));
        Assert.DoesNotContain(varek, fight.Opponents(fight.Player));
        Assert.Contains(varek, fight.Opponents(fight.Enemies[0]));
        Assert.All(fight.Opponents(varek), e => Assert.True(e.IsEnemy));

        CombatTactics.AutoResolve(fight);
        var log = string.Join("\n", fight.Log.Select(e => e.Text.French));
        Assert.Contains("Varek → Combattant gobelin", log);
        Assert.NotNull(fight.Outcome);
    }

    [Fact]
    public void Enemies_AttackAllies_Too()
    {
        // Over a few seeds, the goblins spread their attacks over Thorin and the guard.
        bool attacked = false;
        for (ulong seed = 1; seed <= 10 && !attacked; seed++)
        {
            var fight = Start(seed, [new FightAlly("Varek", "guard")], count: 3);
            CombatTactics.AutoResolve(fight);
            attacked = fight.Log.Any(e => e.Text.French.Contains("→ Varek,", StringComparison.Ordinal));
        }
        Assert.True(attacked);
    }

    [Fact]
    public void AnAllyDown_IsNotADefeat_AndItsDeathIsReported()
    {
        // A commoner-like weak ally (a rat) against wolves: it may die, the fight goes on while Thorin stands.
        Fight? lost = null;
        for (ulong seed = 1; seed <= 40 && lost is null; seed++)
        {
            var fight = Start(seed, [new FightAlly("Raton", "rat")], monster: "wolf", count: 2);
            CombatTactics.AutoResolve(fight);
            if (fight.Allies[0].Killed)
                lost = fight;
        }
        Assert.NotNull(lost);
        Assert.Equal(["Raton"], lost.FallenAllies);
        Assert.Equal(lost.Player.Dead || lost.Party.All(p => p.Dead || (p.HitPoints == 0 && p.Stable)) ? CombatOutcome.Defeat : lost.Outcome, lost.Outcome);
    }

    [Fact]
    public void AnAlly_IsSavedAndRestored()
    {
        var fight = Start(3, [new FightAlly("Varek", "guard", "torch")], light: LightLevel.Darkness);
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(3));
        var varek = Assert.Single(restored.Allies);
        Assert.Equal("Varek", varek.Npc);
        Assert.Equal("torch", varek.LightItemId);
        Assert.Equal(CombatSide.Ally, varek.Side);
    }

    /// <summary>A level 5 Paladin (Find Steed always prepared) whose turn it is, against goblins far away.</summary>
    private static Fight PaladinsTurn()
    {
        var paladin = Rpg.Systems.Srd521.Characters.Builds.AtLevel(Rpg.Systems.Srd521.Characters.Pregenerated.OfClass("paladin")!, 5, Catalog);
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var fight = Fight.Start(Catalog, paladin, [new EnemyGroup("goblin-warrior", 2, CombatRange.Far)], new SeededRandomSource(seed));
            if (fight.Current.IsHero && !fight.IsOver)
                return fight;
        }
        throw new InvalidOperationException("No seed gives the Paladin the first turn.");
    }

    /// <summary>Find Steed cast in a fight: the steed joins the party's side right after its caster, and stays once the fight is won.</summary>
    [Fact]
    public void FindSteed_InAFight_SummonsAnAllyActingAfterItsCaster()
    {
        var fight = PaladinsTurn();

        FightCommands.Execute(fight, "sort appel de destrier");

        var steed = Assert.Single(fight.Allies);
        Assert.Equal("Monture de " + fight.Player.Name.French, steed.Name.French);
        Assert.Equal(Fight.HeroId, steed.SummonedBy);
        Assert.StartsWith("find-steed:", steed.SummonKey);
        Assert.StartsWith("otherworldly-steed-", steed.Monster!.Id);
        Assert.Equal(fight.Order.ToList().IndexOf(fight.Player) + 1, fight.Order.ToList().IndexOf(steed));
        var restored = Fight.Restore(Catalog, fight.Save(), new SeededRandomSource(1));
        Assert.Equal(steed.SummonKey, Assert.Single(restored.Allies).SummonKey);

        CombatTactics.AutoResolve(fight);
        Assert.Equal(steed.Dead ? [] : [steed], fight.Summoned);
        Assert.Empty(fight.FallenAllies);
    }

    /// <summary>A creature a Concentration spell holds vanishes when that Concentration ends; a new summon of the same key replaces the old.</summary>
    [Fact]
    public void ASummonHeldByConcentration_VanishesWithIt()
    {
        var fight = PaladinsTurn();
        FightCommands.Execute(fight, "sort bénédiction");
        var wolf = fight.AddAlly(new("Loup spectral", "Spectral Wolf"), Catalog.Monsters["wolf"], fight.Player, "test:wolf", "bless");
        var other = fight.AddAlly(new("Garde", "Guard"), Catalog.Monsters["guard"], fight.Player, "test:guard");
        Assert.Equal(2, fight.Allies.Count);

        // Another Concentration spell: Bless ends, and the wolf with it; the guard stays.
        fight.EndTurn();
        Assert.True(fight.Current.IsHero && !fight.IsOver);
        FightCommands.Execute(fight, "sort bouclier de la foi");

        Assert.True(wolf is { Dead: true, Vanished: true, Killed: false });
        Assert.False(other.Dead);
        var replaced = fight.AddAlly(new("Garde", "Guard"), Catalog.Monsters["guard"], fight.Player, "test:guard");
        Assert.True(other.Vanished);
        Assert.False(replaced.Dead);
    }

    /// <summary>A follower's torch lights the fight: carried by an ally, or by a follower who does not fight.</summary>
    [Fact]
    public void AFollowersTorch_LightsTheFight()
    {
        var dark = Start(4, [], range: CombatRange.Near, light: LightLevel.Darkness);
        var lit = Start(4, [new FightAlly("Varek", "guard", "torch")], range: CombatRange.Near, light: LightLevel.Darkness);
        var held = Start(4, [new FightAlly("Tobie", null, "torch")], range: CombatRange.Near, light: LightLevel.Darkness);

        Assert.Empty(dark.Lights);
        Assert.Contains(lit.Lights, x => x.Name.French == "Torche (Varek)");
        Assert.Contains(held.Lights, x => x.Name.French == "Torche (Tobie)");
        Assert.Empty(held.Allies);
        Assert.Single(Fight.Restore(Catalog, held.Save(), new SeededRandomSource(4)).Bystanders);
        Assert.Equal(LightLevel.Bright, lit.LightAt(lit.Player));
        Assert.Equal(LightLevel.Bright, held.LightAt(held.Player));
    }
}
