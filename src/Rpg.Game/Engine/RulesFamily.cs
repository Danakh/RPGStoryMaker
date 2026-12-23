using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using static Rpg.Game.Engine.MemberNotes;

namespace Rpg.Game.Engine;

/// <summary>The rule system's actions (<see cref="IGameRules.Actions(Language, GmContext)"/>), checked and done by the member of the party each names.</summary>
internal sealed class RulesFamily(GameEngine engine) : ActionFamily(engine)
{
    public override IEnumerable<GmActionDefinition> Definitions() => Rules.Actions(Language, Catalog.Context).Select(Catalog.WithActor);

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
