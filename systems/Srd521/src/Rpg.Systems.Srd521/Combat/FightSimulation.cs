using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>A planned fight of an adventure, played many times by one character (and companions), both sides automatic.</summary>
/// <param name="HitPointsLeft">Average share of the hero's Hit Points left after a victory (0–1); 0 when none was won.</param>
/// <param name="Rounds">Average length of the fights, in rounds.</param>
/// <param name="Allies">Names of the scene's NPCs who fought at the party's side, joined by commas ("" when none).</param>
public sealed record SimulatedFight(string SceneId, LocalizedText Label, EncounterDifficulty Difficulty, int Runs, int Victories, int Deaths,
    double HitPointsLeft, double Rounds, string Allies = "")
{
    /// <summary>Share of the fights won (0–1).</summary>
    public double WinRate => Runs == 0 ? 0 : (double)Victories / Runs;

    /// <summary>Share of the fights that killed the hero (0–1); the other defeats leave them Stable, or they fled.</summary>
    public double DeathRate => Runs == 0 ? 0 : (double)Deaths / Runs;
}

/// <summary>
/// Balance by simulation: the planned fights of an adventure resolved with <see cref="CombatTactics.AutoResolve"/> over many
/// seeds, each from full resources (in bright light, or the scene's own with sceneLight). No model, no GM: the numbers only say whether the rules give a
/// character a chance.
/// </summary>
public static class FightSimulation
{
    /// <summary>The enemy groups of a planned fight, as the engine starts them (default distance: near; NPC foes named).</summary>
    public static IReadOnlyList<EnemyGroup> Groups(Adventure adventure, AdventureEncounter encounter) =>
        [.. encounter.Foes.Select(foe => new EnemyGroup(foe.Creature, foe.Npc is null ? foe.Count : 1,
            foe.Distance is not null && CombatRanges.TryParse(foe.Distance, out var range) ? range : CombatRange.Near,
            foe.Npc is { } npc ? adventure.FindNpc(npc)?.Name.English ?? npc : null))];

    /// <summary>
    /// The scene's NPCs of the adventure who could fight at the party's side if they follow the character: a creature, not
    /// hostile, not a foe of this fight (the siege's guards).
    /// </summary>
    public static IReadOnlyList<FightAlly> Allies(Adventure adventure, AdventureScene scene, AdventureEncounter encounter) =>
        [.. scene.Npcs.Select(adventure.FindNpc).OfType<AdventureNpc>()
            .Where(n => n.Creature is not null && n.Attitude != Rpg.Game.World.NpcAttitude.Hostile && encounter.Foes.All(f => f.Npc != n.Id))
            .Select(n => new FightAlly(n.Name.English, n.Creature))];

    /// <summary>One fight played <paramref name="runs"/> times, with the seeds <paramref name="firstSeed"/>, +1, +2…</summary>
    /// <param name="maps">Fought on a map: its themes, one after the other from seed to seed (<see cref="Rpg.Tactics.MapThemes"/>); empty: the map the content gives the fight, else every theme; null: on zones.</param>
    /// <param name="withAllies">The scene's NPCs who can fight (<see cref="Allies"/>) are at the party's side.</param>
    public static SimulatedFight Run(RulesCatalog catalog, CharacterSheet hero, IReadOnlyList<FightCompanion> companions, Adventure adventure,
        AdventureScene scene, AdventureEncounter encounter, int runs, ulong firstSeed = 1, bool withAllies = false, bool sceneLight = false, IReadOnlyList<string>? maps = null)
    {
        var groups = Groups(adventure, encounter);
        var allies = withAllies ? Allies(adventure, scene, encounter) : [];
        var light = sceneLight ? scene.Light ?? Rpg.Game.World.LightLevel.Bright : Rpg.Game.World.LightLevel.Bright;
        var difficulty = EncounterDifficulty.Evaluate([hero.Level, .. companions.Select(c => c.Sheet.Level)],
            groups.SelectMany(g => Enumerable.Repeat(catalog.Monsters[g.MonsterId], g.Count)));
        // Fights are independent (one seeded source each): played in parallel, summed in seed order.
        var results = new (bool Won, bool Dead, double Left, int Rounds)[runs];
        Parallel.For(0, runs, i =>
        {
            var fight = Fight.Start(catalog, hero, groups, new SeededRandomSource(firstSeed + (ulong)i), light: light, companions: companions, allies: allies,
                map: MapOf(catalog, maps, encounter, groups, light, firstSeed + (ulong)i));
            Resolve(fight);
            var after = fight.ResultingSheet;
            bool won = fight.Outcome == CombatOutcome.Victory;
            results[i] = (won, !won && (after.Dead || fight.Player.Dead), (double)Math.Max(0, after.CurrentHitPoints) / Math.Max(1, fight.Player.MaxHitPoints), fight.Round);
        });
        int victories = results.Count(r => r.Won), deaths = results.Count(r => r.Dead);
        double left = results.Where(r => r.Won).Sum(r => r.Left);
        long rounds = results.Sum(r => (long)r.Rounds);
        return new SimulatedFight(scene.Id, encounter.Label, difficulty, runs, victories, deaths, victories == 0 ? 0 : left / victories, runs == 0 ? 0 : (double)rounds / runs,
            string.Join(", ", allies.Select(a => a.Name)));
    }

    /// <summary>A fight where nobody finds anybody any more is given up after this many rounds: neither won nor lost by a death.</summary>
    private const int MaximumRounds = 100;

    private static void Resolve(Fight fight)
    {
        while (!fight.IsOver && fight.Round <= MaximumRounds)
            CombatTactics.PlayPlayerTurn(fight);
    }

    /// <summary>The map of one seed: the one the content gives the fight, unless themes are asked for, else drawn with dice of its own.</summary>
    private static Rpg.Tactics.TacticalMap? MapOf(RulesCatalog catalog, IReadOnlyList<string>? maps, AdventureEncounter encounter, IReadOnlyList<EnemyGroup> groups, Rpg.Game.World.LightLevel light, ulong seed) =>
        maps is null ? null : maps.Count == 0 ? encounter.Map?.ToMap() ?? MapOf(catalog, Rpg.Tactics.MapThemes.All, encounter, groups, light, seed)
            : Game.BattleMaps.Draw(maps[(int)(seed % (ulong)maps.Count)], light, groups, catalog, new SeededRandomSource(seed + 1_000_000));

    /// <summary>The log of one fight played automatically with <paramref name="seed"/>, to see how a class fares.</summary>
    public static IReadOnlyList<LocalizedText> Log(RulesCatalog catalog, CharacterSheet hero, IReadOnlyList<FightCompanion> companions, Adventure adventure,
        AdventureScene scene, AdventureEncounter encounter, ulong seed, bool withAllies = false, bool sceneLight = false, IReadOnlyList<string>? maps = null)
    {
        var groups = Groups(adventure, encounter);
        var light = sceneLight ? scene.Light ?? Rpg.Game.World.LightLevel.Bright : Rpg.Game.World.LightLevel.Bright;
        var fight = Fight.Start(catalog, hero, groups, new SeededRandomSource(seed), light: light,
            companions: companions, allies: withAllies ? Allies(adventure, scene, encounter) : [], map: MapOf(catalog, maps, encounter, groups, light, seed));
        Resolve(fight);
        return [.. fight.Log.Select(entry => entry.Text)];
    }

    /// <summary>Every planned fight of the adventure, in the order of its scenes.</summary>
    public static IReadOnlyList<SimulatedFight> Run(RulesCatalog catalog, CharacterSheet hero, IReadOnlyList<FightCompanion> companions, Adventure adventure,
        int runs, ulong firstSeed = 1, bool withAllies = false, bool sceneLight = false, IReadOnlyList<string>? maps = null) =>
        [.. adventure.Scenes.SelectMany(scene => scene.Encounters.Select(encounter => Run(catalog, hero, companions, adventure, scene, encounter, runs, firstSeed, withAllies, sceneLight, maps)))];
}
