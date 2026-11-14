using Rpg.Localization;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Positions on the line of bands (<see cref="Fight.RangeBetween"/>): the player character stays at 0 and leads the party;
/// enemies stand at their band (<see cref="Combatant.Range"/>); a companion or an ally may step forward on its own
/// (<see cref="Combatant.Advance"/>) to reach an enemy, and come back to the party. Every distance is measured between two
/// combatants, so an enemy in melee with a companion who went ahead may be near the player character.
/// </summary>
public sealed partial class Fight
{
    /// <summary>
    /// <paramref name="mover"/> (not the player character) steps one band toward <paramref name="target"/>: enemies in melee
    /// with it that it leaves make their Opportunity Attacks (unless it Disengaged), then it moves.
    /// </summary>
    private void Step(Combatant mover, Combatant target)
    {
        if (target.Dead || target == mover || (mover.IsEnemy && target.IsEnemy))
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        var range = RangeBetween(mover, target);
        if (range == CombatRange.Melee)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est déjà au contact.", $"{target.Name[l]} is already in melee.")));
        int direction = Math.Sign(BandIndex(target) - BandIndex(mover));
        var to = range - 1;
        Spend(mover, StepCostFor(mover, range, to));
        int from = BandIndex(mover);
        var inMelee = Opponents(mover).Where(o => !o.Dead && RangeBetween(mover, o) == CombatRange.Melee).ToList();
        // Whoever stands in melee with the mover and will not any more takes its chance.
        var left = Opponents(mover).Where(o => !o.Dead && RangeBetween(mover, o) == CombatRange.Melee && BandIndex(o) != from + direction).ToList();
        foreach (var opponent in left)
        {
            if (mover.IsDown || IsOver)
                return;
            OpportunityAttack(opponent, mover);
        }
        if (mover.IsDown || IsOver)
            return;
        if (mover.OnPartySide)
        {
            mover.Advance = Math.Clamp(mover.Advance + direction, 0, (int)CombatRange.Far);
            if (MountOf(mover) is { } mount)
                mount.Advance = mover.Advance;
        }
        else
            mover.Range = (CombatRange)Math.Clamp((int)mover.Range + direction, (int)CombatRange.Melee, (int)CombatRange.Far);
        Say(LocalizedText.Create(l => target.OnPartySide && mover.OnPartySide
            ? l.Pick($"{mover.Name[l]} revient vers {target.Name[l]} ({RangeBetween(mover, target).Name()[l]}).", $"{mover.Name[l]} moves back toward {target.Name[l]} ({RangeBetween(mover, target).Name()[l]}).")
            : mover.OnPartySide
                ? l.Pick($"{mover.Name[l]} s’avance vers {target.Name[l]} ({RangeBetween(mover, target).Name()[l]}).", $"{mover.Name[l]} moves toward {target.Name[l]} ({RangeBetween(mover, target).Name()[l]}).")
                : l.Pick($"{mover.Name[l]} s’approche de {target.Name[l]} ({RangeBetween(mover, target).Name()[l]}).", $"{mover.Name[l]} moves toward {target.Name[l]} ({RangeBetween(mover, target).Name()[l]}).")));
        // Arriving in melee of opponents: they are found, Spirit Guardians strike, a readied attack goes off.
        foreach (var opponent in Opponents(mover).Where(o => !o.Dead && RangeBetween(mover, o) == CombatRange.Melee).ToList())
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
            foreach (var cube in Opponents(mover).Where(o => !o.Dead && RangeBetween(mover, o) == CombatRange.Melee && !inMelee.Contains(o)).ToList())
                WalkIntoCube(cube, [mover]);
        // A monster's Spirit Guardians: its Emanation reaches whoever is now in melee with it.
        foreach (var opponent in Opponents(mover).Where(o => !o.Dead && RangeBetween(mover, o) == CombatRange.Melee).ToList())
            MonsterSpiritGuardians(mover.IsEnemy ? mover : opponent, mover.IsEnemy ? opponent : mover);
    }

    /// <summary>"Mira est trop loin de Thorin (proche) : il faut être au contact."</summary>
    internal static LocalizedText OutOfReach(Combatant from, Combatant to) => LocalizedText.Create(l => l.Pick(
        $"{to.Name[l]} est trop loin de {from.Name[l]} ({RangeBetween(from, to).Name()[l]}) : il faut être au contact.",
        $"{to.Name[l]} is too far from {from.Name[l]} ({RangeBetween(from, to).Name()[l]}): they must be within reach."));

    /// <summary>Whether a companion or an ally stands apart from the party (it stepped forward on its own).</summary>
    public static bool Apart(Combatant c) => c.OnPartySide && c.Advance > 0;

    /// <summary>
    /// The current companion or ally steps back one band toward the player character (to tend them, to stand with the
    /// party again). Null when it can; else why not.
    /// </summary>
    public LocalizedText? CanRejoin()
    {
        var c = Current;
        if (c.IsHero || c.IsEnemy)
            return new("Seuls les compagnons et les alliés s’écartent du groupe.", "Only companions and allies move apart from the party.");
        if (!Apart(c))
            return LocalizedText.Create(l => l.Pick($"{c.Name[l]} est déjà avec le groupe.", $"{c.Name[l]} is already with the party."));
        return null;
    }

    /// <summary>The current companion or ally steps back toward the player character (<see cref="CanRejoin"/>).</summary>
    public void Rejoin()
    {
        if (CanRejoin() is { } reason)
            throw new LocalizedException(reason);
        EnsureCanMove();
        Step(Current, Player);
    }

    /// <summary>
    /// The player character retreats or flees: companions and allies who went ahead come back with the party (those in melee
    /// with an enemy take its Opportunity Attack unless they Disengaged).
    /// </summary>
    private void GatherParty()
    {
        foreach (var member in PartySide.Where(Apart).ToList())
        {
            foreach (var enemy in Enemies.Where(e => !e.Dead && RangeBetween(member, e) == CombatRange.Melee && BandIndex(e) != 0).ToList())
            {
                if (member.IsDown || IsOver)
                    break;
                OpportunityAttack(enemy, member);
            }
            member.Advance = 0;
        }
    }
}
