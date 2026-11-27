using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Cleric and Druid features of levels 11 to 15 in fights: Improved Blessed Strikes' Temporary Hit Points on a damaging
/// cantrip (its Divine Strike die upgrade is in <c>FightClericDruid6To10.cs</c>'s <c>ExtraStrikeDamage</c>, Divine Spark's
/// extra d8 at Cleric level 13 was already dynamic).
/// </summary>
public sealed partial class Fight
{
    // ───────────── Improved Blessed Strikes (Potent Spellcasting option) ─────────────

    /// <summary>
    /// Improved Blessed Strikes (Cleric level 14), Potent Spellcasting option: after a Cleric cantrip deals damage, the game's
    /// simplification gives the caster Temporary Hit Points equal to twice their Wisdom modifier (the SRD lets it go to another
    /// creature within 60 feet instead; the engine always keeps them, like Blessed Healer's own healing).
    /// </summary>
    private void ImprovedPotentSpellcastingTempHp(Combatant pc, CastPlan plan, Combatant? target, int targetHpBefore)
    {
        var stats = Stats();
        var spell = plan.Spell.Spell;
        if (stats.ImprovedBlessedStrikesSource is not { } source || !spell.IsCantrip
            || !stats.PotentSpellcastingLists.Any(spell.Lists.Contains) || target is null || (!target.Dead && target.HitPoints >= targetHpBefore))
            return;
        int amount = Math.Max(0, 2 * stats.AbilityModifier(Ability.Wisdom));
        if (amount <= 0)
            return;
        pc.TemporaryHitPoints = Math.Max(pc.TemporaryHitPoints, amount);
        Say(LocalizedText.Create(l => l.Pick($"  {source[l]} : {pc.Name[l]} reçoit {amount} points de vie temporaires.",
            $"  {source[l]}: {pc.Name[l]} gains {amount} Temporary Hit Points.")));
    }
}
