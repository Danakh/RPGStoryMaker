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

    /// <summary>Null when the current Paladin can use Holy Nimbus now (Bonus Action, not already active).</summary>
    public LocalizedText? CanHolyNimbus() => Try(() => PrepareHolyNimbus());

    private LimitedUse PrepareHolyNimbus()
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer || Stats().HolyNimbus is not { } feature)
            throw new LocalizedException("Aptitude Nimbe sacré absente.", "No Holy Nimbus feature.");
        if (Stats().RemainingUses(feature) == 0)
            throw new LocalizedException("Plus d’utilisation de Nimbe sacré (Repos long nécessaire).", "No Holy Nimbus use left (Long Rest needed).");
        if (pc.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        if (pc.HolyNimbusActive)
            throw new LocalizedException("Nimbe sacré est déjà actif.", "Holy Nimbus is already active.");
        return feature;
    }

    /// <summary>
    /// Holy Nimbus (Oath of Devotion level 20, Bonus Action): while active, an enemy starting its turn in the Aura of
    /// Protection takes Radiant damage equal to the Paladin's Charisma modifier plus their Proficiency Bonus
    /// (<see cref="HolyNimbusDamage"/>). Not modeled: Advantage on a saving throw forced by a Fiend or Undead (the engine
    /// does not track who forces a save) and the aura counting as sunlight; restoring the use by expending a level 5 spell
    /// slot is not modeled either (no existing mechanism spends a slot to regain a non-spell limited use).
    /// </summary>
    public void HolyNimbus()
    {
        var feature = PrepareHolyNimbus();
        var pc = Current;
        pc.BonusActionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        pc.HolyNimbusActive = true;
        Say(LocalizedText.Create(l => l.Pick(
            $"{pc.Name[l]} — {feature.Name[l]} : les ennemis débutant leur tour dans son Aura de protection subissent des dégâts radiants (10 minutes, ou jusqu’à ce qu’il y mette fin).",
            $"{pc.Name[l]} — {feature.Name[l]}: enemies starting their turn in their Aura of Protection take Radiant damage (10 minutes, or until they end it).")));
    }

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
