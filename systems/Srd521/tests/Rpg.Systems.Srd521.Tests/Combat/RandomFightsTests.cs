using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Tests.Combat;

/// <summary>
/// Automatic fights drawn at random: every monster against three characters of any class and level, with any tactics, in any
/// conditions, saved and restored on the way. They meet what nobody thought of testing; an error there would hold a player's
/// game in its fight for good.
/// </summary>
public class RandomFightsTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly IReadOnlyList<MonsterDefinition> Monsters = [.. Catalog.Monsters.Values.OrderBy(m => m.Id, StringComparer.Ordinal)];
    private static readonly IReadOnlyList<string> Classes = [.. Catalog.Classes.Keys.Order(StringComparer.Ordinal)];
    private static readonly int[] Levels = [1, 3, 5, 9, 13, 17, 20];
    private static readonly ConcurrentDictionary<(string Class, int Level), CharacterSheet> Sheets = new();

    /// <summary>What became of a fight: <paramref name="Line"/> names it and holds a fingerprint of all that happened in it.</summary>
    private sealed record Played(string Line, string? Error);

    /// <summary>
    /// One fight per monster: enough for an error met often, not for a rare one. After a change of the fights, play more:
    /// RPG_RANDOM_FIGHTS = the seeds to play instead ("1-12": 4,200 fights; with -c Release, three times faster).
    /// RPG_RANDOM_FIGHTS_MONSTERS = only against these ("ogre,werewolf"), to play an error again. RPG_RANDOM_FIGHTS_FILE =
    /// where to write a line per fight: a change that should leave every fight as it was writes the same file before and after.
    /// </summary>
    [Fact]
    public void EveryMonster_FightsAnyParty_WithoutAnError() => PlayAll(onMap: false);

    /// <summary>The same fights on a map drawn at random, every member of the party played by its automatic turn.</summary>
    [Fact]
    public void EveryMonster_FightsAnyParty_OnAMap_WithoutAnError() => PlayAll(onMap: true);

    private static void PlayAll(bool onMap)
    {
        var seeds = (Environment.GetEnvironmentVariable("RPG_RANDOM_FIGHTS") is { Length: > 0 } spec ? spec : "1").Split('-').Select(int.Parse).ToArray();
        var only = Environment.GetEnvironmentVariable("RPG_RANDOM_FIGHTS_MONSTERS") is { Length: > 0 } names ? names.Split(',') : null;
        var fights = from seed in Enumerable.Range(seeds[0], seeds[^1] - seeds[0] + 1) from index in Enumerable.Range(0, Monsters.Count) where only is null || only.Contains(Monsters[index].Id) select (index, seed);

        var played = fights.AsParallel().AsOrdered().Select(f => Play(f.index, f.seed, onMap)).ToList();

        if (Environment.GetEnvironmentVariable("RPG_RANDOM_FIGHTS_FILE") is { Length: > 0 } file)
            File.WriteAllLines(onMap ? file + ".map" : file, played.Select(p => p.Line));
        var stopped = played.Where(p => p.Error is not null).ToList();
        Assert.True(stopped.Count == 0, $"{stopped.Count} of {played.Count} fights stopped on an error:\n" + string.Join("\n\n", stopped.Take(5).Select(p => $"{p.Line}\n{p.Error}")));
    }

    private static Played Play(int index, int seed, bool onMap)
    {
        var monster = Monsters[index];
        var random = new SeededRandomSource((ulong)(seed * 1000 + index));
        T Any<T>(IReadOnlyList<T> choices) => choices[random.NextInt(0, choices.Count - 1)];
        bool OneIn(int chances) => random.NextInt(1, chances) == 1;

        // A party about as strong as the monster, or weaker.
        double fair = Math.Pow(monster.Experience / 60.0, 0.52);
        int level = Any(Levels.Where(l => l <= Math.Max(1, fair * 1.6 + 1)).ToList());
        CharacterSheet Someone() => Sheets.GetOrAdd((Any(Classes), level), who => Pregenerated.OfClass(who.Class)! is var sheet && who.Level <= sheet.Level ? sheet : Builds.AtLevel(sheet, who.Level, Catalog));
        var range = Any<CombatRange>([CombatRange.Melee, CombatRange.Near, CombatRange.Far]);
        var told = new StringBuilder();
        Fight? fight = null;
        string end;
        string? error = null;
        try
        {
            fight = Fight.Start(Catalog, Someone(),
                [new EnemyGroup(monster.Id, random.NextInt(1, 3), range), .. OneIn(2) ? [new EnemyGroup("goblin-boss", 1, CombatRange.Far)] : Array.Empty<EnemyGroup>()], random,
                Any<FightSurprise>([FightSurprise.None, FightSurprise.Player, FightSurprise.Enemies]), OneIn(4) ? LightLevel.Darkness : LightLevel.Bright,
                companions: [new FightCompanion("second", Someone(), Any(CompanionTactics.Presets).Tactics), new FightCompanion("third", Someone(), Any(CompanionTactics.Presets).Tactics)],
                cover: Any(Enum.GetValues<FightCover>()), allies: OneIn(2) ? [new FightAlly("Varek", "guard"), new FightAlly("Croc", "wolf")] : null,
                underwater: OneIn(10), lair: OneIn(5),
                map: onMap ? MapGenerator.Generate(Any(MapThemes.All), random, monster.Size switch { Size.Large => 2, Size.Huge => 3, Size.Gargantuan => 4, _ => 1 }, lit: OneIn(2)) : null);
            if (onMap)
                CheckMap(fight);
            for (int turn = 1; turn <= (onMap ? 45 : 15) && !fight.IsOver; turn++)
            {
                CombatTactics.PlayPlayerTurn(fight);
                if (onMap)
                    CheckMap(fight);
                if (turn % 3 == 0 && !fight.IsOver)
                {
                    Tell(told, fight);
                    fight = Fight.Restore(Catalog, JsonSerializer.Deserialize<FightState>(Saved(fight), CharacterSheetJson.Options)!, random);
                }
            }
            end = $"{fight.Outcome?.ToString() ?? "going on"}, round {fight.Round}";
        }
        catch (Exception ex)
        {
            end = ex.GetType().Name;
            error = string.Join("\n", (fight?.Log ?? []).TakeLast(12).Select(e => $"  {e.Text.English}")) + $"\n{ex}";
        }
        if (fight is not null)
        {
            Tell(told, fight);
            told.Append(Saved(fight));
        }
        return new($"{monster.Id}, seed {seed}, {range}, level {level}: {Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(told.ToString())))[..16]} {end}", error);
    }

    /// <summary>Everyone stands on ground of their own, nobody in a wall nor in someone else's space; from 10 feet up, one may hover over an obstacle.</summary>
    private static void CheckMap(Fight fight)
    {
        var standing = fight.Order.Distinct().Where(c => !c.Dead && c.SwallowedBy is null && !Fight.Absent(c) && c.MountId is null).ToList();
        foreach (var c in standing)
            if (fight.SpaceOf(c)!.Value.Cells().Any(cell => fight.HeightOf(c) >= 10 ? fight.Map!.Opaque(cell) : fight.Map!.Blocks(cell)))
                throw new InvalidOperationException($"{c.Id} stands in a wall at {fight.SpaceOf(c)!.Value.Anchor}.");
        for (int i = 0; i < standing.Count; i++)
            for (int j = i + 1; j < standing.Count; j++)
                if (!standing[i].IsDown && !standing[j].IsDown && fight.SpaceOf(standing[i])!.Value.Overlaps(fight.SpaceOf(standing[j])!.Value))
                    throw new InvalidOperationException($"{standing[i].Id} and {standing[j].Id} share the space {fight.SpaceOf(standing[i])!.Value.Anchor}.");
    }

    private static string Saved(Fight fight) => JsonSerializer.Serialize(fight.Save(), CharacterSheetJson.Options);

    private static void Tell(StringBuilder told, Fight fight)
    {
        foreach (var line in fight.Log)
            told.Append(line.Text.French).Append('|').Append(line.Text.English).Append('\n');
    }
}
