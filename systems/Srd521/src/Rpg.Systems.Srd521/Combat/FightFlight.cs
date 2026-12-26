using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;
using Rpg.Tactics;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Height on a map: whoever flies rises and comes down for as many feet of movement, moves at that height, and falls when it cannot stay
/// aloft (SRD, Flying, Falling). Distances count the height (<see cref="Footprint.Height"/>), so reach, range and Opportunity Attacks
/// follow. On zones, nobody has a height.
/// </summary>
public sealed partial class Fight
{
    /// <summary>How high a creature that plays by itself flies: out of reach of most weapons.</summary>
    private const int SoarFeet = 20;

    /// <summary>How high <paramref name="c"/> is above the ground, in feet; 0 on zones.</summary>
    public int HeightOf(Combatant c) => GridField.Feet * (Grid?.Height(c) ?? 0);

    /// <summary>Whether <paramref name="c"/>, or what it rides, can fly now.</summary>
    public bool CanFly(Combatant c) => CreatureOf(MountOf(c) ?? c).FlySpeed > 0 || c.DragonWingsActive;

    /// <summary>The highest <paramref name="c"/> can go here, in feet.</summary>
    public int HighestFlight(Combatant c) => Grid is not { } grid ? 0
        : grid.Map.CeilingFeet == 0 ? 200 : Math.Max(0, grid.Map.CeilingFeet - GridField.Feet * grid.Side(c));

    /// <summary>Null when the current combatant can go to that height now.</summary>
    public LocalizedText? CanFlyTo(int feet) => Try(() => CheckFlight(feet));

    private int CheckFlight(int feet)
    {
        if (Grid is not { } grid)
            throw new LocalizedException("Ce combat se joue sans carte.", "This fight is played without a map.");
        EnsureCanMove();
        var c = Current;
        if (!CanFly(c))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne vole pas.", $"{c.Name[l]} cannot fly.")));
        if (c.Conditions.Has(Condition.Prone))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} est À terre.", $"{c.Name[l]} is Prone.")));
        int height = Math.Max(0, feet) / GridField.Feet, now = grid.Height(c);
        if (height == now)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} est déjà à cette hauteur.", $"{c.Name[l]} is already at that height.")));
        if (height * GridField.Feet > HighestFlight(c))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Pas plus haut que {RulesText.Distance(HighestFlight(c), l)} ici.", $"No higher than {RulesText.Distance(HighestFlight(c), l)} here.")));
        if (_order.Any(o => o.GrappledBy == c.Id && !o.Dead))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} tient quelqu’un.", $"{c.Name[l]} is holding someone.")));
        int cost = GridField.Feet * Math.Abs(height - now);
        if (cost > c.MovementLeft)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Il faut {RulesText.Distance(cost, l)} de déplacement, il en reste {RulesText.Distance(c.MovementLeft, l)}.", $"It takes {RulesText.Distance(cost, l)} of movement, {RulesText.Distance(c.MovementLeft, l)} left.")));
        if (!grid.Free(c, grid.At(c), height))
            throw new LocalizedException(height == 0 ? new LocalizedText("Pas la place de se poser ici.", "No room to land here.") : new LocalizedText("La place est prise à cette hauteur.", "Someone is at that height."));
        return height;
    }

    /// <summary>The current combatant rises or comes down to <paramref name="feet"/> above the ground, enemies striking as it leaves their reach.</summary>
    public void FlyTo(int feet)
    {
        int height = CheckFlight(feet);
        var (c, grid) = (Current, Grid!);
        int cost = GridField.Feet * Math.Abs(height - grid.Height(c));
        var (from, to) = (grid.Space(c), grid.Space(c) with { Height = height });
        if (Spotted(c))
            Say(LocalizedText.Create(l => height == 0 ? l.Pick($"{c.Name[l]} se pose.", $"{c.Name[l]} lands.")
                : l.Pick($"{c.Name[l]} vole à {RulesText.Distance(height * GridField.Feet, l)} de haut.", $"{c.Name[l]} flies {RulesText.Distance(height * GridField.Feet, l)} up.")));
        if (!c.Disengaged)
            foreach (var opponent in Opponents(c).Where(o => CanStrikeInPassing(o, c) && Threatens(o, from) && !Threatens(o, to)).ToList())
            {
                OpportunityAttack(opponent, c);
                if (IsOver || c.IsDown)
                    return;
            }
        if (c.Incapacitated || Speed(c) == 0 || grid.Space(c) != from)
            return;
        c.MovementLeft -= cost;
        var inMelee = Opponents(c).Where(o => InMelee(c, o)).ToList();
        grid.SetHeight(c, height);
        if (Opponents(c).Any(o => InMelee(c, o) && !inMelee.Contains(o)))
            Arrive(c, inMelee);
        EnterEmanations(c);
        CheckGrapples();
    }

    /// <summary>Whoever cannot stay aloft any more falls: Incapacitated or Prone without hovering, held still, no Fly Speed left.</summary>
    private void CheckAloft()
    {
        if (Grid is not { AnyoneAloft: true } grid)
            return;
        foreach (var c in _order.Distinct().Where(c => grid.Own(c) is not null && MountOf(c) is null && grid.OwnHeight(c) > 0).ToList())
        {
            if (Absent(c) || c.SwallowedBy is not null)
            {
                grid.SetHeight(c, 0);
                continue;
            }
            bool flies = CanFly(c);
            if (!c.Dead && flies && (Hovers(c) || !c.Incapacitated && !c.IsDown && !c.Conditions.Has(Condition.Prone) && !c.Conditions.Has(Condition.Restrained) && !c.Conditions.Has(Condition.Grappled)))
                continue;
            int feet = HeightOf(c);
            var fallen = c.Dead ? [] : new[] { c, RiderOf(c) }.OfType<Combatant>().Where(f => !f.Dead).ToList();
            grid.SetHeight(c, 0);
            grid.Settle(c);
            foreach (var f in fallen)
                Fall(f, f, feet, LocalizedText.Create(l => l.Pick($"  {f.Name[l]} tombe de {RulesText.Distance(feet, l)} de haut !", $"  {f.Name[l]} falls {RulesText.Distance(feet, l)}!")));
        }
    }

    /// <summary>Whether it stays aloft whatever happens to it (SRD, Hover).</summary>
    private bool Hovers(Combatant c) => c.Monster is { } monster ? monster.Hover : HasEffect(c, Magic.Spellcasting.FlyEffect);

    /// <summary>1d6 Bludgeoning damage for every 10 feet (20d6 at most), and Prone.</summary>
    private void Fall(Combatant target, Combatant cause, int feet, LocalizedText told)
    {
        Say(told);
        if (feet < 10)
            return;
        var name = new LocalizedText("La chute", "The fall");
        var (value, text) = RollDamage(Rpg.Core.Dice.DiceExpression.Parse($"{Math.Min(20, feet / 10)}d6"), critical: false, greatWeapon: false);
        int dealt = Damage(cause, MonsterActionSource("fall", name, DamageType.Bludgeoning, null), target, value, DamageType.Bludgeoning, critical: false, LocalizedText.Invariant(text));
        if (dealt > 0)
            ApplyCondition(target, new SaveEffect(Ability.Dexterity, 0) { Condition = new(Condition.Prone) }, name, cause);
    }

    // ───────────── Creatures that play by themselves ─────────────

    /// <summary>The start of an automatic turn on a map: whoever strikes better than it shoots comes down, then doors are seen to.</summary>
    internal void TakeTheField(Combatant c)
    {
        if (Grid is null || c != Current)
            return;
        if (Grid.Height(c) > 0 && !c.Incapacitated && !c.IsDown && !ShootsBest(c))
            Swoop(c);
        if (!IsOver)
            OpenTheWay(c);
    }

    private bool ShootsBest(Combatant c)
    {
        var attacks = AttacksOf(c);
        double far = attacks.Where(o => !o.Melee && o.CanReach(30)).Select(o => o.AverageDamage).DefaultIfEmpty(0).Max();
        return far > 0 && far >= attacks.Where(o => o.Melee).Select(o => o.AverageDamage).DefaultIfEmpty(0).Max();
    }

    /// <summary>Lands where it is, else on the nearest free square it can fly over.</summary>
    private void Swoop(Combatant c)
    {
        if (CanFlyTo(0) is null)
        {
            FlyTo(0);
            return;
        }
        if (Speed(c) == 0)
            return;
        var reach = Reachable(c);
        int down = HeightOf(c);
        if (reach.Cells.Where(x => x.Value.CanStop && WalkCost(c, x.Value.Cost) + down <= c.MovementLeft && Grid!.Free(c, x.Key, 0))
                .OrderBy(x => x.Value.Cost).ThenBy(x => x.Key.Y).ThenBy(x => x.Key.X).Select(x => (Cell?)x.Key).FirstOrDefault() is not { } spot || spot == reach.Start)
            return;
        MoveTo(spot);
        if (!IsOver && CanFlyTo(0) is null)
            FlyTo(0);
    }

    /// <summary>
    /// Its turn done, a flying monster that shoots, or that nobody strikes as it leaves (Flyby), goes out of reach with the movement left. It
    /// never pays for it with an Opportunity Attack.
    /// </summary>
    internal void Soar(Combatant c)
    {
        if (Grid is null || c != Current || IsOver || c.Monster is not { } monster || !CanFly(c) || Grid.Height(c) > 0 || !ShootsBest(c) && !monster.Has<NoOpportunityAttacksTrait>())
            return;
        int feet = Math.Min(SoarFeet, Math.Min(HighestFlight(c), c.MovementLeft)) / GridField.Feet * GridField.Feet;
        if (feet < 10 || CanFlyTo(feet) is not null)
            return;
        var (from, to) = (Grid.Space(c), Grid.Space(c) with { Height = feet / GridField.Feet });
        if (c.Disengaged || !Opponents(c).Any(o => CanStrikeInPassing(o, c) && Threatens(o, from) && !Threatens(o, to)))
            FlyTo(feet);
    }
}
