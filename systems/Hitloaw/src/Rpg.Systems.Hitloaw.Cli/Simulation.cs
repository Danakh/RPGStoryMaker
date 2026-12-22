using Rpg.Core.Dice;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Combat;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Cli;

/// <summary>What many automatic fights gave.</summary>
/// <param name="HitPoints">Average share of HP left to the party after a victory.</param>
/// <param name="Deaths">Fights that killed at least one member.</param>
public sealed record SimulationResult(int Fights, int Wins, double Rounds, double HitPoints, int Deaths)
{
    public double WinRate => (double)Wins / Fights;
}

/// <summary>Balance: the same fight played automatically with many seeds, by characters at full HP and MP.</summary>
public static class Simulation
{
    public static SimulationResult Run(IReadOnlyList<CharacterSheet> party, IReadOnlyList<FoeGroup> foes, int seeds, ulong firstSeed = 1, bool formation = false)
    {
        int wins = 0, deaths = 0;
        double rounds = 0, left = 0;
        for (ulong seed = firstSeed; seed < firstSeed + (ulong)seeds; seed++)
        {
            var fight = Play([.. party.Select(s => new HitloawCharacter(s))], foes, new SeededRandomSource(seed), formation);
            rounds += fight.Round;
            if (fight.Members.Any(m => m.Dead))
                deaths++;
            if (fight.Outcome != FightOutcome.Victory)
                continue;
            wins++;
            left += (double)fight.Members.Sum(m => m.Dead ? 0 : m.HitPoints) / fight.Members.Sum(m => m.MaxHitPoints);
        }
        return new SimulationResult(seeds, wins, rounds / seeds, wins == 0 ? 0 : left / wins, deaths);
    }

    /// <summary>One fight to its end, everybody automatic.</summary>
    public static Fight Play(IReadOnlyList<HitloawCharacter> party, IReadOnlyList<FoeGroup> foes, IRandomSource random, bool formation = false)
    {
        var fight = Fight.Start([.. party.Select((c, i) => new FightMember($"c{i}", c))], foes, random, formation: formation);
        while (!fight.IsOver)
            fight.Act("auto");
        return fight;
    }
}
