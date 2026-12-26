using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// The ground of a map changing during a fight: doors opened, closed or broken down, a creature pushed into a pit, webs that burn, fog
/// nobody sees through. Nothing here is read on zones.
/// </summary>
public sealed partial class Fight
{
    /// <summary>The Strength (Athletics) check that breaks a door down (the game's rule: a wooden door).</summary>
    public const int DoorDc = 15;

    // ───────────── Doors ─────────────

    /// <summary>The doors within reach of <paramref name="c"/>, one square for each.</summary>
    public IReadOnlyList<Cell> DoorsNear(Combatant c) => Grid is not { } grid ? []
        : [.. grid.Map.Cells().Where(cell => TacticalMap.IsDoor(grid.Map[cell]) && grid.Space(c).Distance(new(cell, 1)) == 1).GroupBy(cell => grid.Leaves(cell)[0]).Select(d => d.First())];

    public LocalizedText? CanOpenDoor(Cell door) => Try(() => CheckDoor(door, Terrain.ClosedDoor));

    public LocalizedText? CanCloseDoor(Cell door) => Try(() => CheckDoor(door, Terrain.OpenDoor));

    public LocalizedText? CanForceDoor(Cell door) => Try(() => CheckDoor(door, Terrain.LockedDoor, Terrain.ClosedDoor));

    private void CheckDoor(Cell door, params Terrain[] states)
    {
        EnsureNotOver();
        var c = Current;
        if (Grid is not { } grid || !TacticalMap.IsDoor(grid.Map[door]))
            throw new LocalizedException($"Il n’y a pas de porte en {door}.", $"There is no door at {door}.");
        if (c.Incapacitated || c.IsDown || c.SwallowedBy is not null)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne peut rien faire.", $"{c.Name[l]} cannot do anything.")));
        if (grid.Leaves(door).All(leaf => grid.Space(c).Distance(new(leaf, 1)) > 1))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"La porte en {door} est hors de portée de {c.Name[l]}.", $"The door at {door} is out of {c.Name[l]}’s reach.")));
        if (!states.Contains(grid.Map[door]))
            throw grid.Map[door] switch
            {
                Terrain.LockedDoor => new LocalizedException($"La porte est verrouillée : il faut l’enfoncer (enfoncer {door}).", $"The door is locked: it has to be broken down (force {door})."),
                Terrain.OpenDoor => new LocalizedException("La porte est déjà ouverte.", "The door is already open."),
                _ => new LocalizedException("La porte est déjà fermée.", "The door is already closed."),
            };
        if (states is [Terrain.OpenDoor] && grid.Leaves(door).Any(grid.Occupied))
            throw new LocalizedException("Quelqu’un se tient dans l’ouverture.", "Someone stands in the doorway.");
        // Breaking it down is the Utilize action; opening or closing it is the turn's free interaction, else that action.
        bool force = states[0] == Terrain.LockedDoor;
        if (c.ActionUsed && !(c.IsPlayer && CanUseHasteAction) && (force || !HasInteraction(c)))
            throw new LocalizedException("Plus d’interaction ni d’action ce tour-ci.", "No interaction nor action left this turn.");
    }

    private static bool HasInteraction(Combatant c) => !c.FreeInteractionUsed || c.IsPlayer && c.AttackManipulations > 0;

    private LocalizedText SpendInteraction(Combatant c)
    {
        if (c.IsPlayer)
            return SpendHandling(c);
        if (c.FreeInteractionUsed)
        {
            UseAction();
            return new("action Utilisation", "Utilize action");
        }
        c.FreeInteractionUsed = true;
        return new("interaction gratuite", "free interaction");
    }

    public void OpenDoor(Cell door)
    {
        CheckDoor(door, Terrain.ClosedDoor);
        var cost = SpendInteraction(Current);
        TurnDoor(door, Terrain.OpenDoor);
        Say(LocalizedText.Create(l => l.Pick($"{Current.Name[l]} ouvre la porte en {door} ({cost[l]}).", $"{Current.Name[l]} opens the door at {door} ({cost[l]}).")));
    }

    public void CloseDoor(Cell door)
    {
        CheckDoor(door, Terrain.OpenDoor);
        var cost = SpendInteraction(Current);
        TurnDoor(door, Terrain.ClosedDoor);
        Say(LocalizedText.Create(l => l.Pick($"{Current.Name[l]} ferme la porte en {door} ({cost[l]}).", $"{Current.Name[l]} closes the door at {door} ({cost[l]}).")));
    }

    /// <summary>Breaks a door down: the Utilize action and a Strength (Athletics) check; it stays open for good.</summary>
    public void ForceDoor(Cell door)
    {
        CheckDoor(door, Terrain.LockedDoor, Terrain.ClosedDoor);
        var c = Current;
        UseAction(hasteAllowed: true);
        var setup = CreatureOf(c).BuildTest(D20TestSpec.Check(Skill.Athletics, DoorDc));
        AddWeakness(setup, c, Ability.Strength);
        var result = D20TestResolver.Resolve(setup, _random);
        bool broken = result.Success == true;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} se jette contre la porte en {door} : ", $"{c.Name[l]} rams the door at {door}: ")
            + D20TestText.Describe(result, LocalizedText.Create(lang => $"{c.Name[lang]}, {RulesText.Name(Skill.Athletics)[lang]}"))[l]
            + (broken ? l.Pick(" Elle cède.", " It gives way.") : l.Pick(" Elle tient bon.", " It holds."))));
        if (!broken)
            return;
        // Broken: nothing left to close.
        TurnDoor(door, Terrain.Difficult);
    }

    private void TurnDoor(Cell door, Terrain into)
    {
        var grid = Grid!;
        grid.Change(grid.Leaves(door), into);
    }

    /// <summary>Whether <paramref name="c"/> can work a latch: a creature with hands. The others throw themselves at the door.</summary>
    private static bool WorksDoors(Combatant c) => c.IsPlayer
        || c.Monster is { } monster && !monster.IsOfType("beast") && !monster.IsOfType("ooze") && !monster.IsOfType("plant") && !monster.IsOfType("swarm");

    /// <summary>
    /// The start of an automatic turn on a map with doors: whoever sees no opponent and can walk to none goes to the first door on the way
    /// to the nearest, and opens it or breaks it down.
    /// </summary>
    internal void OpenTheWay(Combatant c)
    {
        if (Grid is not { } grid || !grid.HasClosedDoors || c != Current || c.Incapacitated || c.IsDown || c.SwallowedBy is not null)
            return;
        // A corridor may have several.
        for (int guard = 0; guard < 3 && !IsOver; guard++)
        {
            var foes = Opponents(c).Where(o => !o.IsDown && !Absent(o)).ToList();
            if (foes.Count == 0 || foes.Any(o => grid.Sees(c, o)) || grid.DoorToward(c, foes) is not { } door)
                return;
            if (CanOpenDoor(door) is not null && CanForceDoor(door) is not null)
            {
                Grid.Settle(c);
                var (reach, path) = grid.WayTo(c, door);
                var afforded = path.TakeWhile(cell => WalkCost(c, reach.Cells[cell].Cost) <= c.MovementLeft).ToList();
                while (afforded.Count > 0 && !reach.Cells[afforded[^1]].CanStop)
                    afforded.RemoveAt(afforded.Count - 1);
                if (Speed(c) == 0 || afforded.Count == 0)
                    return;
                Walk(c, reach, afforded);
                if (IsOver || c.IsDown || c.Incapacitated)
                    return;
            }
            if (WorksDoors(c) && CanOpenDoor(door) is null)
                OpenDoor(door);
            else if (CanForceDoor(door) is null)
                ForceDoor(door);
            else
                return;
        }
    }

    // ───────────── Pits ─────────────

    /// <summary>
    /// A creature pushed over the edge of a pit: 1d6 Bludgeoning damage for every 10 feet, and Prone (SRD, Falling). The game's reading: it
    /// catches the edge and hauls itself out, so that nobody plays the fight from the bottom.
    /// </summary>
    internal void FallIn(Combatant target, Combatant pusher)
    {
        int feet = Grid!.Map.PitFeet, dice = Math.Clamp(feet / 10, 1, 20);
        var name = new LocalizedText("La chute", "The fall");
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} bascule dans le vide ({RulesText.Distance(feet, l)}) !", $"  {target.Name[l]} goes over the edge ({RulesText.Distance(feet, l)})!")));
        var (value, text) = RollDamage(Rpg.Core.Dice.DiceExpression.Parse($"{dice}d6"), critical: false, greatWeapon: false);
        Damage(pusher, MonsterActionSource("fall", name, DamageType.Bludgeoning, null), target, value, DamageType.Bludgeoning, critical: false, LocalizedText.Invariant(text));
        ApplyCondition(target, new SaveEffect(Ability.Dexterity, 0) { Condition = new(Condition.Prone) }, name, pusher);
    }

    // ───────────── Fire, webs and fog ─────────────

    private const string WebId = "web", BurningWeb = "2d4";

    /// <summary>
    /// Fire reaches these squares: the webs there burn away, whoever they hold is free, and takes 2d4 Fire damage (SRD: at the start of its
    /// turn in the fire; the game burns them at once).
    /// </summary>
    private void Burn(Combatant source, IReadOnlyCollection<string> squares)
    {
        if (Grid is not { } grid)
            return;
        foreach (var web in _lingering.Where(a => a.SpellId == WebId && a.Squares is not null).ToList())
        {
            var burnt = web.Squares!.Where(squares.Contains).ToHashSet();
            if (burnt.Count == 0)
                continue;
            var caught = _order.Distinct().Where(c => !c.Dead && !Absent(c) && grid.Space(c).Cells().Any(cell => burnt.Contains(cell.ToString()))).ToList();
            int at = _lingering.IndexOf(web);
            // Gone meanwhile: the fire broke its caster's Concentration.
            if (at < 0)
                continue;
            _lingering.RemoveAt(at);
            if (web.Squares!.Count > burnt.Count)
                _lingering.Insert(at, web with { Squares = [.. web.Squares.Where(s => !burnt.Contains(s))] });
            Say(LocalizedText.Create(l => l.Pick($"  {web.Source[l]} : la toile s’enflamme ({burnt.Count} cases).", $"  {web.Source[l]}: the webs catch fire ({burnt.Count} squares).")));
            foreach (var c in caught)
            {
                if (IsOver || c.Dead)
                    break;
                if (c.SpellConditions.Contains(nameof(Condition.Restrained)))
                {
                    c.Conditions = c.Conditions.Without(Condition.Restrained);
                    c.SpellConditions = [.. c.SpellConditions.Where(s => s != nameof(Condition.Restrained))];
                }
                var (value, text) = RollDamage(Rpg.Core.Dice.DiceExpression.Parse(BurningWeb), critical: false, greatWeapon: false);
                Damage(source, SpecialDamage(WebId, DamageType.Fire)!, c, value, DamageType.Fire, critical: false, LocalizedText.Invariant(text));
            }
        }
    }

    /// <summary>Fire damage reaches whoever stands in webs: the squares of its space burn.</summary>
    private void BurnAround(Combatant source, Combatant target)
    {
        if (Grid is { } grid && _lingering.Any(a => a.SpellId == WebId) && grid.Own(target) is not null)
            Burn(source, [.. grid.Space(target).Cells().Select(cell => cell.ToString())]);
    }

    /// <summary>Whether fog stands between two creatures or around one of them: Heavily Obscured, nobody sees through it.</summary>
    private bool Fogged(Combatant a, Combatant b)
    {
        if (Grid is not { } grid || !_lingering.Any(x => x.Obscures))
            return false;
        var fog = _lingering.Where(x => x.Obscures).SelectMany(x => x.Squares ?? []).ToHashSet();
        return FightLines.Over(grid.Space(a), grid.Space(b), cell => fog.Contains(cell.ToString()));
    }
}

/// <summary>The straight line from the middle of one space to the middle of another.</summary>
internal static class FightLines
{
    /// <summary>Whether it goes over a square, both spaces included.</summary>
    public static bool Over(Footprint from, Footprint to, Func<Cell, bool> square)
    {
        double ax = from.Anchor.X + from.Side / 2.0, ay = from.Anchor.Y + from.Side / 2.0, bx = to.Anchor.X + to.Side / 2.0, by = to.Anchor.Y + to.Side / 2.0;
        int steps = 4 * (1 + from.Distance(to));
        return Enumerable.Range(0, steps + 1).Select(i => i / (double)steps).Any(t => square(new((int)Math.Floor(ax + t * (bx - ax)), (int)Math.Floor(ay + t * (by - ay)))));
    }
}
