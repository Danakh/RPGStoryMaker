using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Features;

/// <summary>Abilities of the Cleric and the Druid at levels 6 to 10: Divine Intervention.</summary>
internal static class ClericDruidAbilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "divine-intervention",
            Name = T("Intervention divine", "Divine Intervention"),
            Scope = AbilityScope.Fight,
            Command = "intervention",
            Aliases = ["intervention", "interventiondivine", "divineintervention"],
            TargetsAlly = false,
            TargetsEnemy = true,
            Feature = stats => stats.DivineIntervention,
            NoUseLeft = T("Intervention divine déjà utilisée (Repos long nécessaire).", "Divine Intervention already used (Long Rest needed)."),
            Summary = T("Action Magie : lance sans emplacement un sort de Clerc du niveau 5 ou moins (une fois par Repos long)", "Magic action: casts a level 5 or lower Cleric spell without a slot (once per Long Rest)"),
            // The spell is the option: "intervention <spell>" ("intervention divine <spell>"); at an enemy with no spell, the most damaging one.
            ParseOption = words => words.Where(w => RulesText.Normalize(w) is not ("divine" or "divin")).ToArray() is { Length: > 0 } rest ? string.Join(' ', rest) : null,
            Options = fight => [.. fight.InterventionSpells().Where(s => s.Level >= 4 && fight.CanDivineIntervention(s.Id, null) is null).Select(s => s.Id)],
            Label = (fight, spell) => spell is null || fight.InterventionSpells().FirstOrDefault(s => s.Id == spell) is not { } def
                ? T("Intervention divine", "Divine Intervention")
                : LocalizedText.Create(l => l.Pick($"Intervention divine : {def.Name[l]}", $"Divine Intervention: {def.Name[l]}")),
            Hint = (_, _) => T("Action Magie : sort de Clerc sans emplacement, une fois par Repos long", "Magic action: Cleric spell with no slot, once per Long Rest"),
            EnemyHint = _ => T("Action Magie : le sort de Clerc le plus dévastateur sur cet adversaire, sans emplacement", "Magic action: the most damaging Cleric spell at this enemy, with no slot"),
            Check = (context, use, _) => context.Fight is { } fight ? fight.CanDivineIntervention(use.Option, use.EnemyId) : T("Intervention divine : en combat seulement.", "Divine Intervention: in a fight only."),
            Run = (context, use, _) => context.Fight!.DivineIntervention(use.Option, use.EnemyId),
            TacticPhase = AbilityTacticPhase.Magic,
            TacticRank = 1,
            Tactic = (fight, pc) => fight.InterventionTactic(pc),
        },
    ];
}
