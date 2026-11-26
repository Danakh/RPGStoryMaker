using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Legendary Actions (SRD 5.2.1, milestone 2b): the aboleth (Lash, Psychic Drain) and the unicorn (Charging Horn,
/// Shimmering Shield), and the lair variant (more uses, more Legendary Resistance uses a day, more victory XP; the
/// SRD 5.2.1 has no separate lair actions).
/// </summary>
public class LegendaryActionTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    /// <summary>Every roll a 1 (always misses, always fails): deterministic, side-effect-free rounds.</summary>
    private static ScriptedRandomSource Misses() => new(Enumerable.Repeat(1, 2000).ToArray());

    private static string Text(Fight fight) => string.Join("\n", fight.Log.Select(e => e.Text.French));

    // Only the header Say() ("<monster> — action Légendaire : <option> (<n> restante(s))."): an attack resolved through it
    // (Lash, Charging Horn) also tags its own log line "(action Légendaire)", which this must not count twice.
    private static int LegendaryLines(Fight fight) => fight.Log.Count(e => e.Text.French.Contains("— action Légendaire :"));

    [Fact]
    public void TheAboleth_HasLashAndPsychicDrainAsDataDrivenLegendaryOptions()
    {
        var aboleth = Catalog.Monsters["aboleth"];
        Assert.Equal(7200, aboleth.ExperienceInLair);
        Assert.Equal(4, aboleth.Traits.OfType<LegendaryResistanceTrait>().Single().PerDayInLair);
        var legendary = aboleth.LegendaryActions!;
        Assert.Equal((3, 4), (legendary.Uses, legendary.UsesInLair));
        var lash = Assert.IsType<AttackLegendaryAction>(legendary.Options.Single(o => o.Id == "lash"));
        Assert.Equal("tentacle", lash.AttackId);
        var drain = Assert.IsType<SaveAttackLegendaryAction>(legendary.Options.Single(o => o.Id == "psychic-drain"));
        Assert.Equal(("consume-memories", "1d10"), (drain.SaveAttackId, drain.Heal));
    }

    [Fact]
    public void TheUnicorn_HasChargingHornAndShimmeringShieldAsDataDrivenLegendaryOptions()
    {
        var unicorn = Catalog.Monsters["unicorn"];
        Assert.Null(unicorn.ExperienceInLair);
        Assert.Null(unicorn.Traits.OfType<LegendaryResistanceTrait>().Single().PerDayInLair);
        var legendary = unicorn.LegendaryActions!;
        Assert.Equal((3, (int?)null), (legendary.Uses, legendary.UsesInLair));
        var horn = Assert.IsType<MoveLegendaryAction>(legendary.Options.Single(o => o.Id == "charging-horn"));
        Assert.Equal("radiant-horn", horn.AttackId);
        var shield = Assert.IsType<HealLegendaryAction>(legendary.Options.Single(o => o.Id == "shimmering-shield"));
        Assert.True(shield.OncePerRound);
        Assert.Equal("3d6", shield.TemporaryHitPoints);
    }

    // ───────────── After another creature's turn, regained at its own, Incapacitated blocks it ─────────────

    [Fact]
    public void AnAboleth_TakesALegendaryAction_RightAfterAnotherCreaturesTurn()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("aboleth", 1, CombatRange.Melee)], Misses());
        var aboleth = fight.Enemies[0];
        int before = LegendaryLines(fight);
        fight.EndTurn(); // Thorin does nothing; the aboleth strikes right after with Lash (no Charmed/Grappled target yet).
        Assert.Equal(1, LegendaryLines(fight) - before);
        Assert.Contains("Coup de tentacule", Text(fight));
        // Its own turn (within the same EndTurn call) regains every expended use.
        Assert.Equal(3, fight.LegendaryActionsLeft(aboleth));
    }

    [Fact]
    public void AnIncapacitatedAboleth_TakesNoLegendaryAction()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("aboleth", 1, CombatRange.Melee)], Misses());
        var aboleth = fight.Enemies[0];
        aboleth.Conditions = aboleth.Conditions.With(Condition.Incapacitated);
        fight.TakeLegendaryAction(aboleth);
        Assert.Equal(0, LegendaryLines(fight));
        Assert.Equal(3, fight.LegendaryActionsLeft(aboleth));
    }

    /// <summary>Four other combatants (more than its 3 uses): exactly 3 Legendary Actions happen in the round, never 4 — the cap holds.</summary>
    [Fact]
    public void AnAboleth_TakesAtMostThreeLegendaryActionsPerRound()
    {
        var allies = new[] { "a", "b", "c" }.Select(id => new FightAlly(id, "wolf")).ToList();
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("aboleth", 1, CombatRange.Melee)], Misses(), allies: allies);
        int before = LegendaryLines(fight);
        // Whatever Fight.Start already ran, this EndTurn call completes exactly one lap of the Initiative order back to
        // Thorin's next turn: Thorin, the 3 wolves and the aboleth each act exactly once more in between.
        fight.EndTurn();
        Assert.Equal(3, LegendaryLines(fight) - before);
    }

    /// <summary>The same four others, in the aboleth's lair: all 4 Legendary Actions happen in the round.</summary>
    [Fact]
    public void AnAboleth_InItsLair_TakesFourLegendaryActionsPerRound()
    {
        var allies = new[] { "a", "b", "c" }.Select(id => new FightAlly(id, "wolf")).ToList();
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("aboleth", 1, CombatRange.Melee)], Misses(), allies: allies, lair: true);
        int before = LegendaryLines(fight);
        fight.EndTurn();
        Assert.Equal(4, LegendaryLines(fight) - before);
        Assert.Contains("Combat dans l’antre", Text(fight));
    }

    // ───────────── Psychic Drain only with a Charmed or Grappled target ─────────────

    [Fact]
    public void AnAboleth_PicksLash_WithoutACharmedOrGrappledTarget()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("aboleth", 1, CombatRange.Melee)], Misses());
        var aboleth = fight.Enemies[0];
        var plan = CombatTactics.BestLegendaryAction(fight, aboleth);
        Assert.Equal("lash", plan!.Value.Option.Id);
    }

    [Fact]
    public void AnAboleth_PicksPsychicDrain_OnlyWithAGrappledTarget_AndHealsRegardlessOfTheSave()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("aboleth", 1, CombatRange.Melee)], Misses());
        var aboleth = fight.Enemies[0];
        fight.Player.GrappledBy = aboleth.Id;
        fight.Player.Conditions = fight.Player.Conditions.With(Condition.Grappled);
        var plan = CombatTactics.BestLegendaryAction(fight, aboleth);
        Assert.Equal("psychic-drain", plan!.Value.Option.Id);
        Assert.Equal(fight.Player.Id, plan.Value.Target.Id);

        aboleth.HitPoints -= 20;
        int before = aboleth.HitPoints;
        fight.TakeLegendaryAction(aboleth);
        Assert.True(aboleth.HitPoints > before, Text(fight)); // 1d10 [1] = 1, regardless of Thorin's (failed) Intelligence save.
        Assert.Contains("Succion psychique", Text(fight));
        Assert.Contains("récupère", Text(fight));
    }

    // ───────────── The unicorn: Charging Horn, Shimmering Shield only once a round ─────────────

    [Fact]
    public void AUnicorn_TakesALegendaryAction_RightAfterAnotherCreaturesTurn()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("unicorn", 1, CombatRange.Melee)], Misses());
        var unicorn = fight.Enemies[0];
        fight.EndTurn();
        Assert.Equal(1, LegendaryLines(fight));
        Assert.Equal(3, fight.LegendaryActionsLeft(unicorn));
    }

    [Fact]
    public void AnIncapacitatedUnicorn_TakesNoLegendaryAction()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("unicorn", 1, CombatRange.Melee)], Misses());
        var unicorn = fight.Enemies[0];
        unicorn.Conditions = unicorn.Conditions.With(Condition.Incapacitated);
        fight.TakeLegendaryAction(unicorn);
        Assert.Equal(0, LegendaryLines(fight));
    }

    [Fact]
    public void AUnicorn_TakesAtMostThreeLegendaryActionsPerRound()
    {
        var allies = new[] { "a", "b", "c" }.Select(id => new FightAlly(id, "wolf")).ToList();
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("unicorn", 1, CombatRange.Melee)], Misses(), allies: allies);
        int before = LegendaryLines(fight);
        fight.EndTurn();
        Assert.Equal(3, LegendaryLines(fight) - before);
    }

    /// <summary>Shimmering Shield grants Temporary Hit Points once; a second and third attempt use Charging Horn instead.</summary>
    [Fact]
    public void AUnicorn_TakesShimmeringShieldAtMostOnceARound_ThenChargingHorn()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("unicorn", 1, CombatRange.Melee)], Misses());
        var unicorn = fight.Enemies[0];
        fight.TakeLegendaryAction(unicorn);
        Assert.Contains("Pavois chatoyant", Text(fight));
        Assert.True(unicorn.TemporaryHitPoints > 0, Text(fight));

        fight.TakeLegendaryAction(unicorn);
        fight.TakeLegendaryAction(unicorn);
        Assert.Equal(1, Text(fight).Split("Pavois chatoyant").Length - 1);
        Assert.Contains("Corne la première", Text(fight));
        Assert.Equal(0, fight.LegendaryActionsLeft(unicorn));
    }

    // ───────────── Save and restore mid-round keep the remaining uses ─────────────

    [Fact]
    public void ALegendaryMonsters_RemainingUses_SurviveASaveAndRestoreMidRound()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("aboleth", 1, CombatRange.Melee)], Misses());
        var aboleth = fight.Enemies[0];
        fight.TakeLegendaryAction(aboleth);
        fight.TakeLegendaryAction(aboleth);
        Assert.Equal(1, fight.LegendaryActionsLeft(aboleth));

        var restored = Fight.Restore(Catalog, fight.Save(), Misses());
        Assert.Equal(1, restored.LegendaryActionsLeft(restored.Enemies[0]));
        Assert.Equal(fight.Round, restored.Round);
    }

    [Fact]
    public void AUnicorns_OncePerRoundOption_SurvivesASaveAndRestore()
    {
        var fight = Fight.Start(Catalog, FightTests.Thorin(), [new EnemyGroup("unicorn", 1, CombatRange.Melee)], Misses());
        var unicorn = fight.Enemies[0];
        fight.TakeLegendaryAction(unicorn); // Shimmering Shield: the highest-scoring option the first time.
        var shield = Catalog.Monsters["unicorn"].LegendaryActions!.Options.Single(o => o.Id == "shimmering-shield");
        Assert.True(fight.LegendaryOptionSpent(unicorn, shield));

        var restored = Fight.Restore(Catalog, fight.Save(), Misses());
        Assert.True(restored.LegendaryOptionSpent(restored.Enemies[0], shield));
    }
}
