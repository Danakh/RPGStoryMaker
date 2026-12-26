using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>A fight on a map as it is saved: the ground, and the square of each combatant by id.</summary>
public sealed record GridState(TacticalMap Map, IReadOnlyDictionary<string, string> Squares)
{
    /// <summary>How high those aloft are, in squares.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, int>? Heights { get; init; }
}

/// <summary>
/// The fight on a map (<see cref="GridField"/>): what moving square by square brings about, who the player commands, leaving the
/// fight. The rules of attacks, spells and conditions are those of any fight; only positions, moves and who decides change.
/// </summary>
public sealed partial class Fight
{
    /// <summary>The battlefield when the fight is played on a map; null on zones.</summary>
    internal GridField? Grid => Field as GridField;

    /// <summary>The map the fight is played on; null on zones.</summary>
    public TacticalMap? Map => Grid?.Map;

    /// <summary>The space of <paramref name="c"/> on the map; null on zones.</summary>
    public Footprint? SpaceOf(Combatant c) => Grid?.Space(c);

    internal Size SizeOf(Combatant c) => Size(c);

    internal int Roll(int minimum, int maximum) => _random.NextInt(minimum, maximum);

    /// <summary>The foes placed so far, while the fight is being set up.</summary>
    internal List<Combatant> Placed { get; } = [];

    // ───────────── Who the player commands ─────────────

    /// <summary>
    /// Whether the player plays the turns of <paramref name="c"/>: the player character; on a map, every member of the party and the
    /// creatures they summoned too, unless left to their tactics (<see cref="Combatant.Delegated"/>). Followers never are.
    /// </summary>
    public bool Commanded(Combatant c) => c.IsHero || Commandable(c) && !c.Delegated;

    /// <summary>Whether <paramref name="c"/> can be commanded, or left to its tactics.</summary>
    public bool Commandable(Combatant c) => Grid is not null && (c.IsCompanion || c.IsAlly && c.SummonKey is not null);

    /// <summary>The one the player plays now: the combatant whose turn it is when they command it, else the player character.</summary>
    public Combatant Active => _order.Count > 0 && Commanded(Current) ? Current : Player;

    /// <summary>Leaves a member of the party to its tactics from now on, or takes it back.</summary>
    public void Delegate(Combatant c, bool delegated)
    {
        EnsureNotOver();
        if (!Commandable(c))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne peut pas être confié à sa tactique.", $"{c.Name[l]} cannot be left to their tactics.")));
        c.Delegated = delegated;
        Say(LocalizedText.Create(l => delegated ? l.Pick($"{c.Name[l]} suivra sa tactique.", $"{c.Name[l]} will follow their tactics.")
            : l.Pick($"{c.Name[l]} suivra vos ordres.", $"{c.Name[l]} will follow your orders.")));
        if (delegated && c == Current)
            CombatTactics.PlayPlayerTurn(this);
    }

    // ───────────── Moving ─────────────

    /// <summary>The movement of a move that costs nothing this turn (<see cref="FreeMove"/>), in feet; 0 without one.</summary>
    private int FreeMovement(Combatant c) => c.FreeRetreatTurn == _turnCounter ? Speed(c) / 2 : 0;

    /// <summary>What a move costs <paramref name="c"/> when the ground asks for <paramref name="feet"/>: twice that while dragging a creature it grapples.</summary>
    private int WalkCost(Combatant c, int feet) => c.IsPlayer && DragCostsDouble(c) ? 2 * feet : feet;

    /// <summary>
    /// The squares <paramref name="c"/> can move to now, with the cost and the way to each, and the enemies whose Opportunity Attack the
    /// way provokes. Empty on zones, or when it cannot move.
    /// </summary>
    public IReadOnlyList<GridMove> Moves(Combatant c)
    {
        if (Grid is null || c != Current || c.Incapacitated || c.SteadyAimSpeedZero || Speed(c) == 0 || IsOver)
            return [];
        var reach = Reachable(c);
        return [.. reach.Cells.Where(x => x.Value.CanStop && x.Value.From is not null)
            .Select(x => new GridMove(x.Key, WalkCost(c, x.Value.Cost), reach.PathTo(x.Key), Provoked(c, x.Value.Cost, reach.PathTo(x.Key))))
            .OrderBy(m => m.Cell.Y).ThenBy(m => m.Cell.X)];
    }

    internal ReachMap Reachable(Combatant c)
    {
        Grid!.Settle(c);
        return Grid.Reach(c, Math.Max(FreeMovement(c), c.MovementLeft / WalkCost(c, 1)));
    }

    /// <summary>The opponents who would strike <paramref name="c"/> on this way.</summary>
    internal IReadOnlyList<Combatant> Provoked(Combatant c, int cost, IReadOnlyList<Cell> path)
    {
        if (c.Disengaged || cost <= FreeMovement(c) || path.Count == 0)
            return [];
        var spaces = path.Prepend(Grid!.At(c)).Select(cell => Grid.SpaceAt(c, cell)).ToList();
        return [.. Opponents(c).Where(o => CanStrikeInPassing(o, c) && spaces.Zip(spaces.Skip(1)).Any(step => Threatens(o, step.First) && !Threatens(o, step.Second)))];
    }

    private bool CanStrikeInPassing(Combatant attacker, Combatant mover) =>
        !attacker.Incapacitated && !attacker.ReactionUsed && !attacker.IsDown && mover.HideDc == 0 && attacker.StaggeringBlowBy is null && !Absent(attacker)
        && attacker.SwallowedBy is null && !IndifferentTo(attacker, mover) && mover.Monster?.Has<NoOpportunityAttacksTrait>() != true;

    /// <summary>Whether a space is within the reach of <paramref name="c"/>'s melee attacks.</summary>
    private bool Threatens(Combatant c, Footprint space) =>
        GridField.Feet * Grid!.Space(c).Distance(space) <= AttacksOf(c).Where(o => o.Melee).Select(o => Math.Max(Reach, o.Reach)).DefaultIfEmpty(0).Max();

    /// <summary>The current combatant walks to <paramref name="cell"/> by the cheapest way, enemies striking as it leaves their reach.</summary>
    public void MoveTo(Cell cell)
    {
        if (Grid is null)
            throw new LocalizedException("Ce combat se joue sans carte.", "This fight is played without a map.");
        EnsureCanMove();
        var c = Current;
        if (c.SteadyAimSpeedZero)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne peut pas se déplacer.", $"{c.Name[l]} cannot move.")));
        var reach = Reachable(c);
        if (cell == reach.Start)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} y est déjà.", $"{c.Name[l]} is already there.")));
        if (!reach.Cells.TryGetValue(cell, out var reached))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{c.Name[l]} ne peut pas atteindre {cell} avec {RulesText.Distance(c.MovementLeft, l)} de déplacement.", $"{c.Name[l]} cannot reach {cell} with {RulesText.Distance(c.MovementLeft, l)} of movement.")));
        if (!reached.CanStop)
            throw new LocalizedException($"On ne peut pas s’arrêter en {cell}.", $"Nobody can stop at {cell}.");
        Walk(c, reach, reach.PathTo(cell));
    }

    /// <summary>Walks the squares of <paramref name="path"/> in order, until something stops it.</summary>
    private void Walk(Combatant c, ReachMap reach, IReadOnlyList<Cell> path)
    {
        if (path.Count == 0)
            return;
        int total = reach.Cells[path[^1]].Cost;
        bool free = total <= FreeMovement(c);
        if (free)
            c.FreeRetreatTurn = -1;
        var goal = path[^1];
        // Where an enemy goes unseen is not told.
        bool seen = Spotted(c) || Grid!.From(c, goal, () => Spotted(c));
        if (!seen)
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} se déplace hors de vue.", $"{c.Name[l]} moves out of sight.")));
        else
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} se déplace en {goal} ({RulesText.Distance(total, l)})", $"{c.Name[l]} moves to {goal} ({RulesText.Distance(total, l)})")
            + (free ? l.Pick(", sans provoquer d’attaque d’Opportunité.", ", without provoking Opportunity Attacks.") : ".")));
        var grid = Grid!;
        int paid = 0;
        foreach (var next in path)
        {
            var from = grid.Space(c);
            if (!free)
                foreach (var opponent in Opponents(c).Where(o => CanStrikeInPassing(o, c) && Threatens(o, from) && !Threatens(o, grid.SpaceAt(c, next))).ToList())
                {
                    OpportunityAttack(opponent, c);
                    if (IsOver || c.IsDown)
                        break;
                }
            // Struck down, stunned, grappled or pushed on the way: it goes no farther.
            if (IsOver || c.IsDown || c.Incapacitated || Speed(c) == 0 || grid.At(c) != from.Anchor)
                break;
            int cost = WalkCost(c, reach.Cells[next].Cost) - paid;
            paid += cost;
            if (!free)
                c.MovementLeft = Math.Max(0, c.MovementLeft - cost);
            var inMelee = Opponents(c).Where(o => InMelee(c, o)).ToList();
            grid.Put(c, next);
            foreach (var held in _order.Where(o => o.GrappledBy == c.Id && !o.Dead && Distance(o, c) > GrappleReach(c)).ToList())
                grid.PlaceWith(held, c);
            if (Opponents(c).Any(o => InMelee(c, o) && !inMelee.Contains(o)))
                Arrive(c, inMelee);
            EnterEmanations(c);
            if (IsOver || c.IsDown || c.Incapacitated || Speed(c) == 0 || grid.At(c) != next)
                break;
        }
        // Whoever it drags may be where it ended up.
        foreach (var held in _order.Distinct().Where(o => o.GrappledBy == c.Id && !o.Dead).ToList())
            grid.Settle(held);
        if (grid.At(c) != goal && !c.Dead)
        {
            grid.Settle(c);
            Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} s’arrête en {grid.At(c)}.", $"  {c.Name[l]} stops at {grid.At(c)}.")));
        }
        CheckGrapples();
    }

    /// <summary>
    /// A square walked on a map: Emanations wider than a creature's reach (Spirit Guardians, Conjure Woodland Beings) catch whoever steps
    /// into them, or whom they come over as their caster walks — each creature once per turn.
    /// </summary>
    private void EnterEmanations(Combatant c)
    {
        if (c.IsEnemy)
        {
            SpiritGuardians(c);
            if (c.Concentration == SpiritGuardiansId)
                foreach (var walkedOver in PartySide.Where(p => !p.Dead).ToList())
                    MonsterSpiritGuardians(c, walkedOver);
            return;
        }
        foreach (var guarded in Enemies.Where(e => !e.Dead && e.Concentration == SpiritGuardiansId).ToList())
            MonsterSpiritGuardians(guarded, c);
        if (HasEffect(c, SpiritGuardiansId) || HasEffect(c, "conjure-woodland-beings"))
            foreach (var enemy in Enemies.Where(e => !e.Dead).ToList())
                SpiritGuardians(enemy);
    }

    /// <summary>Toward <paramref name="target"/> as far as the movement left goes: the grid's <see cref="Step"/>.</summary>
    private void WalkToward(Combatant mover, Combatant target)
    {
        Grid!.Settle(mover);
        var (reach, path) = Grid.Way(mover, target);
        var afforded = path.TakeWhile(cell => WalkCost(mover, reach.Cells[cell].Cost) <= mover.MovementLeft).ToList();
        while (afforded.Count > 0 && !reach.Cells[afforded[^1]].CanStop)
            afforded.RemoveAt(afforded.Count - 1);
        Walk(mover, reach, afforded);
    }

    /// <summary>
    /// On a map, everything the mover can walk in one go toward its target: a turn's tactics weigh where it ends up, not each square.
    /// What it cannot afford at all is told at the cost of its first square.
    /// </summary>
    private FieldStep? Stretch(Combatant mover, Combatant target)
    {
        FieldStep? stretch = null;
        foreach (var step in StepsToward(mover, target))
        {
            int cost = (stretch?.Cost ?? 0) + WalkCost(mover, step.Cost);
            if (cost > mover.MovementLeft)
                return stretch ?? new(cost, step.Distance);
            stretch = new(cost, step.Distance);
        }
        return stretch;
    }

    // ───────────── Teleporting ─────────────

    /// <summary>The square the player aims a teleport or an area at (the command names it); null: the engine picks the farthest from the enemies, or the best place.</summary>
    internal Cell? Aimed { get; set; }

    /// <summary>
    /// On a map, <paramref name="c"/> teleports up to <paramref name="feet"/> away to a free space it sees — the one aimed at, else the
    /// farthest from its opponents —, without Opportunity Attacks. False on zones.
    /// </summary>
    internal bool Teleport(Combatant c, int feet)
    {
        if (Grid is null)
            return false;
        var spots = TeleportSquares(c, feet);
        var foes = Opponents(c).Where(o => !o.IsDown).ToList();
        Cell to;
        if (Aimed is { } aimed && c == Current)
        {
            Aimed = null;
            to = spots.Contains(aimed) ? aimed : throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{aimed} : il faut un emplacement libre et visible à {RulesText.Distance(feet, l)} ou moins.", $"{aimed}: a free space in sight within {RulesText.Distance(feet, l)} is needed.")));
        }
        else if (spots.Count == 0)
            return true;
        else
            to = spots.MaxBy(cell => foes.Count == 0 ? 0 : foes.Min(o => new Footprint(cell, Grid.Side(c)).Distance(Grid.Space(o))));
        Grid.Put(c, to);
        Grid.SetHeight(c, 0);
        CheckGrapples();
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} réapparaît en {to}.", $"  {c.Name[l]} reappears at {to}.")));
        return true;
    }

    /// <summary>How far a spell teleports its caster on a map; null for any other spell.</summary>
    public int? TeleportRange(string spellId) => spellId switch { "misty-step" => 30, "dimension-door" or "etherealness" => 500, _ => null };

    /// <summary>Whether nothing opaque stands between two creatures (always on zones).</summary>
    public bool InSight(Combatant a, Combatant b) => Grid is null || Grid.Sees(a, b);

    /// <summary>The spaces <paramref name="c"/> can teleport to within <paramref name="feet"/>.</summary>
    public IReadOnlyList<Cell> TeleportSquares(Combatant c, int feet)
    {
        if (Grid is null)
            return [];
        int side = Grid.Side(c);
        var from = Grid.Space(c);
        return [.. Grid.Map.Cells().Where(cell => cell != from.Anchor && GridField.Feet * from.Distance(new(cell, side)) <= feet && Grid.Free(c, cell, 0) && Grid.Sees(from, new(cell, side)))];
    }

    // ───────────── Light ─────────────

    /// <summary>The light where <paramref name="c"/> stands on the map: the place's, the map's own lights and those carried, each from where it is and not through walls.</summary>
    private LightLevel LightOnMap(Combatant c)
    {
        var space = Grid!.Space(c);
        var level = Light;
        foreach (var light in Grid.Map.Lights)
        {
            int squares = space.Distance(new(light.Cell, 1));
            if (squares <= light.Dim && Grid.Sees(space, new(light.Cell, 1)))
                level = LightLevels.Brighter(level, squares <= light.Bright ? LightLevel.Bright : LightLevel.Dim);
        }
        foreach (var (holder, lights) in LightsByHolder())
            if (lights.Count > 0 && Grid.Sees(holder, c))
                level = LightLevels.Brighter(level, Vision.LightAt(Light, lights, Distance(holder, c)));
        return level;
    }

    /// <summary>The lights of the party's side with who carries them; the bystanders' stay with the player character.</summary>
    private IEnumerable<(Combatant Holder, IReadOnlyList<CarriedLight> Lights)> LightsByHolder()
    {
        foreach (var member in Party)
            yield return (member, Vision.Lights(member.Sheet, _catalog));
        foreach (var ally in Allies.Where(a => !a.Dead && a.LightItemId is not null))
            if (_catalog.Items.GetValueOrDefault(ally.LightItemId!) is GearDefinition { Light: { } emission } gear)
                yield return (ally, [new CarriedLight(gear.Name, emission, false)]);
        foreach (var bystander in Bystanders)
            if (_catalog.Items.GetValueOrDefault(bystander.LightItemId!) is GearDefinition { Light: { } emission } gear)
                yield return (Player, [new CarriedLight(gear.Name, emission, false)]);
    }

    /// <summary>Whether the player's side knows where <paramref name="enemy"/> is: on a map, one of them has it in sight and can see it.</summary>
    public bool Spotted(Combatant enemy) => Grid is null || enemy.OnPartySide
        || !Hidden(enemy) && PartySide.Any(p => !p.IsDown && CanSee(p, enemy));

    // ───────────── Leaving ─────────────

    /// <summary>
    /// On a map the party gets away together: every member still standing must be at a way out of the map, and none held. The one who
    /// gives the signal is struck by the enemies it leaves.
    /// </summary>
    private void CheckLeave()
    {
        EnsureCanMove();
        if (!Current.IsPlayer)
            throw new LocalizedException("Seul un membre du groupe peut donner le signal de la fuite.", "Only a member of the party can give the signal to flee.");
        EnsurePartyFree();
        var behind = Party.Where(p => !p.IsDown && !Grid!.AtExit(p)).ToList();
        if (behind.Count > 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Pour fuir, tout le groupe doit être au bord de la carte ; encore loin d’une sortie : {string.Join(", ", behind.Select(p => p.Name[l]))}.",
                $"To flee, the whole party must be at the edge of the map; still far from a way out: {string.Join(", ", behind.Select(p => p.Name[l]))}.")));
    }

    private void Leave()
    {
        CheckLeave();
        var c = Current;
        LeaveReach(c);
        if (IsOver || c.IsDown || c.Incapacitated)
            return;
        var party = Party.Count(p => !p.Dead) > 1 ? LocalizedText.Create(l => l.Pick("Le groupe", "The party")) : c.Name;
        Say(LocalizedText.Create(l => l.Pick($"{party[l]} quitte le champ de bataille et s’échappe.", $"{party[l]} leaves the battlefield and escapes.")));
        Finish(CombatOutcome.Escaped);
    }

    /// <summary>The turn of an enemy whose morale broke, on a map: to the nearest way out, Dashing if needed; it leaves the fight there.</summary>
    private void RoutOnMap(Combatant enemy)
    {
        for (int leg = 0; leg < 2 && !IsOver && !enemy.IsDown && !enemy.Incapacitated && Speed(enemy) > 0 && !Grid!.AtExit(enemy); leg++)
        {
            if (leg == 1)
            {
                if (enemy.ActionUsed)
                    return;
                Dash();
            }
            Grid.Settle(enemy);
            var reach = Grid.Reach(enemy);
            int side = Grid.Side(enemy);
            var exit = reach.Cells.Where(x => x.Value.CanStop && Grid.AtExit(new Footprint(x.Key, side))).OrderBy(x => x.Value.Cost).ThenBy(x => x.Key.Y).ThenBy(x => x.Key.X)
                .Select(x => (Cell?)x.Key).FirstOrDefault() ?? Grid.Farthest(enemy, [.. Opponents(enemy)], reach);
            if (exit is not { } goal)
                return;
            var path = reach.PathTo(goal).TakeWhile(cell => reach.Cells[cell].Cost <= enemy.MovementLeft).ToList();
            while (path.Count > 0 && !reach.Cells[path[^1]].CanStop)
                path.RemoveAt(path.Count - 1);
            Walk(enemy, reach, path);
        }
        if (!IsOver && !enemy.IsDown && !enemy.Incapacitated && Speed(enemy) > 0 && Grid!.AtExit(enemy))
            LeaveRouted(enemy);
    }

    /// <summary>Where <paramref name="enemy"/> is from <paramref name="c"/>, as far as the party knows.</summary>
    public LocalizedText WhereFrom(Combatant c, Combatant enemy) => Spotted(enemy) ? Field.Describe(c, enemy) : new("hors de vue du groupe", "out of the party's sight");

    /// <summary>The squares of an area laid around <paramref name="c"/>; null on zones.</summary>
    private IReadOnlyList<string>? SquaresAround(Combatant c, int squares) => Grid?.Around(c, squares);
}

/// <summary>A square a combatant can move to: what it costs in feet, the squares walked, and the enemies who would strike on the way.</summary>
public sealed record GridMove(Cell Cell, int Cost, IReadOnlyList<Cell> Path, IReadOnlyList<Combatant> Provokes);
