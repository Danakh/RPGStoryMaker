using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The GM's actions as the game stands and the schema of its answers: built from the families in one place, again when what
/// they offer changed, and asked to check or do an action, whichever family it belongs to.
/// </summary>
internal sealed class ActionCatalog : EnginePart
{
    /// <summary>In the order of the prompt. A new family is added here.</summary>
    private readonly IReadOnlyList<ActionFamily> _families;
    private readonly RulesFamily _rules;
    private readonly Dictionary<string, ActionFamily> _offered = new(StringComparer.Ordinal);
    private IReadOnlyList<string> _offers = [];
    private LlmJsonSchema? _schema;

    public ActionCatalog(GameEngine engine) : base(engine)
    {
        _rules = new RulesFamily(engine);
        Bargains = new QuestFamily(engine);
        _families = [new WorldFamily(engine), _rules, new PartyFamily(engine), engine.Threats, engine.Trading, Bargains, engine.Events];
        Decisions = Rules.Decisions(Language);
        if (Decisions.Select(d => d.Name).Distinct(StringComparer.Ordinal).Count() != Decisions.Count
            || Decisions.Any(d => GmResponse.ReservedNames.Contains(d.Name)))
            throw new InvalidOperationException($"Duplicate or reserved decision field names in system {Rules.SystemId}.");
    }

    public QuestFamily Bargains { get; }

    /// <summary>The actions offered to the GM.</summary>
    public IReadOnlyList<GmActionDefinition> Actions { get; private set; } = [];

    /// <summary>The system's required decision fields (<see cref="IGameRules.Decisions"/>).</summary>
    public IReadOnlyList<GmDecision> Decisions { get; }

    /// <summary>What the system's catalog is narrowed to (<see cref="GmContext"/>): the party's levels, the creatures the content in play names.</summary>
    public GmContext Context { get; private set; } = GmContext.None;

    /// <summary>The schema of an answer with every action and no field of an adventure or a town.</summary>
    public LlmJsonSchema Schema => _schema ??= GmResponse.Schema(Actions, decisions: Decisions, suggestions: Options.SuggestActions, rolls: GmResponse.RollChoices(Language));

    /// <summary>
    /// Builds the actions again when what they depend on changed: the context (a level gained, an adventure begun), the
    /// companions, an option, a merchant who came or went (<see cref="ActionFamily.Offer"/>).
    /// </summary>
    public void Refresh()
    {
        var context = ContextNow();
        IReadOnlyList<string> offers = [.. _families.Select(f => f.Offer), .. Engine.Companions.Select(c => c.Character.IsDead ? "†" + c.Name : c.Name)];
        if (_offered.Count > 0 && context.SameAs(Context) && offers.SequenceEqual(_offers))
            return;
        Context = context;
        _offers = offers;
        _schema = null;
        _offered.Clear();
        var actions = new List<GmActionDefinition>();
        foreach (var family in _families)
            foreach (var definition in family.Definitions())
            {
                if (!_offered.TryAdd(definition.Type, family))
                    throw new InvalidOperationException($"Duplicate GM action types in system {Rules.SystemId}.");
                actions.Add(definition);
            }
        Actions = actions;
    }

    private GmContext ContextNow()
    {
        var creatures = new HashSet<string>(StringComparer.Ordinal);
        foreach (var npc in Session.World.Npcs)
            if (npc.Creature is { } creature)
                creatures.Add(creature);
        if (Adventure is { } adventure)
        {
            foreach (var foe in adventure.Scenes.SelectMany(s => s.Encounters).SelectMany(e => e.Foes))
                creatures.Add(foe.Creature);
            foreach (var npc in adventure.Npcs)
                if (npc.Creature is { } creature)
                    creatures.Add(creature);
        }
        return new GmContext([.. Party.Living.Select(m => m.Character.Level ?? 1)], creatures) { Isekai = Character.Origin is { FromOurWorld: true } };
    }

    /// <summary>Whether the GM is offered an action of this type.</summary>
    public bool Offers(string type) => _offered.ContainsKey(type);

    /// <summary>The definition of an action offered to the GM; null when it is not.</summary>
    public GmActionDefinition? Find(string type) => Offers(type) ? Actions.First(a => a.Type == type) : null;

    /// <summary>The family an action belongs to: the one that offers it, else one that says why it is not offered; null: unknown.</summary>
    private ActionFamily? FamilyOf(string type) => _offered.GetValueOrDefault(type) ?? _families.FirstOrDefault(f => f.Knows(type));

    /// <summary>
    /// Error messages for the GM (in the game's language), none when every action can be done. The actions are checked in order
    /// on a copy of the world (<see cref="ActionFamily.Validate"/>).
    /// </summary>
    public List<string> Validate(IReadOnlyList<GmAction> actions)
    {
        var errors = new List<string>();
        // Only the actions on the world change the copy.
        var world = actions.Any(a => WorldActions.Types.Contains(a.Type)) ? Session.World.Clone() : Session.World;
        foreach (var action in actions)
            if (FamilyOf(action.Type) is not { } family)
                errors.Add(Language.Pick($"action inconnue « {action.Type} »", $"unknown action \"{action.Type}\""));
            else if (family.Validate(action, world) is { } error)
                errors.Add($"{action.Type} : {error[Language]}");
        if (errors.Count == 0 && actions.Any(a => a.Type == EngineActions.NegotiateReward) && actions.All(a => a.Type != GmActionNames.RequestCheck))
            errors.Add(QuestFamily.CheckMissing[Language]);
        return errors;
    }

    /// <summary>
    /// Does an action. One that no family offers now comes from the engine itself (what a planned reward grants, the effect of a
    /// service bought): the rule system knows it.
    /// </summary>
    public GmActionResult Apply(GmAction action) => (FamilyOf(action.Type) ?? _rules).Apply(action);

    /// <summary>
    /// An action the GM may not emit itself (<see cref="GmActionDefinition.PlannedOnly"/>, e.g. XP) while an adventure with planned
    /// rewards is being played: it only comes from those rewards and from the engine.
    /// </summary>
    public bool PlannedOnly(string type) => Find(type) is { PlannedOnly: true }
        // In the town of an open world nothing is earned: XP come from the adventures.
        && (Town.InTown || Adventure is not null && Session.Adventure is { } progress && (!progress.Completed || Director.Concluding)
            && Adventure.Scenes.Any(s => s.PlannedRewards.Count > 0));

    /// <summary>
    /// In a game with companions, an action a companion may do gets the required parameter "by": who acts (the character
    /// or a companion, by name).
    /// </summary>
    public GmActionDefinition WithActor(GmActionDefinition action) => !action.CompanionsMayAct || Session.Companions.Count == 0 ? action : action with
    {
        Parameters =
        [
            new GmActionParameter(GmAction.ActorParameter,
                GmSchema.Enum([Character.Name, .. Engine.Companions.Select(c => c.Character.Name), .. action.GroupMayAct ? [Party.GroupName(Language)] : Array.Empty<string>()]),
                action.GroupMayAct
                    ? new($"qui agit : le personnage, ou le compagnon à qui le joueur le demande (ses propres compétences et ressources sont utilisées), ou « {Party.GroupName(Language.French)} » quand tous le font ensemble (se faufiler, escalader, chercher à plusieurs) : chacun fait le test, réussi si au moins la moitié réussit",
                        $"who acts: the character, or the companion the player asks to (their own abilities and resources are used), or \"{Party.GroupName(Language.English)}\" when they all do it together (sneaking, climbing, searching together): each makes the check, a success if at least half succeed")
                    : new("qui agit : le personnage, ou le compagnon à qui le joueur le demande (ses propres compétences et ressources sont utilisées)",
                        "who acts: the character, or the companion the player asks to (their own abilities and resources are used)")),
            .. action.Parameters,
        ],
    };
}
