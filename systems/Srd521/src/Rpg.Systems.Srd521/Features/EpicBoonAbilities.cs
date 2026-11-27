using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Epic Boon (level 19) activated abilities: Boon of the Night Spirit's Merge with Shadows (still written in Fight, like
/// Rage or Steady Aim: no limited use, a Bonus Action only) and Boon of Spell Recall's Free Casting (the game's rule: once
/// per Long Rest, regains the highest expended spell slot of level 1 to 4 instead of the SRD's 1d4 roll on every cast with
/// such a slot). The other Epic Boon feats are told (Boon of Combat Prowess, Boon of Irresistible Offense) or read straight
/// from <c>CharacterStats.Feats</c> without a command (<c>Combat/FightEpicBoons.cs</c>, <c>Combat/FightLight.cs</c>).
/// </summary>
internal static class EpicBoonAbilities
{
    public const string SpellRecall = "spell-recall";

    public static IReadOnlyList<AbilityDefinition> All { get; } =
    [
        new()
        {
            Id = "merge-with-shadows",
            Name = new("Fusion avec l’ombre", "Merge with Shadows"),
            Command = "merge with shadows",
            Aliases = ["fusion", "fusionombre", "mergewithshadows", "merge"],
            Scope = AbilityScope.Fight,
            Cost = AbilityCost.BonusAction,
            Owned = stats => stats.Feats.Contains(Fight.BoonOfTheNightSpirit),
            Summary = new("Invisible jusqu’au début de votre prochain tour", "Invisible until the start of your next turn"),
            Label = (_, _) => new("Fusion avec l’ombre", "Merge with Shadows"),
            Hint = (_, _) => new("Action Bonus : Invisible jusqu’au début de votre prochain tour", "Bonus Action: Invisible until the start of your next turn"),
            FightCheck = (fight, _) => fight.CanMergeWithShadows(),
            FightRun = (fight, _) => fight.MergeWithShadows(),
        },
        new()
        {
            Id = SpellRecall,
            Name = new("Rappel des sorts", "Spell Recall"),
            Command = "spell recall",
            Aliases = ["rappel", "rappeldessorts", "spellrecall", "recall"],
            Scope = AbilityScope.Both,
            Cost = AbilityCost.None,
            Feature = stats => stats.SpellRecall,
            NoUseLeft = new("Rappel des sorts déjà utilisé (Repos long nécessaire).", "Spell Recall already used (Long Rest needed)."),
            Summary = new("Regagne le dernier emplacement de sort dépensé, du niveau 1 à 4", "Regains the last spell slot expended, of level 1 to 4"),
            Label = (_, _) => new("Rappel des sorts", "Spell Recall"),
            Hint = (_, _) => new("aucun coût : regagne le dernier emplacement de sort dépensé, du niveau 1 à 4", "no cost: regains the last spell slot expended, of level 1 to 4"),
            Check = (context, _, _) => MagicItems.RegainSlot(context.Stats, 4).Level is null
                ? new LocalizedText("Aucun emplacement de sort dépensé de niveau 1 à 4.", "No level 1-4 spell slot expended.") : null,
            Run = (context, _, feature) =>
            {
                var (regained, level) = MagicItems.RegainSlot(context.Stats, 4);
                context.Sheet = regained.WithExpendedUse(feature.Id);
                context.Say(LocalizedText.Create(l => $"{context.ActorName[l]} — {feature.Name[l]}"
                    + l.Pick($" : emplacement du niveau {level} regagné.", $": level {level} spell slot regained.")));
            },
        },
    ];
}
