using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// Epic Boon (level 19) activated ability: Boon of the Night Spirit's Merge with Shadows (no limited use, a Bonus Action
/// only). The other Epic Boon feats are told (Boon of Combat Prowess,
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
            Check = (context, _, _) => context.Turn!.Actor.Conditions.Has(Conditions.Condition.Invisible) ? new LocalizedText("Déjà Invisible.", "Already Invisible.") : null,
            // The game's rule: Invisible until the start of the character's next turn, like Dodging; the SRD's Dim Light or
            // Darkness prerequisite and its "ends after an action, a Bonus Action or a Reaction" are not enforced.
            Run = (context, _, _) =>
            {
                var c = context.Turn!.Actor;
                c.NightSpiritHiding = true;
                c.Conditions = c.Conditions.With(Conditions.Condition.Invisible);
                context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — Fusion avec l’ombre : Invisible jusqu’au début de son prochain tour.",
                    $"{context.ActorName[l]} — Merge with Shadows: Invisible until the start of their next turn.")));
            },
        },
    ];
}
