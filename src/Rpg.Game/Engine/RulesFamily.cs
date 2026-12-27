using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using static Rpg.Game.Engine.MemberNotes;

namespace Rpg.Game.Engine;

/// <summary>The rule system's actions (<see cref="IGameRules.Actions(Language, GmContext)"/>), checked and done by the member of the party each names.</summary>
internal sealed class RulesFamily(GameEngine engine) : ActionFamily(engine)
{
    public override IEnumerable<GmActionDefinition> Definitions() => Rules.Actions(Language, Catalog.Context).Select(Catalog.WithActor).Select(WithAdvance);

    public override string Offer => string.Join("|", Quests.PaidInAdvance.Select(q => q.Id));

    /// <summary>The action that gives money says whether it is an advance on a quest's reward (<see cref="QuestAdvance"/>).</summary>
    private GmActionDefinition WithAdvance(GmActionDefinition action) =>
        Quests.PaidInAdvance is { Count: > 0 } quests && Rules.Trade!.Payment(1).Type == action.Type
            ? action with { Parameters = [.. action.Parameters, QuestAdvance.ParameterFor(quests.Select(q => q.Title), Language)] } : action;

    public override LocalizedText? Validate(GmAction action, WorldState world)
    {
        var (actor, error) = Party.ActorOf(action);
        return error ?? actor!.Character.Validate(action);
    }

    public override GmActionResult Apply(GmAction action)
    {
        var actor = Party.ActorOf(action).Member ?? Party.Hero;
        return Done(actor, actor.Character.Apply(action));
    }
}
