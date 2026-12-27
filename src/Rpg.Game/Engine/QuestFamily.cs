using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// Haggling over a quest's reward: the GM's negotiate_reward says the total the player asks, in the answer that asks for the
/// check. The engine binds it to that check (<see cref="Bind"/>), so that a failure counts as the quest's only attempt whatever
/// the GM says afterwards, then raises the reward itself, <see cref="Trade.MaxHagglePercent"/> at most.
/// </summary>
internal sealed class QuestFamily(GameEngine engine) : ActionFamily(engine)
{
    /// <summary>What the answer being applied asks, until its check is found.</summary>
    private RewardBargain? _asked;

    public override string Offer => string.Join("|", Quests.Negotiable.Select(q => q.Id));

    public override bool Knows(string type) => type == EngineActions.NegotiateReward && Rules.Trade is not null;

    public override IEnumerable<GmActionDefinition> Definitions()
    {
        if (Quests.Negotiable is not { Count: > 0 } quests)
            yield break;
        var sums = LocalizedText.Create(l => string.Join(" ; ", quests.Select(q => l.Pick(
            $"« {q.Title[l]} » : {Money(QuestAdvance.Promised(q, Rules.Trade!))[l]} promis, compte en pièces de {Money(Coin(q))[l]}",
            $"\"{q.Title[l]}\": {Money(QuestAdvance.Promised(q, Rules.Trade!))[l]} promised, count in coins of {Money(Coin(q))[l]}"))));
        yield return new GmActionDefinition(EngineActions.NegotiateReward,
            new($"Le joueur marchande la récompense d'une quête avec la personne qui la propose, présente ici. Demande le test dans la même réponse ({GmActionNames.RequestCheck} ; plus facile si la réputation du personnage le mérite) et n'annonce aucun accord avant le jet : s'il réussit, le moteur relève lui-même la récompense, de {Trade.MaxHagglePercent} % au plus. Une seule tentative par quête. Une avance ne se négocie pas ici : elle ne change pas le total.",
                $"The player haggles over a quest's reward with the person offering it, who is here. Ask for the check in the same answer ({GmActionNames.RequestCheck}; easier if the character's reputation deserves it) and announce no agreement before the roll: if it succeeds, the engine raises the reward itself, by {Trade.MaxHagglePercent}% at most. One attempt per quest. An advance is not negotiated here: it does not change the total."),
            [
                new("quest", GmSchema.Enum([.. quests.Select(q => q.Title[Language])]), new("la quête", "the quest")),
                new("total", GmSchema.Integer(1, 1_000_000), LocalizedText.Create(l => l.Pick(
                    $"la récompense entière que le joueur demande, avance comprise ({sums[l]})",
                    $"the whole reward the player asks for, any advance included ({sums[l]})"))),
            ]);
    }

    public override LocalizedText? Validate(GmAction action, WorldState world) => Read(action).Error;

    public override GmActionResult Apply(GmAction action)
    {
        var (error, asked, quest) = Read(action);
        if (error is not null)
            return new GmActionRejected(error);
        _asked = asked;
        return new GmActionApplied(LocalizedText.Create(l => l.Pick(
            $"Négociation de « {quest!.Title[l]} » : {Money(asked!.Total)[l]} demandés.",
            $"Haggling over \"{quest!.Title[l]}\": {Money(asked!.Total)[l]} asked.")));
    }

    /// <summary>
    /// Ties what the answer asked to the check it requested, among the pending rolls from <paramref name="first"/> on. Without a
    /// check nothing is haggled and the attempt is not spent: what to tell the GM; null otherwise.
    /// </summary>
    public LocalizedText? Bind(int first)
    {
        if (_asked is not { } asked)
            return null;
        _asked = null;
        int check = Session.PendingRolls.FindIndex(Math.Min(first, Session.PendingRolls.Count), r => r.Action.Type == GmActionNames.RequestCheck);
        if (check < 0)
            return CheckMissing;
        Session.PendingRolls[check] = Session.PendingRolls[check] with { Bargain = asked };
        return null;
    }

    public static LocalizedText CheckMissing { get; } = new(
        $"{EngineActions.NegotiateReward} demande un test dans la même réponse ({GmActionNames.RequestCheck}) : la récompense n'a pas changé.",
        $"{EngineActions.NegotiateReward} takes a check in the same answer ({GmActionNames.RequestCheck}): the reward has not changed.");

    private LocalizedText Money(long amount) => Rules.Trade!.DescribeMoney(amount);

    /// <summary>The coin the quest's reward is counted in.</summary>
    private long Coin(Adventure quest)
    {
        long promised = QuestAdvance.Promised(quest, Rules.Trade!);
        return Rules.Trade!.Payment(promised).GetInt("amount") is > 0 and var pieces ? promised / pieces : 1;
    }

    private (LocalizedText? Error, RewardBargain? Asked, Adventure? Quest) Read(GmAction action)
    {
        if (action.GetText("quest") is not { } title || Quests.Negotiable.FirstOrDefault(q => WorldState.SameName(q.Title[Language], title)) is not { } quest)
            return (new("cette récompense ne se négocie pas, ou l'a déjà été (une seule tentative par quête) : elle reste celle annoncée.",
                "this reward is not negotiable, or already was (one attempt per quest): it stays as announced."), null, null);
        long promised = QuestAdvance.Promised(quest, Rules.Trade!), total = (action.GetInt("total") ?? 0) * Coin(quest);
        return total <= promised
            ? (LocalizedText.Create(l => l.Pick($"« total » est la récompense entière demandée, plus que les {Money(promised)[l]} promis.",
                $"\"total\" is the whole reward asked for, more than the {Money(promised)[l]} promised.")), null, null)
            : (null, new RewardBargain(quest.Id, total), quest);
    }
}
