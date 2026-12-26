using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>An area laid on the map: where it is aimed at and everyone it catches, the opponents of whoever makes it first.</summary>
internal sealed record AreaPlacement(AreaOfEffect Shape, Cell Aim, IReadOnlyList<Combatant> Caught);

/// <summary>
/// Areas of effect on a map (<see cref="AreaOfEffect"/>): who stands in them, friends included, and where they are laid. The player
/// aims at a square (<see cref="Aimed"/>); aimed at a creature, or by a creature that plays by itself, an area is laid the best way
/// that still catches that creature: the most opponents, a friend counting against two of them. On zones nothing here is read.
/// </summary>
public sealed partial class Fight
{
    /// <summary>How many opponents a friend caught is worth sparing.</summary>
    internal const double FriendWeight = 2;

    // ───────────── Who is caught ─────────────

    /// <summary>The squares an area covers.</summary>
    internal IReadOnlySet<Cell> AreaSquares(Combatant from, AreaOfEffect shape, Cell aim) => GridAreas.Squares(Grid!.Map, shape.OnGrid, Grid.Space(from), aim);

    private static IReadOnlyList<string> Written(IEnumerable<Cell> cells) => [.. cells.OrderBy(c => c.Y).ThenBy(c => c.X).Select(c => c.ToString())];

    /// <summary>The area laid there and whoever has a square in it. From inside a creature that swallowed its maker, it only reaches that creature.</summary>
    private AreaPlacement Laid(Combatant from, AreaOfEffect shape, Cell aim, IReadOnlyList<Combatant>? among = null)
    {
        if (from.SwallowedBy is { } inside)
            return new(shape, aim, [.. _order.Where(c => c.Id == inside && !c.Dead && !Untouched(from, shape, c)).Take(1)]);
        var covers = GridAreas.Template(Grid!.Map, shape.OnGrid, Grid.Space(from), aim);
        var caught = (among ?? Exposed(from, shape)).Where(c => Grid.Space(c).Cells().Any(covers));
        return new(shape, aim, [.. Grid.AnyoneAloft ? AtItsHeight(from, shape, aim, caught.ToList()) : caught]);
    }

    /// <summary>
    /// Those of <paramref name="under"/> an area reaches at their height. It is made at the height of whoever stands on the square aimed at, on the
    /// ground when nobody does, around its maker for an Emanation; a wall is 20 feet high.
    /// </summary>
    private IEnumerable<Combatant> AtItsHeight(Combatant from, AreaOfEffect shape, Cell aim, IReadOnlyList<Combatant> under)
    {
        var origin = Grid!.Space(from);
        int height = shape.AllAround ? origin.Height : _order.Where(c => !c.Dead && !Absent(c) && Grid.Space(c).Contains(aim)).OrderBy(c => c.OnPartySide == from.OnPartySide ? 1 : 0).Select(c => (int?)Grid.Height(c)).FirstOrDefault() ?? 0;
        var area = shape.OnGrid;
        int reach = area.Shape switch { AreaShape.Line => 1, AreaShape.Wall => WallSquares - 1, AreaShape.Cube => Math.Max(0, area.Size - 1), _ => area.Size };
        return under.Where(c => Grid.Space(c) is var space && new Footprint(aim, 1, height).Rise(space) <= reach && (!shape.FromCreature || origin.Distance(space) <= area.Size));
    }

    private const int WallSquares = 4;

    /// <summary>Those an area could catch, wherever they stand; the opponents first.</summary>
    private List<Combatant> Exposed(Combatant from, AreaOfEffect shape) =>
        [.. _order.Distinct().Where(c => !c.Dead && !Absent(c) && c.SwallowedBy is null && !Untouched(from, shape, c)).OrderBy(c => c.OnPartySide == from.OnPartySide ? 1 : 0)];

    /// <summary>Whether the area never affects <paramref name="c"/>: its own maker when it starts there, friends when it is for chosen creatures, a kind it spares.</summary>
    internal static bool Untouched(Combatant from, AreaOfEffect shape, Combatant c) =>
        c == from && shape.FromCreature || shape.Choice && c.OnPartySide == from.OnPartySide || shape.Spares.Any(type => c.Monster?.IsOfType(type) == true);

    /// <summary>Whether <paramref name="c"/> stands in the Emanation of <paramref name="source"/>: on zones, in melee with it.</summary>
    internal bool InEmanation(Combatant source, Combatant c, int feet) => Grid is null ? InMelee(source, c) : Distance(source, c) <= feet && Grid.Sees(source, c);

    // ───────────── Where it is laid ─────────────

    /// <summary>
    /// The best place for an area of <paramref name="from"/>: it catches <paramref name="target"/> when there is one, at least one known opponent
    /// otherwise; null when it cannot. <paramref name="spared"/>: how many friends come to no harm. <paramref name="affects"/>: whom it affects at all.
    /// </summary>
    internal AreaPlacement? Place(Combatant from, AreaOfEffect shape, int rangeFeet, Combatant? target = null, int spared = 0, Func<Combatant, bool>? affects = null)
    {
        var grid = Grid!;
        var origin = grid.Space(from);
        var foes = Opponents(from).Where(o => !o.IsDown && Knows(from, o) && affects?.Invoke(o) != false).ToList();
        if (shape.AllAround || from.SwallowedBy is not null)
        {
            var around = Laid(from, shape, origin.Anchor);
            return target is null ? around.Caught.Any(foes.Contains) || from.SwallowedBy is not null && around.Caught.Count > 0 ? around : null
                : around.Caught.Contains(target) ? around : null;
        }
        var area = shape.OnGrid;
        int range = rangeFeet / GridField.Feet;
        int step = area.Shape switch { AreaShape.Sphere => Math.Max(1, area.Size / 2), AreaShape.Cube when !area.FromSelf => Math.Max(1, area.Size / 4), _ => 1 };
        var aims = new HashSet<Cell>();
        foreach (var around in target is null ? foes : [target])
        {
            // Too far whatever the aim.
            if (origin.Distance(grid.Space(around)) > (shape.FromCreature ? area.Size : range + area.Size))
                continue;
            foreach (var cell in grid.Space(around).Cells())
                for (int y = -2; y <= 2; y++)
                    for (int x = -2; x <= 2; x++)
                        aims.Add(cell.Offset(x * step, y * step));
        }
        var exposed = Exposed(from, shape);
        double friendWeight = MonsterTactics.FriendWeight(from);
        AreaPlacement? best = null;
        (double Worth, int Off, int Y, int X) rank = default;
        foreach (var aim in aims)
        {
            // A direction may point at a square the area does not reach, or that is out of sight; a point may not.
            if (shape.FromCreature ? origin.Contains(aim) : !grid.Map.Contains(aim) || grid.Map.Opaque(aim) || origin.Distance(new(aim, 1)) > range || !grid.Sees(origin, new(aim, 1)))
                continue;
            var laid = Laid(from, shape, aim, exposed);
            if (target is null ? !laid.Caught.Any(foes.Contains) : !laid.Caught.Contains(target))
                continue;
            int friends = laid.Caught.Count(c => c.OnPartySide == from.OnPartySide && affects?.Invoke(c) != false);
            double worth = laid.Caught.Count(foes.Contains) - friendWeight * Math.Max(0, friends - spared);
            int off = (target is null ? foes : [target]).Min(o => new Footprint(aim, 1).Distance(grid.Space(o)));
            var mine = (-worth, off, aim.Y, aim.X);
            if (best is null || mine.CompareTo(rank) < 0)
                (best, rank) = (laid, mine);
        }
        return best;
    }

    private bool Knows(Combatant from, Combatant foe) => foe.SwallowedBy is null && !Hidden(foe) && (from.OnPartySide ? Spotted(foe) : CanSee(from, foe));

    // ───────────── The party's spells ─────────────

    /// <summary>What <paramref name="evaluate"/> gives while the player aims at <paramref name="cell"/>.</summary>
    internal T Aiming<T>(Cell? cell, Func<T> evaluate)
    {
        var before = Aimed;
        Aimed = cell;
        try
        {
            return evaluate();
        }
        finally
        {
            Aimed = before;
        }
    }

    /// <summary>
    /// Where a spell with an area falls: the square aimed at (refused out of range or out of sight), else the best place, which catches
    /// <paramref name="target"/> when there is one. Null on zones, for a spell without an area, or when nobody can be caught.
    /// </summary>
    private AreaPlacement? PlaceSpell(Combatant pc, CastPlan plan, Combatant? target, Cell? aimed = null, bool distant = false, bool careful = false)
    {
        var spell = plan.Spell.Spell;
        if (Grid is null || spell.Effect?.Shape?.Upcast(plan.ExtraLevels) is not { } shape)
            return null;
        int range = (spell.RangeFeet ?? 0) * (distant ? 2 : 1);
        if (aimed is not { } cell || shape.AllAround)
            return Place(pc, shape, range, target, SparedCount(plan, careful));
        CheckAim(pc, shape, range, cell, spell.Name);
        return Laid(pc, shape, cell);
    }

    private void CheckAim(Combatant c, AreaOfEffect shape, int rangeFeet, Cell cell, LocalizedText name)
    {
        var grid = Grid!;
        if (c.SwallowedBy is not null || GridAims.CanAim(grid.Map, shape.OnGrid, grid.Space(c), rangeFeet / GridField.Feet, cell))
            return;
        // A direction may be given by any square.
        if (shape.FromCreature)
        {
            if (!grid.Space(c).Contains(cell))
                return;
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{name[l]} : visez une autre case que la vôtre.", $"{name[l]}: aim at a square other than your own.")));
        }
        throw new LocalizedException(LocalizedText.Create(l => l.Pick(
            $"{name[l]} : {cell} n’est pas un point visible à {RulesText.Distance(rangeFeet, l)} ou moins.", $"{name[l]}: {cell} is not a point in sight within {RulesText.Distance(rangeFeet, l)}.")));
    }

    /// <summary>How many friends the caster protects from a spell: Sculpt Spells (1 + the spell's level, Evocation), else Careful Spell (Charisma modifier).</summary>
    private int SparedCount(CastPlan plan, bool careful)
    {
        var spell = plan.Spell.Spell;
        int sculpted = Stats().SculptSpellsSource is not null && spell.School == SpellSchool.Evocation ? 1 + spell.Level + plan.ExtraLevels : 0;
        return Math.Max(sculpted, careful ? Math.Max(1, Stats().AbilityModifier(Ability.Charisma)) : 0);
    }

    /// <summary>The friends protected among those caught, the weakest first; never the caster ("other creatures").</summary>
    private static List<Combatant> Spared(Combatant pc, AreaPlacement placed, int count) =>
        [.. placed.Caught.Where(c => c != pc && c.OnPartySide == pc.OnPartySide).OrderBy(c => c.HitPoints).Take(count)];

    private void SayCaught(LocalizedText name, AreaPlacement placed) => Say(LocalizedText.Create(l =>
        $"  {name[l]}{(placed.Shape.AllAround ? "" : l.Pick($" en {placed.Aim}", $" at {placed.Aim}"))}{l.Pick(" : ", ": ")}"
        + (placed.Caught.Count == 0 ? l.Pick("personne dans la zone", "nobody in the area") : string.Join(", ", placed.Caught.Select(c => c.Name[l]))) + "."));

    // ───────────── Breaths and items ─────────────

    /// <summary>What an area without a name of its own is called in a refusal.</summary>
    private static readonly LocalizedText AreaName = new("Zone", "Area");

    /// <summary>Whom an area of the current combatant catches: where the player aims it, else the best place; null when no enemy is within its reach.</summary>
    private IReadOnlyList<Combatant>? CaughtByCurrent(AreaOfEffect shape, int rangeFeet, LocalizedText name)
    {
        if (Aimed is not { } cell || shape.AllAround)
            return Place(Current, shape, rangeFeet)?.Caught;
        CheckAim(Current, shape, rangeFeet, cell, name);
        return Laid(Current, shape, cell).Caught;
    }

    /// <summary>What the best place for an area of the current combatant is worth: the enemies caught, less its friends (<see cref="FriendWeight"/>).</summary>
    internal double WorthOf(AreaOfEffect shape) => (Place(Current, shape, 0)?.Caught ?? []).Sum(c => c.OnPartySide == Current.OnPartySide ? -FriendWeight : 1);

    /// <summary>The area of an item forcing a save (its Cone when <paramref name="cone"/>), or of an oil poured on the ground; null when it has none.</summary>
    private (AreaOfEffect Shape, int RangeFeet)? ItemShape(ItemDefinition gear, bool cone) => gear.Use switch
    {
        SaveItemUse use when cone && use.ConeCharges is not null => (new(AreaShape.Cone, use.ConeFeet), 0),
        SaveItemUse { SingleTarget: true } => null,
        SaveItemUse { Cone: true } use => (new(AreaShape.Cone, use.RangeFeet), 0),
        SaveItemUse use => (new(AreaShape.Emanation, use.RangeFeet) { Choice = !use.Everyone }, 0),
        LastingItemUse { Poured: { } spell } => _catalog.Spells[spell].Effect?.Shape is { } shape ? (shape, PourFeet) : null,
        _ => null,
    };

    /// <summary>The area of an item, to be aimed at a square; null when there is nothing to aim.</summary>
    public AimedArea? AreaOfItem(ItemDefinition gear, bool cone = false) => ItemShape(gear, cone) is var (shape, range) ? AreaOf(shape, range) : null;

    // ───────────── Monsters' actions ─────────────

    /// <summary>Whether an action is read on the map: it has a shape, and there is a map.</summary>
    private bool OnMap(MonsterSaveAttackDefinition action) => Grid is not null && action.Shape is not null;

    /// <summary>Where a monster lays the area of its action to catch <paramref name="target"/>; null when it cannot.</summary>
    private AreaPlacement? PlaceAction(Combatant monster, MonsterSaveAttackDefinition action, Combatant target)
    {
        bool Affected(Combatant c) => !Holds(monster, action, c) && Size(c) <= action.MaxSize && !Immune(monster, action, c) && !Hindered(action, c);
        return Place(monster, action.Shape!, action.RangeFeet, target, affects: Affected) is { } placed ? placed with { Caught = [.. placed.Caught.Where(Affected)] } : null;
    }

    // ───────────── What the interface draws ─────────────

    /// <summary>The area the current combatant is about to aim, for the preview: from where, how far, whom it leaves alone and how many friends are protected.</summary>
    public sealed record AimedArea(AreaOfEffect Shape, int RangeFeet, IReadOnlyList<Combatant> Untouched, int Spared);

    /// <summary>The area of a spell as it would be cast now, to be aimed at a square; null when there is nothing to aim (on zones, no area, all around, swallowed).</summary>
    public AimedArea? AreaOf(CastPlan plan) => plan.Spell.Spell.Effect?.Shape?.Upcast(plan.ExtraLevels) is { } shape ? AreaOf(shape, plan.Spell.Spell.RangeFeet ?? 0, SparedCount(plan, careful: false)) : null;

    public AimedArea? AreaOf(AreaOfEffect shape, int rangeFeet, int spared = 0) =>
        Grid is null || shape.AllAround || Current.SwallowedBy is not null ? null
            : new(shape, rangeFeet, [.. _order.Distinct().Where(c => Untouched(Current, shape, c))], spared);

    /// <summary>Whom a spell laid to catch <paramref name="enemyId"/> would catch, those the player knows of.</summary>
    public IReadOnlyList<Combatant>? CaughtWith(CastPlan plan, string enemyId) =>
        PlaceSpell(Current, plan, Find(enemyId))?.Caught.Where(Spotted).ToList();

    /// <summary>A square an area can be aimed at now, whoever is there; null when there is none.</summary>
    public Cell? AnyAim(AimedArea area) => Grid is null ? null
        : Grid.Map.Cells().Where(c => GridAims.CanAim(Grid.Map, area.Shape.OnGrid, Grid.Space(Current), area.RangeFeet / GridField.Feet, c)).Select(c => (Cell?)c).FirstOrDefault();
}
