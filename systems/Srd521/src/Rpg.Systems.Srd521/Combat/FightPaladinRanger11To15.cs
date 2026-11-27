using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Paladin and Ranger features of levels 11 to 15 in fights: Radiant Strikes, Smite of Protection (Oath of Devotion) and
/// Restoring Touch for the Paladin.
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

    // ───────────── Restoring Touch ─────────────

    private static readonly Condition[] RestoringTouchConditions =
        [Condition.Blinded, Condition.Charmed, Condition.Deafened, Condition.Frightened, Condition.Paralyzed, Condition.Stunned];

    /// <summary>
    /// Restoring Touch (Paladin level 14): after Lay On Hands heals <paramref name="targetId"/>, removes every removable
    /// condition the Lay On Hands pool can still afford (5 Hit Points each, no extra healing from those points).
    /// </summary>
    internal void RestoringTouch(string targetId)
    {
        if (Stats().RestoringTouchSource is null || Stats().LayOnHands is not { } pool)
            return;
        var target = Find(targetId);
        foreach (var condition in RestoringTouchConditions.Where(target.Conditions.Has))
        {
            if (Stats().RemainingUses(pool) < 5)
                break;
            ActorSheet = ActorSheet.WithExpendedUse(pool.Id, 5);
            target.Conditions = target.Conditions.Without(condition);
            if (condition == Condition.Charmed)
                target.CharmedBy = null;
            Say(LocalizedText.Create(l => l.Pick(
                $"  {pool.Name[l]}, Toucher réparateur : l’état {RulesText.Name(condition)[l]} de {target.Name[l]} est supprimé (5 PV de la réserve).",
                $"  {pool.Name[l]}, Restoring Touch: {target.Name[l]}’s {RulesText.Name(condition)[l]} condition is removed (5 HP of the pool).")));
        }
    }
}
