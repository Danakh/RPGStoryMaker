using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Paladin and Ranger features of levels 16 to 20 in fights: Aura Expansion and Holy Nimbus (Oath of Devotion) for the
/// Paladin; Precise Hunter, Feral Senses (<c>Combat/FightLight.cs</c>) and Foe Slayer for the Ranger. Aura Expansion itself is
/// read by the existing aura mechanism (<see cref="FightPaladinRanger6To10.InAuraOf"/>), not a separate rule.
/// </summary>
public sealed partial class Fight
{
    // ───────────── Foe Slayer ─────────────

    /// <summary>Hunter's Mark's extra damage die: a d10 instead of a d6 after Foe Slayer (Ranger level 20); Hex is unaffected.</summary>
    private string MarkDamageDie(Combatant pc, string spellId) =>
        spellId == "hunters-mark" && pc.IsPlayer && Stats().FoeSlayerSource is not null ? "1d10" : "1d6";

    // ───────────── Holy Nimbus ─────────────

    private static readonly LocalizedText HolyNimbusName = new("Nimbe sacré", "Holy Nimbus");

    /// <summary>Holy Nimbus (Oath of Devotion level 20, Bonus Action): Radiant damage to enemies starting their turn in the aura (<see cref="Features.ActivatedAbilities"/>).</summary>
    public LocalizedText? CanHolyNimbus() => CanUseAbility("holy-nimbus");

    public void HolyNimbus() => UseAbility("holy-nimbus");

    /// <summary>The automatic turn activates Holy Nimbus as soon as it can, for the ongoing damage.</summary>
    internal bool HolyNimbusWorthwhile(Combatant pc) => CanHolyNimbus() is null;

    /// <summary>Holy Nimbus's Radiant damage: an enemy starting its turn in an active Paladin's Aura of Protection.</summary>
    private void HolyNimbusDamage(Combatant c)
    {
        if (!c.IsEnemy || c.Dead)
            return;
        var paladin = PartySide.FirstOrDefault(p => p.IsPlayer && p.HolyNimbusActive && !p.Incapacitated && InAuraOf(p, c));
        if (paladin is null)
            return;
        int amount = Math.Max(0, StatsOf(paladin).AbilityModifier(Ability.Charisma) + StatsOf(paladin).ProficiencyBonus);
        if (amount <= 0)
            return;
        Damage(paladin, MonsterActionSource("holy-nimbus", HolyNimbusName, DamageType.Radiant, null), c, amount, DamageType.Radiant, critical: false,
            LocalizedText.Create(l => $"{HolyNimbusName[l]} {amount}"));
    }
}
