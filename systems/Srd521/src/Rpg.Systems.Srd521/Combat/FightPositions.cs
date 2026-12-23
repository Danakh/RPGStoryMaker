using Rpg.Localization;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Positions: every distance is asked of the <see cref="Field"/> and every move goes through it, so that no rule knows how the
/// battlefield is drawn. What a move costs and brings about is decided here: Difficult Terrain, Opportunity Attacks, what awaits
/// those who come into melee. The player character leads the party: their moves are the party's (<see cref="Approach"/>,
/// <see cref="Retreat"/>); a companion or an ally may go ahead on its own to reach an enemy, and come back.
/// </summary>
public sealed partial class Fight
{
    /// <summary>How far apart two creatures in melee are at most, in feet.</summary>
    internal const int Reach = 5;

    /// <summary>How far from the party a creature that goes away leaves the fight, in feet.</summary>
    internal const int Far = 60;

    /// <summary>Where everyone stands.</summary>
    internal IBattlefield Field { get; private set; } = new LineField();

    // ───────────── Distances ─────────────

    /// <summary>The distance between two combatants, in feet.</summary>
    public int Distance(Combatant a, Combatant b) => Field.Distance(a, b);

    /// <summary>Whether two combatants are within reach of each other.</summary>
    public bool InMelee(Combatant a, Combatant b) => Field.Distance(a, b) <= Reach;

    /// <summary>The distance between the <see cref="Actor"/> (the party character acting now) and <paramref name="other"/>, in feet.</summary>
    internal int DistanceTo(Combatant other) => Field.Distance(Actor, other);

    /// <summary>Whether <paramref name="other"/> is in melee with the <see cref="Actor"/>.</summary>
    internal bool InMelee(Combatant other) => InMelee(Actor, other);

    /// <summary>Whether <paramref name="other"/> is reached by what the <see cref="Actor"/> aims at the group of <paramref name="target"/>.</summary>
    internal bool Together(Combatant other, Combatant target) => Field.Together(Actor, other, target);

    /// <summary>The band where <paramref name="c"/> stands from the player character: what a fight without a map is saved with.</summary>
    internal CombatRange BandOf(Combatant c) => CombatRanges.Of(Distance(Player, c));

    /// <summary>"Mira est trop loin de Thorin (proche) : il faut être au contact."</summary>
    private LocalizedText OutOfReach(Combatant from, Combatant to)
    {
        var distance = Field.Describe(from, to);
        return LocalizedText.Create(l => l.Pick(
            $"{to.Name[l]} est trop loin de {from.Name[l]} ({distance[l]}) : il faut être au contact.",
            $"{to.Name[l]} is too far from {from.Name[l]} ({distance[l]}): they must be within reach."));
    }

    // ───────────── Moves ─────────────

    /// <summary>
    /// The steps that take <paramref name="mover"/> into melee with <paramref name="target"/>, at what they really cost: an enemy is
    /// hindered by what the party set in its way (<see cref="Hindrance"/>).
    /// </summary>
    internal IEnumerable<FieldStep> StepsToward(Combatant mover, Combatant target)
    {
        foreach (var step in Field.Toward(mover, target))
            yield return mover.IsEnemy && Grid is null ? step with { Cost = step.Cost + Hindrance(mover, target, step.Distance) } : step;
    }

    /// <summary>
    /// The movement <paramref name="enemy"/> spends on top of a step that takes it <paramref name="distance"/> feet from
    /// <paramref name="target"/>: 10 feet to come into melee inside Spirit Guardians (the last 10 feet of their 15-foot Emanation,
    /// where its Speed is halved), 10 feet to walk where an area was left on the ground (Grease's Difficult Terrain, a 10-foot square).
    /// </summary>
    private int Hindrance(Combatant enemy, Combatant target, int distance)
    {
        bool inMelee = distance <= Reach;
        // In melee with its target, it stands where they do.
        int fromPlayer = inMelee ? Distance(Player, target) : distance;
        return (inMelee && InSpiritGuardians(target) ? 10 : 0)
            + (_lingering.Any(a => a.CasterId is null && a.Band.Feet() == fromPlayer) && OnTheGround(enemy) ? 10 : 0);
    }

    /// <summary>The next step of <paramref name="mover"/> toward <paramref name="target"/> (<see cref="StepsToward"/>); null when they are in melee.</summary>
    internal FieldStep? NextStep(Combatant mover, Combatant target)
    {
        if (Grid is not null)
            return Stretch(mover, target);
        foreach (var step in StepsToward(mover, target))
            return step;
        return null;
    }

    private static LocalizedText AlreadyInMelee(Combatant target) =>
        LocalizedText.Create(l => l.Pick($"{target.Name[l]} est déjà au contact.", $"{target.Name[l]} is already in melee."));

    /// <summary><paramref name="c"/> is about to go out of the reach of all those in melee with it: they make their Opportunity Attacks.</summary>
    private void LeaveReach(Combatant c)
    {
        foreach (var opponent in Opponents(c).Where(o => InMelee(o, c)).ToList())
        {
            if (c.IsDown || IsOver)
                return;
            OpportunityAttack(opponent, c);
        }
    }

    /// <summary>The <see cref="Actor"/> pushes <paramref name="target"/> out of its reach; returns what to tell, without a full stop.</summary>
    private LocalizedText Push(Combatant target, int feet = 10)
    {
        Field.Push(Actor, target, feet);
        var distance = Field.Describe(Actor, target);
        return InMelee(target)
            ? LocalizedText.Create(l => l.Pick($"{target.Name[l]} n’a nulle part où reculer", $"{target.Name[l]} has nowhere left to go"))
            : LocalizedText.Create(l => l.Pick($"{target.Name[l]} est repoussé ({distance[l]})", $"{target.Name[l]} is pushed away ({distance[l]})"));
    }

    /// <summary>
    /// <paramref name="mover"/> (not the player character) takes a step toward <paramref name="target"/>: enemies in melee
    /// with it that it leaves make their Opportunity Attacks (unless it Disengaged), then it moves.
    /// </summary>
    private void Step(Combatant mover, Combatant target)
    {
        if (target.Dead || target == mover || (mover.IsEnemy && target.IsEnemy))
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (NextStep(mover, target) is not { } step)
            throw new LocalizedException(InMelee(mover, target) ? AlreadyInMelee(target)
                : LocalizedText.Create(l => l.Pick($"{mover.Name[l]} ne peut pas s’approcher davantage de {target.Name[l]}.", $"{mover.Name[l]} cannot get any closer to {target.Name[l]}.")));
        if (Grid is not null)
        {
            if (mover.MovementLeft < step.Cost)
                Spend(mover, step.Cost);
            WalkToward(mover, target);
            return;
        }
        Spend(mover, step.Cost);
        var inMelee = Opponents(mover).Where(o => InMelee(mover, o)).ToList();
        // Whoever stands in melee with the mover and will not any more takes its chance.
        foreach (var opponent in Field.LeftBehind(mover, target, inMelee))
        {
            if (mover.IsDown || IsOver)
                return;
            OpportunityAttack(opponent, mover);
        }
        if (mover.IsDown || IsOver)
            return;
        Field.StepToward(mover, target);
        if (MountOf(mover) is { } mount)
            Field.PlaceWith(mount, mover);
        var distance = Field.Describe(mover, target);
        Say(LocalizedText.Create(l => target.OnPartySide && mover.OnPartySide
            ? l.Pick($"{mover.Name[l]} revient vers {target.Name[l]} ({distance[l]}).", $"{mover.Name[l]} moves back toward {target.Name[l]} ({distance[l]}).")
            : mover.OnPartySide
                ? l.Pick($"{mover.Name[l]} s’avance vers {target.Name[l]} ({distance[l]}).", $"{mover.Name[l]} moves toward {target.Name[l]} ({distance[l]}).")
                : l.Pick($"{mover.Name[l]} s’approche de {target.Name[l]} ({distance[l]}).", $"{mover.Name[l]} moves toward {target.Name[l]} ({distance[l]}).")));
        Arrive(mover, inMelee);
    }

    /// <summary>
    /// <paramref name="mover"/> just came into melee of opponents (those of <paramref name="inMelee"/> it was with already): they are found,
    /// Spirit Guardians strike, a readied attack goes off.
    /// </summary>
    private void Arrive(Combatant mover, IReadOnlyCollection<Combatant> inMelee)
    {
        foreach (var opponent in Opponents(mover).Where(o => InMelee(mover, o)).ToList())
        {
            var enemy = mover.IsEnemy ? mover : opponent;
            RevealTo(enemy);
            if (mover.OnPartySide && enemy.HideDc > 0 && !mover.Incapacitated && CanSee(mover, enemy))
                EndHiding(enemy, LocalizedText.Create(l => l.Pick($"{mover.Name[l]} au contact le voit", $"{mover.Name[l]} in melee sees it")));
            if (mover.IsEnemy)
            {
                SpiritGuardians(mover);
                TriggerReadied(mover);
                break;
            }
        }
        // An unnoticed gelatinous cube it steps up to: it walks into it.
        if (mover.OnPartySide)
            foreach (var cube in Opponents(mover).Where(o => InMelee(mover, o) && !inMelee.Contains(o)).ToList())
                WalkIntoCube(cube, [mover]);
        // A monster's Spirit Guardians: its Emanation reaches whoever is now in melee with it.
        foreach (var opponent in Opponents(mover).Where(o => InMelee(mover, o)).ToList())
            MonsterSpiritGuardians(mover.IsEnemy ? mover : opponent, mover.IsEnemy ? opponent : mover);
    }

    // ───────────── Apart from the party ─────────────

    /// <summary>Whether a companion or an ally stands apart from the party (it went ahead on its own).</summary>
    public bool Apart(Combatant c) => Grid is null && c.OnPartySide && !InMelee(Player, c);

    /// <summary>
    /// The player character retreats or flees: companions and allies who went ahead come back with the party (those in melee
    /// with an enemy take its Opportunity Attack unless they Disengaged).
    /// </summary>
    private void GatherParty()
    {
        foreach (var member in PartySide.Where(Apart).ToList())
        {
            foreach (var enemy in Field.LeftBehind(member, Player, Enemies.Where(e => !e.Dead)))
            {
                if (member.IsDown || IsOver)
                    break;
                OpportunityAttack(enemy, member);
            }
            Field.PlaceWith(member, Player);
        }
    }
}
