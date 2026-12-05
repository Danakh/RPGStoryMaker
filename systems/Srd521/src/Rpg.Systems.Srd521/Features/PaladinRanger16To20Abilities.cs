using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>Abilities of the Paladin at levels 16 to 20: Holy Nimbus (Oath of Devotion level 20).</summary>
internal static class PaladinRanger16To20Abilities
{
    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "holy-nimbus",
            Name = new("Nimbe sacré", "Holy Nimbus"),
            Scope = AbilityScope.Fight,
            Command = "nimbe",
            Aliases = ["nimbe", "nimbesacre", "holynimbus", "nimbus"],
            Feature = stats => stats.HolyNimbus,
            NoUseLeft = new("Plus d’utilisation de Nimbe sacré (Repos long nécessaire).", "No Holy Nimbus use left (Long Rest needed)."),
            Cost = AbilityCost.BonusAction,
            Summary = new("Action Bonus (une fois par Repos long) : les ennemis débutant leur tour dans l’Aura de protection subissent des dégâts radiants (Cha + maîtrise) pendant 10 minutes",
                "Bonus Action (once per Long Rest): enemies starting their turn in the Aura of Protection take Radiant damage (Cha + Proficiency Bonus) for 10 minutes"),
            Label = (fight, _) => new LocalizedText("Nimbe sacré", "Holy Nimbus"),
            Hint = (_, _) => new("Action Bonus : Aura de protection → dégâts radiants aux ennemis qui y débutent leur tour", "Bonus Action: Aura of Protection → Radiant damage to enemies starting their turn there"),
            Check = (context, _, _) => context.Turn!.Actor.HolyNimbusActive ? new LocalizedText("Nimbe sacré est déjà actif.", "Holy Nimbus is already active.") : null,
            // While active, Fight.HolyNimbusDamage strikes an enemy starting its turn in the aura. Not modeled: Advantage on a
            // save forced by a Fiend or Undead (the engine does not track who forces a save), the aura counting as sunlight,
            // and restoring the use with a level 5 spell slot.
            Run = (context, _, feature) =>
            {
                context.Sheet = context.Sheet.WithExpendedUse(feature!.Id);
                context.Turn!.Actor.HolyNimbusActive = true;
                context.Say(LocalizedText.Create(l => l.Pick(
                    $"{context.ActorName[l]} — {feature.Name[l]} : les ennemis débutant leur tour dans son Aura de protection subissent des dégâts radiants (10 minutes, ou jusqu’à ce qu’il y mette fin).",
                    $"{context.ActorName[l]} — {feature.Name[l]}: enemies starting their turn in their Aura of Protection take Radiant damage (10 minutes, or until they end it).")));
            },
            TacticPhase = AbilityTacticPhase.Buff,
            TacticRank = 7,
            Tactic = (fight, pc) => fight.HolyNimbusWorthwhile(pc) && !pc.BonusActionUsed ? new AbilityUse() : null,
        },
    ];
}
