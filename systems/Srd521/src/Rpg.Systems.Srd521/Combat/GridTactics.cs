using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Where to attack from, on a map: for each attack and each target, from the square one stands on, else from the nearest square within
/// reach or range and in sight. A shooter with an enemy next to it looks for a square nobody threatens; what the way there provokes
/// counts against the plan. <see cref="MapTactics"/> weighs the same plans its own way, and looks at more squares.
/// </summary>
public static partial class CombatTactics
{
    /// <summary>What each Opportunity Attack on the way takes off a plan's worth.</summary>
    private const double ProvokedPenalty = 0.15;

    /// <summary>What ending the turn in an area that hurts leaves of a plan's worth.</summary>
    private const double HarmPenalty = 0.6;

    private static Plan? BestGridPlan(Fight fight, Combatant attacker, IReadOnlyList<Combatant> targets, Combatant? preferred, MapTactics? tactics)
    {
        var grid = fight.Grid!;
        var options = OptionsOf(fight, attacker).ToList();
        bool moves = fight.Speed(attacker) > 0 && !attacker.SteadyAimSpeedZero && attacker.MovementLeft > 0 && attacker.SwallowedBy is null;
        var here = grid.At(attacker);
        int side = grid.Side(attacker);
        var reach = moves ? fight.Reachable(attacker) : null;
        var squares = reach?.Cells.Where(x => x.Value.CanStop && x.Key != here).OrderBy(x => x.Value.Cost).ThenBy(x => x.Key.Y).ThenBy(x => x.Key.X).ToList() ?? [];
        var foes = fight.Opponents(attacker).Where(o => !o.IsDown && !o.Incapacitated).ToList();
        bool pressed = foes.Any(o => fight.InMelee(attacker, o));
        bool slips = pressed && !attacker.Disengaged && !attacker.BonusActionUsed && !attacker.OneActionOnly && fight.CanDisengageAsBonus(attacker);
        bool harmedHere = tactics is not null && fight.LingeringAreas.Count > 0 && fight.InHarmsWay(attacker);
        var foeSpaces = foes.Select(grid.Space).ToList();
        var threatened = new Dictionary<Cell, bool>();
        bool Threatened(Cell cell) => threatened.TryGetValue(cell, out bool known) ? known
            : threatened[cell] = foeSpaces.Exists(o => new Footprint(cell, side).Distance(o) <= 1);
        Plan? best = null;
        foreach (var target in targets)
        {
            var goal = grid.Space(target);
            // Every attack looks at the same squares: whether the target is seen from each is worked out once.
            var seen = new Dictionary<Cell, bool>();
            foreach (var option in options)
            {
                if (option.CanReach(fight.Distance(attacker, target)) && grid.Sees(attacker, target))
                {
                    Consider(option, target, here, 0, false);
                    if ((option.Melee || !pressed) && tactics?.Repositions(option, harmedHere) != true)
                        continue;
                }
                bool Good(Cell cell)
                {
                    var space = new Footprint(cell, side);
                    int feet = Math.Max(GridField.Feet, GridField.Feet * space.Distance(goal));
                    if (!option.CanReach(feet) || !option.Melee && Threatened(cell))
                        return false;
                    return seen.TryGetValue(cell, out bool sees) ? sees : seen[cell] = grid.Sees(space, goal);
                }
                if (tactics is not null)
                {
                    foreach (var cell in tactics.Choose(option, target, [.. squares.Where(s => Good(s.Key)).Select(s => (s.Key, s.Value.Cost))]))
                        Consider(option, target, cell, reach!.Cells[cell].Cost, slips && !option.Melee);
                    continue;
                }
                foreach (var (cell, reached) in squares)
                    if (Good(cell))
                    {
                        Consider(option, target, cell, reached.Cost, slips && !option.Melee);
                        break;
                    }
            }
        }
        return best;

        void Consider(AttackOption option, Combatant target, Cell from, int cost, bool disengage)
        {
            bool harmed = false;
            if (fight.LingeringAreas.Count > 0)
                harmed = from == here ? fight.InHarmsWay(attacker) : grid.From(attacker, from, () => fight.InHarmsWay(attacker));
            double score = from == here ? fight.ExpectedDamage(attacker, option, target, fight.Distance(attacker, target))
                : grid.From(attacker, from, () => fight.ExpectedDamage(attacker, option, target, fight.Distance(attacker, target)));
            if (preferred is not null && target == preferred && targets.Count > 1)
                score *= tactics?.Weight(target, preferred) ?? 1.25;
            if (harmed)
                score *= tactics?.HarmFactor ?? HarmPenalty;
            if (tactics is not null)
                score *= tactics.Suits(option, target, from);
            if (from != here && !disengage)
                score *= Math.Max(0.25, 1 - (tactics?.ProvokedPenalty ?? ProvokedPenalty) * fight.Provoked(attacker, cost, reach!.PathTo(from)).Count);
            var plan = new Plan(option, target, from != here, disengage, score) { To = from == here ? null : from };
            if (score > 0 && (best is null || score > best.Score + 1e-9 || Math.Abs(score - best.Score) <= 1e-9 && Moves(plan) < Moves(best)))
                best = plan;
        }
    }
}
