using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// SRD "Mounted Combat", on zones: a party character mounts an ally of the party's side at least one size larger than them
/// (Find Steed's steed, a follower's horse) within reach, for half their Speed, and dismounts the same way. The mount is
/// controlled: it no longer takes its own turn, moves as its rider directs (the rider's movement is the mount's Speed) and
/// spends its action on the rider's turn on Dash, Disengage or Dodge. A rider knocked Prone makes a DC 10 Dexterity saving
/// throw or falls; a mount knocked Prone throws its rider unless they use their Reaction to land on their feet; a mount
/// down or gone leaves its rider Prone.
/// </summary>
public sealed partial class Fight
{
    /// <summary>The DC of the Dexterity saving throw to stay in the saddle.</summary>
    public const int StayMountedDc = 10;

    /// <summary>The mount <paramref name="rider"/> is riding, or null.</summary>
    public Combatant? MountOf(Combatant rider) => rider.MountId is { } id ? _order.FirstOrDefault(c => c.Id == id) : null;

    /// <summary>The party character riding <paramref name="mount"/>, or null.</summary>
    public Combatant? RiderOf(Combatant mount) => _order.FirstOrDefault(c => c.MountId == mount.Id);

    /// <summary>The allies the current party character could mount now (standing, large enough, free, within reach).</summary>
    public IEnumerable<Combatant> Mountable() =>
        Current.IsPlayer && Current.MountId is null
            ? Allies.Where(a => CanMount(a.Id) is null)
            : [];

    /// <summary>Null when the current party character can mount <paramref name="allyId"/> now; else why not.</summary>
    public LocalizedText? CanMount(string allyId) => Try(() => CheckMount(Find(allyId)));

    private void CheckMount(Combatant mount)
    {
        EnsureCanMove();
        var rider = Current;
        if (!rider.IsPlayer)
            throw new LocalizedException("Seuls les personnages du groupe montent en selle.", "Only the party's characters ride.");
        if (rider.MountId is not null)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{rider.Name[l]} est déjà en selle.", $"{rider.Name[l]} is already mounted.")));
        if (!mount.IsAlly || mount.IsDown || mount.Incapacitated || RiderOf(mount) is not null)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{mount.Name[l]} ne peut pas servir de monture.", $"{mount.Name[l]} cannot be ridden.")));
        if (Size(mount) <= Size(rider))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{mount.Name[l]} est trop petit pour porter {rider.Name[l]}.", $"{mount.Name[l]} is too small to carry {rider.Name[l]}.")));
        if (RangeBetween(rider, mount) != CombatRange.Melee)
            throw new LocalizedException(OutOfReach(rider, mount));
        if (rider.MovementLeft < SaddleCost(rider))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Monter en selle coûte la moitié de la Vitesse ({RulesText.Distance(SaddleCost(rider), l)}).", $"Mounting costs half the Speed ({RulesText.Distance(SaddleCost(rider), l)}).")));
    }

    /// <summary>Half the rider's own Speed: what mounting or dismounting costs.</summary>
    private int SaddleCost(Combatant rider) => (WildShapeBeastOf(rider)?.Speed ?? StatsOf(rider).Speed) / 2;

    /// <summary>The current party character mounts <paramref name="allyId"/>: it is controlled from now on.</summary>
    public void Mount(string allyId)
    {
        var mount = Find(allyId);
        CheckMount(mount);
        var rider = Current;
        int spent = Speed(rider) - rider.MovementLeft + SaddleCost(rider);
        rider.MountId = mount.Id;
        mount.Advance = rider.Advance;
        // The rest of this turn's movement is the mount's, less what the rider already spent.
        rider.MovementLeft = Math.Max(0, Speed(mount) - spent);
        rider.MountActionUsed = mount.ActionUsed;
        Say(LocalizedText.Create(l => l.Pick($"{rider.Name[l]} monte en selle sur {mount.Name[l]}.", $"{rider.Name[l]} mounts {mount.Name[l]}.")));
    }

    /// <summary>Null when the current party character can dismount now; else why not.</summary>
    public LocalizedText? CanDismount() => Try(() =>
    {
        EnsureCanMove();
        if (MountOf(Current) is null)
            throw new LocalizedException("Personne n’est en selle.", "Nobody is mounted.");
        if (Current.MovementLeft < SaddleCost(Current))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Descendre de selle coûte la moitié de la Vitesse ({RulesText.Distance(SaddleCost(Current), l)}).", $"Dismounting costs half the Speed ({RulesText.Distance(SaddleCost(Current), l)}).")));
    });

    /// <summary>The current party character dismounts: the mount acts on its own again from its next turn.</summary>
    public void Dismount()
    {
        if (CanDismount() is { } reason)
            throw new LocalizedException(reason);
        var rider = Current;
        var mount = MountOf(rider)!;
        rider.MovementLeft -= SaddleCost(rider);
        rider.MountId = null;
        rider.MovementLeft = Math.Min(rider.MovementLeft, Speed(rider));
        Say(LocalizedText.Create(l => l.Pick($"{rider.Name[l]} descend de {mount.Name[l]}.", $"{rider.Name[l]} dismounts {mount.Name[l]}.")));
    }

    /// <summary>What a controlled mount does with its action on its rider's turn.</summary>
    public enum MountAction { Dash, Disengage, Dodge }

    /// <summary>Null when the current rider's mount can take <paramref name="action"/> now; else why not.</summary>
    public LocalizedText? CanMountAct(MountAction action) => Try(() =>
    {
        EnsureNotOver();
        if (MountOf(Current) is not { } mount)
            throw new LocalizedException("Personne n’est en selle.", "Nobody is mounted.");
        if (Current.MountActionUsed || mount.Incapacitated)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{mount.Name[l]} a déjà agi à ce tour.", $"{mount.Name[l]} already acted this turn.")));
    });

    /// <summary>The current rider's mount takes <paramref name="action"/>: Dash (its Speed again), Disengage or Dodge.</summary>
    public void MountAct(MountAction action)
    {
        if (CanMountAct(action) is { } reason)
            throw new LocalizedException(reason);
        var rider = Current;
        var mount = MountOf(rider)!;
        rider.MountActionUsed = true;
        switch (action)
        {
            case MountAction.Dash:
                rider.MovementLeft += Speed(mount);
                break;
            case MountAction.Disengage:
                rider.Disengaged = true;
                mount.Disengaged = true;
                break;
            case MountAction.Dodge:
                mount.Dodging = true;
                break;
        }
        var name = action switch
        {
            MountAction.Dash => new LocalizedText("Pointe", "Dash"),
            MountAction.Disengage => new LocalizedText("Désengagement", "Disengage"),
            _ => new LocalizedText("Esquive", "Dodge"),
        };
        Say(LocalizedText.Create(l => l.Pick($"{mount.Name[l]} ({rider.Name[l]} en selle) : {name[l]}.", $"{mount.Name[l]} ({rider.Name[l]} riding): {name[l]}.")));
    }

    /// <summary>
    /// Who falls from the saddle: a rider whose mount is down or gone (Prone), whose mount is Prone (unless their Reaction
    /// lands them on their feet), or who is Prone themselves (a DC 10 Dexterity saving throw to stay in the saddle).
    /// </summary>
    private void CheckRiders()
    {
        foreach (var rider in _order.Where(c => c.MountId is not null).ToList())
        {
            var mount = MountOf(rider);
            if (mount is null || mount.IsDown)
            {
                Fall(rider, mount, prone: true);
                continue;
            }
            if (mount.Conditions.Has(Condition.Prone))
            {
                bool landed = !rider.ReactionUsed && !rider.Incapacitated;
                if (landed)
                    rider.ReactionUsed = true;
                Fall(rider, mount, prone: !landed);
                continue;
            }
            if (rider.Conditions.Has(Condition.Prone) && !rider.IsDown)
            {
                var save = RollSave(rider, Ability.Dexterity, StayMountedDc, null);
                Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(rider, Ability.Dexterity))[l] + l.Pick(" (rester en selle)", " (staying in the saddle)")));
                if (save.Success == true)
                    rider.Conditions = rider.Conditions.Without(Condition.Prone);
                else
                    Fall(rider, mount, prone: true);
            }
            else if (rider.IsDown)
                Fall(rider, mount, prone: false);
        }
    }

    private void Fall(Combatant rider, Combatant? mount, bool prone)
    {
        rider.MountId = null;
        rider.MovementLeft = Math.Min(rider.MovementLeft, Speed(rider));
        if (prone)
            rider.Conditions = rider.Conditions.With(Condition.Prone);
        var from = mount?.Name ?? new LocalizedText("sa monture", "their mount");
        Say(LocalizedText.Create(l => l.Pick($"{rider.Name[l]} tombe de {from[l]}", $"{rider.Name[l]} falls from {from[l]}")
            + (rider.IsDown ? "." : prone ? l.Pick(" (À terre).", " (Prone).") : l.Pick(" et retombe sur ses pieds (Réaction).", " and lands on their feet (Reaction)."))));
    }
}
