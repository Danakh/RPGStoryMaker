using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Paladin and Ranger features of levels 11 to 15 in fights: Radiant Strikes, Smite of Protection (Oath of Devotion) and
/// Restoring Touch for the Paladin; Superior Hunter's Prey, Relentless Hunter (see <c>FightSpells.ConcentrationCheck</c>),
/// Nature's Veil and Superior Hunter's Defense for the Ranger.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Radiant Strikes ─────────────

    /// <summary>Radiant Strikes (Paladin level 11): a Melee weapon or Unarmed Strike hit deals 1d8 more Radiant damage.</summary>
    private void RadiantStrikes(Combatant pc, AttackOption option, Combatant target, bool critical)
    {
        if (target.Dead || !option.Melee || Stats().RadiantStrikesSource is not { } source)
            return;
        var (value, text) = RollDamage(DiceExpression.Parse("1d8"), critical, greatWeapon: false);
        Damage(pc, option, target, value, DamageType.Radiant, critical, LocalizedText.Create(l => $"{source[l]} {text}"));
    }

    // ───────────── Smite of Protection ─────────────

    private static readonly LocalizedText SmiteOfProtectionCoverName = new("Châtiment de protection (Abri partiel)", "Smite of Protection (Half Cover)");

    /// <summary>Casting Divine Smite gives the party Half Cover in the Aura of Protection until the start of this Paladin's next turn.</summary>
    internal void TriggerSmiteOfProtection(Combatant pc)
    {
        if (Stats().SmiteOfProtectionSource is not { } source)
            return;
        pc.SmiteOfProtectionActive = true;
        Say(LocalizedText.Create(l => l.Pick(
            $"  {source[l]} : {pc.Name[l]} et ses alliés dans son Aura de protection ont l’Abri partiel jusqu’au début de son tour suivant.",
            $"  {source[l]}: {pc.Name[l]} and their allies in their Aura of Protection have Half Cover until the start of their next turn.")));
    }

    /// <summary>Whether <paramref name="target"/> benefits from a Paladin's active Smite of Protection in their Aura of Protection.</summary>
    private bool SmiteOfProtectionCovers(Combatant target) =>
        target.OnPartySide && AuraBearers(target).Any(p => p.SmiteOfProtectionActive);

    // ───────────── Superior Hunter's Prey ─────────────

    /// <summary>Superior Hunter's Prey (Hunter level 11): once per turn, Hunter's Mark's (or Hex's) extra damage also hits a second creature near the marked one.</summary>
    private void SuperiorHuntersPrey(Combatant pc, Combatant target, bool critical)
    {
        if (!pc.IsPlayer || pc.SuperiorPreyTurn == _turnCounter || Stats().SuperiorHuntersPreySource is null)
            return;
        foreach (var (id, type) in MarkSpells)
        {
            if (target.Dead || !IsMarkedBy(target, id) || !HasEffect(id) || !_catalog.Spells.TryGetValue(id, out var mark))
                continue;
            // The game's rule: another enemy standing together with the marked one (an approximation of "within 30 feet of it").
            var other = Enemies.FirstOrDefault(e => e != target && !e.Dead && Together(e, target));
            if (other is null)
                continue;
            pc.SuperiorPreyTurn = _turnCounter;
            var (value, text) = RollDamage(DiceExpression.Parse(MarkDamageDie(pc, id)), critical, greatWeapon: false);
            Damage(pc, SpellSource(mark, type), other, value, type, critical, LocalizedText.Create(l => $"{mark.Name[l]} {text}"));
            return;
        }
    }

    // ───────────── Nature's Veil ─────────────

    /// <summary>Nature's Veil (Ranger level 14, Bonus Action): Invisible until the end of the Ranger's next turn (<see cref="Features.ActivatedAbilities"/>).</summary>
    public LocalizedText? CanNaturesVeil() => CanUseAbility("natures-veil");

    public void NaturesVeil() => UseAbility("natures-veil");

    /// <summary>The automatic turn uses Nature's Veil before attacking, for the free Advantage.</summary>
    internal bool NaturesVeilWorthwhile(Combatant pc) => CanNaturesVeil() is null;

    /// <summary>Nature's Veil: the Invisible condition it gave ends at the end of the Ranger's next turn.</summary>
    private void EndNaturesVeilIfDue(Combatant c)
    {
        if (c.NaturesVeilUntilRound == 0 || Round <= c.NaturesVeilUntilRound)
            return;
        c.NaturesVeilUntilRound = 0;
        c.Conditions = c.Conditions.Without(Condition.Invisible);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} n’est plus Invisible (Voile de la nature prend fin).",
            $"  {c.Name[l]} is no longer Invisible (Nature's Veil ends).")));
    }

    // ───────────── Superior Hunter's Defense ─────────────

    /// <summary>Superior Hunter's Defense (Hunter level 15): a Reaction to taking damage gives Resistance to that damage type until the end of the turn.</summary>
    private void TriggerSuperiorHuntersDefense(Combatant target, DamageType type, int amount)
    {
        if (amount <= 0 || !target.IsPlayer || target.ReactionUsed || target.Incapacitated || StatsOf(target).SuperiorHuntersDefenseSource is not { } source
            || !Reacts(target, ReactionSettings.HuntersDefense, amount))
            return;
        target.ReactionUsed = true;
        target.SuperiorDefenseTurn = _turnCounter;
        target.SuperiorDefenseType = type;
        Say(LocalizedText.Create(l => l.Pick(
            $"  {target.Name[l]} — {source[l]} (réaction) : Résistance aux dégâts {RulesText.Name(type)[l].ToLowerInvariant()} jusqu’à la fin du tour.",
            $"  {target.Name[l]} — {source[l]} (Reaction): Resistance to {RulesText.Name(type)[l]} damage until the end of the turn.")));
    }
}
