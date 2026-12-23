using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The game's bounds for a scene written during a game (the SRD sets none): a detour, not a new adventure. Each planned
/// fight within the party's Moderate budget; the planned rewards together at most the party's Low budget in XP, 10 GP per
/// level of the highest member, items of the catalog worth at most 25 GP per level each, 3 at most per grant.
/// </summary>
public static class GeneratedScenes
{
    public const int MoneyPerLevelGp = 10;
    public const int ItemValuePerLevelGp = 25;
    public const int MaxItemQuantity = 3;

    public static IReadOnlyList<LocalizedText> Validate(RulesCatalog catalog, AdventureScene scene, IReadOnlyList<int> levels)
    {
        var errors = new List<LocalizedText>();
        if (levels.Count == 0)
            return errors;
        int top = levels.Max();
        foreach (var encounter in scene.Encounters)
        {
            var monsters = encounter.Foes.Where(f => catalog.Monsters.ContainsKey(f.Creature))
                .SelectMany(f => Enumerable.Repeat(catalog.Monsters[f.Creature], f.Npc is null ? f.Count : 1));
            var difficulty = EncounterDifficulty.Evaluate(levels, monsters);
            if (difficulty.TotalExperience > difficulty.Moderate)
                errors.Add(LocalizedText.Create(l => l.Pick(
                    $"combat « {encounter.Label[l]} » trop dangereux pour un détour : {difficulty.TotalExperience} PX d'adversaires, au-delà du budget Modéré du groupe ({difficulty.Moderate} PX)",
                    $"fight \"{encounter.Label[l]}\" too dangerous for a detour: {difficulty.TotalExperience} XP of foes, beyond the party's Moderate budget ({difficulty.Moderate} XP)")));
        }

        var budget = EncounterDifficulty.Evaluate(levels, []);
        var grants = scene.PlannedRewards.SelectMany(r => r.Grants)
            .Where(g => g.ValueKind == System.Text.Json.JsonValueKind.Object && g.TryGetProperty("type", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String)
            .Select(g => new GmAction(g.GetProperty("type").GetString()!, g)).ToList();
        int xp = grants.Where(g => g.Type == Srd521GameRules.AwardXp).Sum(g => g.GetInt("amount") ?? 0);
        if (xp > budget.Low)
            errors.Add(LocalizedText.Create(l => l.Pick($"récompenses : {xp} PX, au-delà du bonus permis pour un détour ({budget.Low} PX)",
                $"rewards: {xp} XP, beyond the bonus allowed for a detour ({budget.Low} XP)")));
        var money = new Money(grants.Where(g => g.Type == Srd521GameRules.GiveMoney).Sum(g => Srd521PlayerCharacter.ParseMoney(g)?.CopperPieces ?? 0));
        var maxMoney = Money.Gp(MoneyPerLevelGp * top);
        if (money.CopperPieces > maxMoney.CopperPieces)
            errors.Add(LocalizedText.Create(l => l.Pick($"récompenses : {money.Format(l)}, au-delà du bonus permis pour un détour ({maxMoney.Format(l)})",
                $"rewards: {money.Format(l)}, beyond the bonus allowed for a detour ({maxMoney.Format(l)})")));
        var maxValue = Money.Gp(ItemValuePerLevelGp * top);
        foreach (var grant in grants.Where(g => g.Type == Srd521GameRules.GiveItem))
        {
            var (name, quantity) = CountedName.Resolve(grant.GetText("item") ?? "", grant.GetInt("quantity") ?? 1, n => Consumables.FindInCatalog(catalog, n) is not null);
            if (quantity > MaxItemQuantity)
                errors.Add(LocalizedText.Create(l => l.Pick($"récompense « {name} » : {MaxItemQuantity} au plus", $"reward \"{name}\": {MaxItemQuantity} at most")));
            if (Consumables.FindInCatalog(catalog, name) is { } item && item.Price.CopperPieces > maxValue.CopperPieces)
                errors.Add(LocalizedText.Create(l => l.Pick($"récompense « {item.Name[l]} » trop précieuse pour un détour ({item.Price.Format(l)} ; {maxValue.Format(l)} au plus)",
                    $"reward \"{item.Name[l]}\" too valuable for a detour ({item.Price.Format(l)}; {maxValue.Format(l)} at most)")));
        }
        return errors;
    }

    public static LocalizedText Guide(IReadOnlyList<int> levels)
    {
        if (levels.Count == 0)
            return LocalizedText.Empty;
        var budget = EncounterDifficulty.Evaluate(levels, []);
        int top = levels.Max();
        return LocalizedText.Create(l => l.Pick(
            $"Bornes d'un détour (groupe de niveaux {string.Join(", ", levels)}) : chaque combat prévu vaut au plus {budget.Moderate} PX d'adversaires (budget Modéré du groupe) ; les récompenses prévues de la scène, ensemble, au plus {budget.Low} PX, {Money.Gp(MoneyPerLevelGp * top).Format(l)} et des objets ordinaires du SRD de {Money.Gp(ItemValuePerLevelGp * top).Format(l)} au plus chacun ({MaxItemQuantity} au plus par récompense). Une scène sans combat ni récompense convient très bien.",
            $"Bounds of a detour (party of levels {string.Join(", ", levels)}): each planned fight is worth at most {budget.Moderate} XP of foes (the party's Moderate budget); the scene's planned rewards, together, at most {budget.Low} XP, {Money.Gp(MoneyPerLevelGp * top).Format(l)} and ordinary SRD items worth {Money.Gp(ItemValuePerLevelGp * top).Format(l)} at most each ({MaxItemQuantity} at most per reward). A scene without fight or reward is perfectly fine."));
    }
}
