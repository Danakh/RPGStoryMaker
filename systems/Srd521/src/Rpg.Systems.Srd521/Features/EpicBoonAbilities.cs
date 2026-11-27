using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Epic Boon (level 19) activated ability: Boon of the Night Spirit's Merge with Shadows (still written in Fight, like
/// Rage or Steady Aim: no limited use, a Bonus Action only). The other Epic Boon feats are told (Boon of Combat Prowess,
/// Boon of Irresistible Offense), read straight from <c>CharacterStats.Feats</c> without a command
/// (<c>Combat/FightEpicBoons.cs</c>, <c>Combat/FightLight.cs</c>), or need no command at all: Boon of Fate is automatic
/// (<c>Combat/FightEpicBoons.cs</c>'s <c>BoostFate</c>) and Boon of Spell Recall's 1d4 is rolled by
/// <c>Magic/Spellcasting.Cast</c> whenever a level 1-4 slot is spent.
/// </summary>
internal static class EpicBoonAbilities
{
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
    ];
}
