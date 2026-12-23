using Rpg.Localization;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Features;

/// <summary>
/// "When you hit… you can expend charges" (Staves of Striking, of Withering, of Thunder and Lightning): like a smite, what the
/// weapon in hand will spend is readied before the attack and goes with the next hit of the turn; nothing is spent on a miss.
/// </summary>
public static class WeaponChargeAbility
{
    public const string Id = "weapon-charges";

    public static AbilityDefinition Definition { get; } = new()
    {
        Id = Id,
        Name = new("Charges de l’arme", "Weapon Charges"),
        Scope = AbilityScope.Fight,
        Command = "charge",
        Aliases = ["charge", "charges"],
        Owned = stats => stats.Sheet.Inventory.Any(e => e.Equipped) && Fight.ReadiedHits(stats.Sheet).Count > 0,
        Summary = new("Au prochain coup au corps à corps qui touche ce tour, l’arme magique dépense ses charges", "On the next melee hit this turn, the magic weapon spends its charges"),
        Options = fight => [.. Fight.ReadiedHits(fight.Stats().Sheet).Select(OptionOf)],
        ParseOption = words => words.Select(RulesText.Normalize).ToList() is { Count: > 0 } said
            ? said.Contains("deux") || said.Contains("both") || said.Any(w => w is "foudre" or "lightning") && said.Any(w => w is "tonnerre" or "thunder") ? "both"
                : said.Contains("foudre") ? "lightning"
                : said.Contains("tonnerre") ? "thunder"
                : said[0]
            : null,
        Label = (fight, option) => Find(fight.Stats().Sheet, option) is { } hit ? Fight.HitOptionName(hit) : new("Charges de l’arme", "Weapon Charges"),
        Hint = (fight, option) => Find(fight.Stats().Sheet, option) is { } hit ? Fight.HitOptionHint(hit) : LocalizedText.Empty,
        Check = (context, use, _) =>
            Find(context.Sheet, use.Option) is not { } hit
                ? LocalizedText.Create(l => l.Pick("L’arme en main n’a pas cela à dépenser. Possible : ", "The weapon in hand doesn’t have that to spend. Possible: ")
                    + string.Join(", ", Fight.ReadiedHits(context.Sheet).Select(h => Fight.HitOptionName(h)[l])) + ".")
            : context.Turn!.Actor.ReadiedHit == hit ? new("C’est déjà prêt.", "It is already readied.")
            : hit.EndsWith(":both", StringComparison.Ordinal) && context.Turn.Actor.BonusActionUsed ? new("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.")
            : null,
        Run = (context, use, _) =>
        {
            var hit = Find(context.Sheet, use.Option)!;
            context.Turn!.Actor.ReadiedHit = hit;
            context.Say(LocalizedText.Create(l => l.Pick($"{context.ActorName[l]} — {Fight.HitOptionName(hit)[l]}, au prochain coup au corps à corps qui touche ce tour.",
                $"{context.ActorName[l]} — {Fight.HitOptionName(hit)[l]}, on the next melee hit this turn.")));
        },
        TacticPhase = AbilityTacticPhase.Opening,
        // As much as the staff can give, on a foe in melee that an ordinary hit would not fell.
        Tactic = (fight, pc) => pc.ReadiedHit is null && fight.Enemies.Any(e => !e.Dead && fight.InMelee(pc, e) && e.HitPoints > 10)
            && Fight.ReadiedHits(fight.Stats().Sheet).LastOrDefault(h => !h.EndsWith(":both", StringComparison.Ordinal)) is { } hit ? new AbilityUse(Option: OptionOf(hit)) : null,
    };

    /// <summary>"staff-of-striking:2" → "2".</summary>
    private static string OptionOf(string readied) => readied[(readied.IndexOf(':', StringComparison.Ordinal) + 1)..];

    /// <summary>What <paramref name="option"/> readies with the weapons in hand; the first possibility when none is named.</summary>
    private static string? Find(Characters.CharacterSheet sheet, string? option) =>
        Fight.ReadiedHits(sheet).FirstOrDefault(h => string.IsNullOrEmpty(option) || OptionOf(h) == option);
}
