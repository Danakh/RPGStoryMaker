using Rpg.Localization;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Paladin auras outside fights (the game's rule: the whole party travels together, so every member is in the aura of a Paladin
/// of the party who is conscious and not Incapacitated).
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    private IEnumerable<Srd521PlayerCharacter> AuraBearers() =>
        PartyMembers.Where(m => !m.Sheet.Dead && m.Sheet.CurrentHitPoints > 0 && !m.Sheet.Conditions.Has(Condition.Incapacitated)
            && !m.Sheet.Conditions.Has(Condition.Unconscious) && m.Stats().AuraOfProtectionSource is not null);

    /// <summary>Aura of Protection: the best bonus of the party's Paladins on a saving throw.</summary>
    private void AddOutOfFightAura(D20TestSetup setup, D20TestSpec spec)
    {
        if (spec.Kind != D20TestKind.SavingThrow)
            return;
        var best = AuraBearers().Select(m => m.Stats()).OrderByDescending(s => s.AuraOfProtectionBonus).FirstOrDefault();
        if (best is not null)
            setup.AddModifier(best.AuraOfProtectionSource!, best.AuraOfProtectionBonus);
    }

    /// <summary>The name of the aura that gives the whole party Immunity to <paramref name="condition"/>, or null.</summary>
    private LocalizedText? AuraImmunityName(Condition condition) =>
        AuraBearers().Select(m => m.Stats().AuraImmunities.GetValueOrDefault(condition)).FirstOrDefault(n => n is not null);
}
