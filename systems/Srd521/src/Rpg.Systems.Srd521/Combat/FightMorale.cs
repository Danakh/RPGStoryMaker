using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Morale of the enemies (the game's rule: the SRD sets none). A creature that is Bloodied while its side has lost at least
/// half of its number (or is left alone after losing two) makes one Wisdom saving throw, DC <see cref="MoraleDc"/>, at the start
/// of its turn; on a failure it gives up the fight and flees: it gets away from the party (Disengaging when it can, else
/// provoking Opportunity Attacks, with the Dash action) and leaves the fight as soon as it is far (<see cref="Combatant.Fled"/>: out of the
/// fight, alive). Undead, Constructs and creatures of Intelligence 1 never break.
/// </summary>
public sealed partial class Fight
{
    /// <summary>DC of the morale saving throw.</summary>
    public const int MoraleDc = 10;

    /// <summary>Whether <paramref name="enemy"/> can lose heart at all.</summary>
    public static bool HasMorale(Combatant enemy) =>
        enemy.IsEnemy && enemy.Monster is { } m && m.Abilities.Intelligence > 1 && !m.IsOfType("Undead") && !m.IsOfType("Construct");

    /// <summary>Whether the situation tests <paramref name="enemy"/>'s morale now (once per fight).</summary>
    private bool MoraleTested(Combatant enemy)
    {
        if (enemy.MoraleChecked || enemy.Fleeing || enemy.Dead || enemy.Incapacitated || !HasMorale(enemy) || !enemy.Bloodied)
            return false;
        int fallen = Enemies.Count(e => e.Dead);
        bool halfLost = fallen * 2 >= Enemies.Count && fallen > 0;
        bool alone = fallen >= 2 && Enemies.All(e => e == enemy || e.Dead);
        return halfLost || alone;
    }

    /// <summary>
    /// At the start of an enemy's turn: its morale is tested when the situation calls for it; on a failure it flees from now
    /// on. Returns whether it flees (its turn is then <see cref="Rout"/>).
    /// </summary>
    private bool CheckMorale(Combatant enemy)
    {
        if (enemy.Fleeing && enemy.TurnedUntilRound == 0 && enemy.Routed)
            return true;
        if (!MoraleTested(enemy))
            return false;
        enemy.MoraleChecked = true;
        var save = RollSave(enemy, Ability.Wisdom, MoraleDc, null);
        var text = D20TestText.Describe(save, LocalizedText.Create(l => l.Pick($"{enemy.Name[l]}, moral (Sagesse)", $"{enemy.Name[l]}, morale (Wisdom)")));
        if (save.Success == true)
        {
            Say(LocalizedText.Create(l => text[l] + l.Pick(" : tient bon.", ": holds firm.")));
            return false;
        }
        enemy.Fleeing = true;
        enemy.Routed = true;
        Say(LocalizedText.Create(l => text[l] + l.Pick(" : perd courage et cherche à fuir.", ": loses heart and tries to flee.")),
            LocalizedText.Create(l => l.Pick($"{enemy.Name[l]} perd courage et cherche à fuir.", $"{enemy.Name[l]} loses heart and tries to flee.")));
        return true;
    }

    /// <summary>
    /// The turn of an enemy whose morale broke (the current combatant): it gets away — Disengaging as a Bonus Action when it
    /// can, then with the Dash action as far as its movement goes — and leaves the fight once far from the party.
    /// </summary>
    private void Rout(Combatant enemy)
    {
        if (!enemy.BonusActionUsed && CanDisengageAsBonus(enemy) && Opponents(enemy).Any(o => InMelee(o, enemy)))
            Disengage(bonusAction: true);
        if (Grid is not null)
        {
            RoutOnMap(enemy);
            return;
        }
        if (Distance(Player, enemy) < Far)
        {
            bool dashed = false;
            // A reaction on the way (an Opportunity Attack that Stuns…) may leave it Incapacitated: it stops there.
            while (!IsOver && !enemy.IsDown && !enemy.Incapacitated && Distance(Player, enemy) < Far && Speed(enemy) > 0)
            {
                if (Field.Away(enemy, [Player]) is { } step && enemy.MovementLeft >= step.Cost)
                {
                    Retreat();
                    continue;
                }
                if (dashed || enemy.ActionUsed)
                    break;
                Dash();
                dashed = true;
            }
        }
        // Far from the party, it gets away — from someone gone after it too.
        if (IsOver || enemy.IsDown || Distance(Player, enemy) < Far)
            return;
        LeaveRouted(enemy);
    }

    /// <summary>A routed enemy leaves the fight, struck by those still in melee with it.</summary>
    private void LeaveRouted(Combatant enemy)
    {
        LeaveReach(enemy);
        if (IsOver || enemy.Incapacitated)
            return;
        enemy.Dead = true;
        enemy.Fled = true;
        enemy.Fleeing = false;
        ReleaseHolds(enemy);
        Say(LocalizedText.Create(l => l.Pick($"{enemy.Name[l]} s’enfuit et quitte le combat.", $"{enemy.Name[l]} flees and leaves the fight.")),
            LocalizedText.Create(l => l.Pick($"{enemy.Name[l]} s’enfuit et disparaît.", $"{enemy.Name[l]} flees and is gone.")));
        CheckOutcome();
    }

    /// <summary>A creature leaving the fight lets go of whoever it grapples.</summary>
    private void ReleaseHolds(Combatant c)
    {
        foreach (var other in _order.Where(o => o.GrappledBy == c.Id).ToList())
            EndGrapple(other, new("l’agrippeur s’en va", "the grappler leaves"));
    }
}
