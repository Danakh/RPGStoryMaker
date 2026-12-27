using System.Text.Json;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Adventures;

/// <summary>
/// An advance on a quest's reward: the GM says so when paying it (<see cref="Parameter"/>), the engine keeps the sum
/// (<see cref="QuestState.Advances"/>) and takes it off the money the final scene's planned reward pays. Without it the giver who
/// promised "ten, two of them now" paid twelve. The same for a reward negotiated (<see cref="QuestState.Agreed"/>): the bounty is raised first.
/// </summary>
public static class QuestAdvance
{
    /// <summary>Parameter the engine adds to the system's action that gives money, while a quest may be paid in advance.</summary>
    public const string Parameter = "advance_on";

    /// <summary>Its value for any other gain.</summary>
    public static LocalizedText None { get; } = new("aucune", "none");

    public static GmActionParameter ParameterFor(IEnumerable<LocalizedText> quests, Language l) =>
        new(Parameter, GmSchema.Enum([None[l], .. quests.Select(q => q[l])]),
            new("« aucune » le plus souvent (don, trouvaille, vente) ; le titre de la quête seulement si cet argent est une avance sur sa récompense : le moteur la déduit du paiement final",
                "\"none\" most of the time (a gift, a find, a sale); the quest's title only if this money is an advance on its reward: the engine takes it off the final payment"));

    /// <summary>The money promised at the end of the adventure, in the system's smallest coin; 0 when it pays none.</summary>
    public static long Promised(Adventure adventure, ITradeRules trade) =>
        adventure.Scenes.Select(s => Bounty(s, trade) is { } index ? Money(s.PlannedRewards[index], trade) : 0).DefaultIfEmpty().Max();

    /// <summary>
    /// The adventure with the bounty of its final scenes raised to <paramref name="agreed"/> (a lesser ending's in proportion) and
    /// <paramref name="advance"/> taken off it. Counted from what the content wrote: the same for an adventure already settled.
    /// </summary>
    public static Adventure Settle(Adventure adventure, ITradeRules? trade, long advance, long agreed = 0)
    {
        if (trade is null)
            return adventure;
        long written = adventure.Scenes.Select(s => Bounty(s, trade) is { } index ? Written(s.PlannedRewards[index]).Sum(g => Money(g, trade)) : 0).DefaultIfEmpty().Max();
        bool raised = written > 0 && agreed > written;
        return advance <= 0 && !raised ? adventure : adventure with
        {
            Scenes = [.. adventure.Scenes.Select(s => Bounty(s, trade) is not { } bounty ? s
                : s with { PlannedRewards = [.. s.PlannedRewards.Select((r, i) => i == bounty ? Less(raised ? Raise(r, trade, agreed, written) : r, trade, advance) : r)] })],
        };
    }

    private static IReadOnlyList<JsonElement> Written(AdventureReward reward) => reward.Written ?? reward.Promised ?? reward.Grants;

    /// <summary>The reward's money multiplied by <paramref name="agreed"/> / <paramref name="written"/>.</summary>
    private static AdventureReward Raise(AdventureReward reward, ITradeRules trade, long agreed, long written)
    {
        var grants = Written(reward).Select(g => Money(g, trade) is > 0 and var money ? TypeFirst(trade.Payment((money * agreed + written / 2) / written)) : g).ToList();
        return reward with { Grants = grants, Promised = grants, Written = Written(reward) };
    }

    /// <summary>The final scene's reward an advance is paid on: the one that pays the most, a way of the player's choice only for want of another.</summary>
    private static int? Bounty(AdventureScene scene, ITradeRules trade) => !scene.IsFinal ? null
        : scene.PlannedRewards.Select((reward, index) => (reward, index)).Where(r => Money(r.reward, trade) > 0)
            .OrderBy(r => r.reward.Choice is null ? 0 : 1).ThenByDescending(r => Money(r.reward, trade)).Select(r => (int?)r.index).FirstOrDefault();

    private static long Money(AdventureReward reward, ITradeRules trade) => (reward.Promised ?? reward.Grants).Sum(g => Money(g, trade));

    private static long Money(JsonElement grant, ITradeRules trade) =>
        grant.TryGetProperty("type", out var type) && type.GetString() is { } name ? trade.MoneyGained(new GmAction(name, grant)) ?? 0 : 0;

    private static AdventureReward Less(AdventureReward reward, ITradeRules trade, long advance)
    {
        var promised = reward.Promised ?? reward.Grants;
        var grants = new List<JsonElement>();
        foreach (var grant in promised)
        {
            long money = Money(grant, trade), taken = Math.Min(money, advance);
            advance -= taken;
            if (taken == 0)
                grants.Add(grant);
            else if (money > taken)
                grants.Add(TypeFirst(trade.Payment(money - taken)));
        }
        return reward with { Grants = grants, Promised = promised };
    }

    /// <summary>As written content has it: the GM reads "give_money 8 silver".</summary>
    private static JsonElement TypeFirst(GmAction action) => JsonSerializer.SerializeToElement(
        action.Arguments.EnumerateObject().OrderBy(p => p.Name == "type" ? 0 : 1).ToDictionary(p => p.Name, p => p.Value));
}
