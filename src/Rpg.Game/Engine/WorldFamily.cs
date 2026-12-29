using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using static Rpg.Game.Engine.MemberNotes;

namespace Rpg.Game.Engine;

/// <summary>
/// The actions on the world, common to every rule system (<see cref="WorldActions"/>): places, NPCs, quests, facts, items left
/// somewhere, journeys, ends of scenes. In the game they also bring what the followed adventure gives to whom and where.
/// </summary>
internal sealed class WorldFamily(GameEngine engine) : ActionFamily(engine)
{
    /// <summary>npc_follow's parameter saying how the NPC fights at the party's side, when the system knows how (<see cref="IGameRules.FollowerRoles"/>).</summary>
    internal const string FightsAs = "fights_as";

    /// <summary>The value of <see cref="FightsAs"/> for someone who keeps out of fights.</summary>
    private static string NoFight(Language l) => l.Pick("ne se bat pas", "does not fight");

    /// <summary>The settlement of a new place is asked for in free play only (<see cref="QuestDirector.AsksSettlements"/>), where the journal's quests are the engine's (<see cref="QuestDirector.OpensQuests"/>).</summary>
    public override string Offer => (Quests.AsksSettlements ? WorldActions.SettlementParameter : "") + (Quests.OpensQuests ? "|" + WorldActions.UpdateQuest : "");

    public override IEnumerable<GmActionDefinition> Definitions() =>
        WorldActions.Definitions(Language, Journeys.Paces, Rules.Terrains, Quests.AsksSettlements, Quests.OpensQuests).Select(WithFightRole).Select(Catalog.WithActor);

    public override bool Knows(string type) => WorldActions.Types.Contains(type);

    public override LocalizedText? Validate(GmAction action, WorldState world)
    {
        var (holder, holderError) = Party.ActorOf(action);
        if ((holderError ?? WorldActions.Validate(action, world, holder!.Character, Rules.Terrains)) is { } error)
            return error;
        if (action.Type == WorldActions.Travel && WorldActions.PaceOf(action, Journeys.Paces) is null)
            return LocalizedText.Create(l => l.Pick($"allure inconnue « {action.GetString(WorldActions.PaceParameter)} » : ", $"unknown pace \"{action.GetString(WorldActions.PaceParameter)}\": ")
                + string.Join(", ", Journeys.Paces.Select(p => p.Name[l])));
        if (action.Type is not (WorldActions.EndScene or WorldActions.EndChapter))
            WorldActions.Apply(action, world, terrains: Rules.Terrains);
        return null;
    }

    public override GmActionResult Apply(GmAction action)
    {
        var actor = Party.ActorOf(action).Member ?? Party.Hero;
        var result = Done(actor, WorldActions.Apply(action, Session.World, Session.Story.CurrentChapter.Number, Scene.Number, new ItemHolder(actor.Character, Language), Rules.Terrains));
        if (result is not GmActionApplied applied)
            return result;
        switch (action.Type)
        {
            case WorldActions.NpcFollow:
                return FightsAlong(action, applied);
            case WorldActions.CreateNpc:
                TakeFromAdventure(action);
                break;
            case WorldActions.ChangeLocation or WorldActions.Travel:
                Director.LightScenePlace();
                Director.FurnishScene(atCurrentPlace: true);
                break;
        }
        return result;
    }

    /// <summary>npc_follow with <see cref="FightsAs"/> when the system gives followers a role in fights; the other actions unchanged.</summary>
    private GmActionDefinition WithFightRole(GmActionDefinition definition) =>
        definition.Type != WorldActions.NpcFollow || Rules.FollowerRoles(Language) is not { Count: > 0 } roles ? definition
        : definition with
        {
            Parameters = [.. definition.Parameters, new(FightsAs, GmSchema.Enum([.. roles, NoFight(Language)]),
                new($"comment il se bat aux côtés du personnage, joué par le moteur (un chasseur, un garde{(Rules.RefusesHire(null) is null ? ", un mercenaire" : "")} se bat ; un enfant, un porteur, un blessé : « {NoFight(Language.French)} »)",
                    $"how they fight at the character's side, played by the engine (a hunter, a guard{(Rules.RefusesHire(null) is null ? ", a hired blade" : "")} fights; a child, a porter, someone wounded: \"{NoFight(Language.English)}\")"))],
        };

    /// <summary>An NPC who just joined, or already follows, gets the creature of the role the GM gave them: the fights then include them.</summary>
    private GmActionResult FightsAlong(GmAction action, GmActionApplied followed)
    {
        if (!WorldActions.Joins(action) || action.GetText(FightsAs) is not { } role || Session.World.FindNpc(action.GetText("name")!) is not { Companion: false, Creature: null } npc
            || Rules.FollowerCreature(role, Character.Level ?? 1) is not { } creature)
            return followed;
        npc.Creature = creature;
        Sync();
        var note = LocalizedText.Create(l => l.Pick($"{npc.Name} se battra à ses côtés ({role})", $"{npc.Name} will fight at their side ({role})"));
        return followed with { Note = followed.Note == LocalizedText.Empty ? note : LocalizedText.Create(l => $"{followed.Note[l]} ; {note[l]}") };
    }

    /// <summary>
    /// An adventure NPC introduced by the GM gets the creature the adventure gives it (a guard who may fight with the party),
    /// its offer to join the party and its shop.
    /// </summary>
    private void TakeFromAdventure(GmAction action)
    {
        if (Adventure is null || action.GetText("name") is not { } introduced
            || Adventure.Npcs.FirstOrDefault(n => (n.Creature is not null || n.Recruit is not null || n.Shop is not null) && Languages.All.Any(l => WorldState.SameName(n.Name[l], introduced))) is not { } written
            || Session.World.FindNpc(introduced) is not { } met)
            return;
        met.Creature ??= written.Creature;
        met.TakeRecruit(written.Recruit, Language);
        met.TakeShop(written.Shop, Language);
    }
}
