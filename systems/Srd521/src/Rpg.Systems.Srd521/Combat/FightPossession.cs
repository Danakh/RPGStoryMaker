using Rpg.Localization;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// The ghost's Possession: on a failed save, the ghost disappears into a party character, who is Incapacitated and loses
/// control of their body. The game's reading on a line of bands: the ghost stands where the body stands and can't be targeted
/// (<see cref="Combatant.Possessing"/>); on each of its turns it strikes another member of the party's side with the body's
/// own weapons; the party may strike the body (<see cref="CheckAttack"/>) to drop it to 0 Hit Points, which ends the
/// possession. The ghost only possesses someone while another member of the party's side stands, and leaves the body (a
/// Bonus Action) once nobody else is left to strike.
/// </summary>
public sealed partial class Fight
{
    /// <summary>A monster inside a body it possesses: it can be neither seen nor targeted.</summary>
    public static bool Absent(Combatant c) => c.Possessing is not null;

    /// <summary>Whether <paramref name="target"/> can be possessed by <paramref name="monster"/> now: someone else of the party's side still stands.</summary>
    private bool Possessable(Combatant monster, Combatant target) =>
        monster.Possessing is null && target.PossessedBy is null && target.IsPlayer
        && PartySide.Any(o => o != target && !o.IsDown && o.PossessedBy is null);

    /// <summary>A failed save against Possession: the ghost disappears into <paramref name="body"/>, Incapacitated.</summary>
    private void Possess(Combatant monster, Combatant body, LocalizedText action)
    {
        EndGrapplesOf(monster);
        monster.Possessing = body.Id;
        monster.Range = (CombatRange)Math.Min((int)CombatRange.Far, BandIndex(body));
        body.PossessedBy = monster.Id;
        body.Conditions = body.Conditions.With(Condition.Incapacitated);
        Say(LocalizedText.Create(l => l.Pick(
                $"  {monster.Name[l]} disparaît dans le corps de {body.Name[l]} ({action[l]}) : {body.Name[l]} est Neutralisé et perd le contrôle de son corps, que {monster.Name[l]} dirige, jusqu’à ce qu’il tombe à 0 point de vie.",
                $"  {monster.Name[l]} vanishes into {body.Name[l]}’s body ({action[l]}): {body.Name[l]} is Incapacitated and loses control of their body, which {monster.Name[l]} drives, until it drops to 0 Hit Points.")),
            LocalizedText.Create(l => l.Pick($"{monster.Name[l]} possède {body.Name[l]} !", $"{monster.Name[l]} possesses {body.Name[l]}!")));
    }

    private void EndGrapplesOf(Combatant c)
    {
        foreach (var held in _order.Where(o => o.GrappledBy == c.Id).ToList())
            EndGrapple(held, new("l’agrippeur a disparu", "the grappler vanished"));
    }

    /// <summary>The possession ends: the ghost reappears within 5 feet of the body, which is itself again.</summary>
    private void EndPossession(Combatant monster, LocalizedText why)
    {
        if (monster.Possessing is not { } id)
            return;
        var body = Find(id);
        monster.Possessing = null;
        monster.Range = (CombatRange)Math.Min((int)CombatRange.Far, BandIndex(body));
        body.PossessedBy = null;
        body.Conditions = body.Conditions.Without(Condition.Incapacitated);
        Say(LocalizedText.Create(l => l.Pick($"  {monster.Name[l]} quitte le corps de {body.Name[l]} ({why[l]}) et réapparaît à côté.",
            $"  {monster.Name[l]} leaves {body.Name[l]}’s body ({why[l]}) and reappears next to them.")));
    }

    /// <summary>Possessions whose body dropped to 0 Hit Points (or whose ghost is out of the fight) end.</summary>
    private void CheckPossessions()
    {
        foreach (var monster in _order.Where(c => c.Possessing is not null).ToList())
        {
            var body = Find(monster.Possessing!);
            if (monster.Dead)
                EndPossession(monster, new("hors de combat", "out of the fight"));
            else if (body.Dead || body.HitPoints == 0)
                EndPossession(monster, new("le corps tombe à 0 point de vie", "the body drops to 0 Hit Points"));
        }
    }

    /// <summary>
    /// The turn of a monster possessing a body: it strikes the member of the party's side where the body's weapons do the
    /// most (as many attacks as the body's Attack action), or leaves the body as a Bonus Action when nobody else stands.
    /// Returns false when it does not possess anyone.
    /// </summary>
    internal bool PossessedTurn(Combatant monster)
    {
        if (monster.Possessing is not { } id)
            return false;
        var body = Find(id);
        monster.Range = (CombatRange)Math.Min((int)CombatRange.Far, BandIndex(body));
        var others = PartySide.Where(o => o != body && !o.IsDown && !Hidden(o) && o.SwallowedBy is null).ToList();
        if (others.Count == 0)
        {
            monster.BonusActionUsed = true;
            EndPossession(monster, new("action Bonus : plus personne à frapper", "Bonus Action: nobody left to strike"));
            return true;
        }
        monster.ActionUsed = true;
        int attacks = Math.Max(1, StatsOf(body).AttacksPerAction);
        for (int i = 0; i < attacks && !IsOver && body.PossessedBy == monster.Id; i++)
        {
            var best = AttacksOf(body)
                .SelectMany(o => others.Where(t => !t.IsDown && o.CanReach(RangeBetween(body, t)))
                    .Select(t => (Option: o, Target: t, Score: ExpectedDamage(monster, o, t, RangeBetween(body, t)))))
                .OrderByDescending(p => p.Score).FirstOrDefault();
            if (best.Option is null)
            {
                Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]}, dans le corps de {body.Name[l]}, ne trouve personne à portée.", $"{monster.Name[l]}, in {body.Name[l]}’s body, finds nobody in reach.")));
                break;
            }
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} fait frapper {body.Name[l]} :", $"{monster.Name[l]} makes {body.Name[l]} strike:")));
            ResolveAttack(monster, best.Option, best.Target, AttackKind.Normal);
            CheckOutcome();
        }
        return true;
    }
}
