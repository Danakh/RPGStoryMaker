using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>A planned fight of an adventure, played many times by one character (and companions), both sides automatic.</summary>
/// <param name="HitPointsLeft">Average share of the hero's Hit Points left after a victory (0–1); 0 when none was won.</param>
/// <param name="Rounds">Average length of the fights, in rounds.</param>
public sealed record SimulatedFight(string SceneId, LocalizedText Label, EncounterDifficulty Difficulty, int Runs, int Victories, int Deaths,
    double HitPointsLeft, double Rounds)
{
    /// <summary>Share of the fights won (0–1).</summary>
    public double WinRate => Runs == 0 ? 0 : (double)Victories / Runs;

    /// <summary>Share of the fights that killed the hero (0–1); the other defeats leave them Stable, or they fled.</summary>
    public double DeathRate => Runs == 0 ? 0 : (double)Deaths / Runs;
}

/// <summary>
/// Balance by simulation: the planned fights of an adventure resolved with <see cref="CombatTactics.AutoResolve"/> over many
/// seeds, each from full resources. No model, no GM: the numbers only say whether the rules give a character a chance.
/// </summary>
public static class FightSimulation
{
    /// <summary>The enemy groups of a planned fight, as the engine starts them (default distance: near; NPC foes named).</summary>
    public static IReadOnlyList<EnemyGroup> Groups(Adventure adventure, AdventureEncounter encounter) =>
        [.. encounter.Foes.Select(foe => new EnemyGroup(foe.Creature, foe.Npc is null ? foe.Count : 1,
            foe.Distance is not null && CombatRanges.TryParse(foe.Distance, out var range) ? range : CombatRange.Near,
            foe.Npc is { } npc ? adventure.FindNpc(npc)?.Name.English ?? npc : null))];

    /// <summary>One fight played <paramref name="runs"/> times, with the seeds <paramref name="firstSeed"/>, +1, +2…</summary>
    public static SimulatedFight Run(RulesCatalog catalog, CharacterSheet hero, IReadOnlyList<FightCompanion> companions, Adventure adventure,
        AdventureScene scene, AdventureEncounter encounter, int runs, ulong firstSeed = 1)
    {
        var groups = Groups(adventure, encounter);
        var difficulty = EncounterDifficulty.Evaluate([hero.Level, .. companions.Select(c => c.Sheet.Level)],
            groups.SelectMany(g => Enumerable.Repeat(catalog.Monsters[g.MonsterId], g.Count)));
        // Fights are independent (one seeded source each): played in parallel, summed in seed order.
        var results = new (bool Won, bool Dead, double Left, int Rounds)[runs];
        Parallel.For(0, runs, i =>
        {
            var fight = Fight.Start(catalog, hero, groups, new SeededRandomSource(firstSeed + (ulong)i), companions: companions);
            CombatTactics.AutoResolve(fight);
            var after = fight.ResultingSheet;
            bool won = fight.Outcome == CombatOutcome.Victory;
            results[i] = (won, !won && (after.Dead || fight.Player.Dead), (double)Math.Max(0, after.CurrentHitPoints) / Math.Max(1, fight.Player.MaxHitPoints), fight.Round);
        });
        int victories = results.Count(r => r.Won), deaths = results.Count(r => r.Dead);
        double left = results.Where(r => r.Won).Sum(r => r.Left);
        long rounds = results.Sum(r => (long)r.Rounds);
        return new SimulatedFight(scene.Id, encounter.Label, difficulty, runs, victories, deaths, victories == 0 ? 0 : left / victories, runs == 0 ? 0 : (double)rounds / runs);
    }

    /// <summary>The log of one fight played automatically with <paramref name="seed"/>, to see how a class fares.</summary>
    public static IReadOnlyList<LocalizedText> Log(RulesCatalog catalog, CharacterSheet hero, IReadOnlyList<FightCompanion> companions, Adventure adventure,
        AdventureEncounter encounter, ulong seed)
    {
        var fight = Fight.Start(catalog, hero, Groups(adventure, encounter), new SeededRandomSource(seed), companions: companions);
        CombatTactics.AutoResolve(fight);
        return [.. fight.Log.Select(entry => entry.Text)];
    }

    /// <summary>Every planned fight of the adventure, in the order of its scenes.</summary>
    public static IReadOnlyList<SimulatedFight> Run(RulesCatalog catalog, CharacterSheet hero, IReadOnlyList<FightCompanion> companions, Adventure adventure,
        int runs, ulong firstSeed = 1) =>
        [.. adventure.Scenes.SelectMany(scene => scene.Encounters.Select(encounter => Run(catalog, hero, companions, adventure, scene, encounter, runs, firstSeed)))];
}
