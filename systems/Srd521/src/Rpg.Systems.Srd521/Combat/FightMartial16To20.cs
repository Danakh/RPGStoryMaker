using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Martial features of levels 16 to 20 in fights: the Barbarian's Indomitable Might (added to <c>CharacterStats.BuildTest</c>
/// and <c>D20TestResolver</c>, next to Reliable Talent, which it mirrors on the total instead of the natural die) and
/// Improved Brutal Strike, greater (two effects at once, <c>FightMartial.cs</c>'s <c>TakeBrutalStrike</c>); the Champion's
/// Survivor (Defy Death added to <see cref="Fight.DeathSave"/>, Heroic Rally below); the Warrior of the Open Hand's
/// Quivering Palm (its hit trigger added to <c>FightMonk.cs</c>'s <c>MonkOnHit</c>, its ending below) and the Monk's
/// Superior Defense (resistance read by <c>Fight.PlayerResists</c>); the Thief's Reflexes (the player's extra round 1 turn,
/// inserted into and removed from <c>Fight.cs</c>'s <c>_order</c>, next to the ally and lycanthrope insertions it mirrors)
/// and Elusive (no Advantage against the character, added to <c>Fight.cs</c>'s <c>BuildAttackCore</c>); the Rogue's Stroke
/// of Luck (a missed attack roll becomes a hit next to <see cref="Fight.PeerlessAim"/>, a failed save is forced to succeed
/// next to <c>Fight.LegendaryResistance</c>). Indomitable Might and the ability score increases (Primal Champion, Body and
/// Mind) need no activated ability; Three Extra Attacks and Stroke of Luck (not Rogue checks) are plain data.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Champion: Survivor ─────────────

    /// <summary>Heroic Rally (Champion level 18): at the start of a Bloodied turn with at least 1 Hit Point, heal 5 plus the Constitution modifier.</summary>
    private void HeroicRally(Combatant c)
    {
        if (!c.IsPlayer || c.IsDown || !c.Bloodied || StatsOf(c).SurvivorSource is not { } survivor)
            return;
        int amount = 5 + StatsOf(c).AbilityModifier(Ability.Constitution);
        int before = c.HitPoints;
        Heal(c, amount);
        if (c.HitPoints > before)
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {survivor[l]}, Résilience héroïque : {c.HitPoints - before} point(s) de vie récupéré(s).",
                $"{c.Name[l]} — {survivor[l]}, Heroic Rally: {c.HitPoints - before} Hit Point(s) regained.")));
    }

    // ───────────── Warrior of the Open Hand: Quivering Palm ─────────────

    /// <summary>Quivering Palm (Warrior of the Open Hand level 17): 4 Focus Points will be spent on the next Unarmed Strike hit (<see cref="Features.ActivatedAbilities"/>).</summary>
    public LocalizedText? CanQuiveringPalm() => CanUseAbility("quivering-palm");

    public void QuiveringPalm() => UseAbility("quivering-palm");

    /// <summary>Quivering Palm, ending the vibrations (an action) (<see cref="Features.ActivatedAbilities"/>).</summary>
    public LocalizedText? CanEndQuiveringPalm() => CanUseAbility("end-quivering-palm");

    public void EndQuiveringPalm() => UseAbility("end-quivering-palm");

    // ───────────── Monk: Superior Defense ─────────────

    /// <summary>Superior Defense (Monk level 18): 3 Focus Points for Resistance to all damage but Force (<see cref="Features.ActivatedAbilities"/>).</summary>
    public LocalizedText? CanSuperiorDefense() => CanUseAbility("superior-defense");

    public void SuperiorDefense() => UseAbility("superior-defense");

    // ───────────── Thief: Thief's Reflexes ─────────────

    /// <summary>Inserts the player character's extra round 1 turn (Thief's Reflexes) into <see cref="_order"/> at Initiative minus 10; returns its index.</summary>
    private int InsertThiefsReflexesTurn(LocalizedText source)
    {
        int extra = Player.Initiative - 10;
        int at = _order.FindIndex(c => c != Player && c.Initiative < extra);
        if (at < 0)
            at = _order.Count;
        _order.Insert(at, Player);
        Say(LocalizedText.Create(l => l.Pick($"{Player.Name[l]} — {source[l]} : un second tour ce round, à l’Initiative {extra}.",
            $"{Player.Name[l]} — {source[l]}: a second turn this round, at Initiative {extra}.")));
        return at;
    }

    // ───────────── Rogue: Stroke of Luck ─────────────

    /// <summary>Stroke of Luck, attack rolls: once per Short or Long Rest, a missed attack roll becomes a hit.</summary>
    private bool StrokeOfLuckAttack(Combatant attacker)
    {
        if (StatsOf(attacker).StrokeOfLuck is not { } feature || StatsOf(attacker).RemainingUses(feature) == 0)
            return false;
        attacker.Sheet = attacker.Sheet.WithExpendedUse(feature.Id);
        Say(LocalizedText.Create(l => $"  {attacker.Name[l]}" + l.Pick(" — Coup de chance : le jet d’attaque devient un 20.", " — Stroke of Luck: the attack roll becomes a 20.")));
        return true;
    }

    /// <summary>Stroke of Luck, saving throws: once per Short or Long Rest, a failed save is turned into a success.</summary>
    private D20TestResult StrokeOfLuckSave(Combatant c, D20TestResult result)
    {
        if (!c.IsPlayer || result.Success != false || Stats().StrokeOfLuck is not { } feature || Stats().RemainingUses(feature) == 0)
            return result;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        Say(LocalizedText.Create(l => $"  {c.Name[l]}" + l.Pick(" — Coup de chance : le jet de sauvegarde devient un 20.", " — Stroke of Luck: the saving throw becomes a 20.")));
        return result with { ForcedSuccess = true };
    }
}
