using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Abilities of the Cleric and the Druid at levels 16 to 20: Nature Magician (Archdruid, level 20, no other target; a strategic trade-off left to the player, so the automatic turn does not use it).
/// </summary>
internal static class ClericDruid16To20Abilities
{
    private static LocalizedText T(string french, string english) => new(french, english);

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "nature-magician",
            Name = T("Mage de dame Nature", "Nature Magician"),
            Scope = AbilityScope.Fight,
            Command = "mage nature",
            Aliases = ["magedamenature", "magenature", "naturemagician"],
            Summary = T("Pas d’action : convertit des utilisations de Forme sauvage en un emplacement de sort (2 niveaux par utilisation), une fois par Repos long",
                "No action: converts Wild Shape uses into one spell slot (2 spell levels per use), once per Long Rest"),
            ParseOption = words => words.FirstOrDefault(),
            Options = fight => [.. Enumerable.Range(1, fight.RemainingWildShapes).Select(n => n.ToString()).Where(n => fight.CanNatureMagician(n) is null)],
            Label = (_, option) => option is null ? T("Mage de dame Nature", "Nature Magician")
                : LocalizedText.Create(l => l.Pick($"Mage de dame Nature ({option} → emplacement niveau {int.Parse(option) * 2})", $"Nature Magician ({option} → level {int.Parse(option) * 2} slot)")),
            Hint = (_, _) => T("Pas d’action : convertit des utilisations de Forme sauvage en un emplacement de sort, une fois par Repos long",
                "No action: converts Wild Shape uses into one spell slot, once per Long Rest"),
            Feature = stats => stats.NatureMagician,
            NoUseLeft = T("Mage de dame Nature déjà utilisé (Repos long nécessaire).", "Nature Magician already used (Long Rest needed)."),
            Check = (context, use, _) => !int.TryParse(use.Option, out int uses) || uses < 1
                    ? T("Choisissez un nombre d’utilisations de Forme sauvage à convertir.", "Choose a number of Wild Shape uses to convert.")
                : context.Stats.WildShape is not { } wildShape || context.Stats.RemainingUses(wildShape) < uses
                    ? T("Pas assez d’utilisations de Forme sauvage (aucune dépensée dans ce calcul).", "Not enough Wild Shape uses left.")
                : uses * 2 > context.Stats.SpellSlots.Count
                    ? LocalizedText.Create(l => l.Pick($"Un emplacement du niveau {uses * 2} n’existe pas.", $"A level {uses * 2} spell slot does not exist."))
                : null,
            // Converts that many uses of Wild Shape into one spell slot of twice that many levels (two uses → a level 4 slot).
            Run = (context, use, feature) =>
            {
                int uses = int.Parse(use.Option!, System.Globalization.CultureInfo.InvariantCulture);
                int level = uses * 2;
                context.Sheet = context.Sheet.WithExpendedUse(context.Stats.WildShape!.Id, uses)
                    .WithExpendedUse(Characters.CharacterStats.SpellSlotId(level), -1).WithExpendedUse(feature!.Id);
                context.Say(LocalizedText.Create(l => l.Pick(
                    $"{context.ActorName[l]} — {feature.Name[l]} : {uses} utilisation(s) de Forme sauvage → un emplacement de sort du niveau {level}.",
                    $"{context.ActorName[l]} — {feature.Name[l]}: {uses} Wild Shape use(s) → one level {level} spell slot.")));
            },
        },
    ];
}
