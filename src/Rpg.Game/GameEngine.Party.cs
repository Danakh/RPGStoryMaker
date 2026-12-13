using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game;

// The hero's party: actions between its members.
public sealed partial class GameEngine
{
    /// <summary>A member hands items to another member (games with companions only).</summary>
    public const string PassItem = "pass_item";

    /// <summary>An NPC following the hero carries a light source lit, or puts it out (offered when the system has light sources).</summary>
    public const string NpcLight = "npc_light";

    /// <summary>An NPC of the world joins the party as a companion, with a sheet the rule system generates (offered when it can).</summary>
    public const string RecruitCompanionAction = "recruit_companion";

    /// <summary>The items every living member carries (<see cref="IPlayerCharacter.CarriedItems"/>), for the continuity nets.</summary>
    private IReadOnlyList<LocalizedText> PartyCarriedItems => [.. Party.Living.SelectMany(m => m.Character.CarriedItems)];

    /// <summary>
    /// The companions who take a place in the party (<see cref="GameSession.MaxCompanions"/>): the living ones. A dead companion
    /// stays in the save and the history, but frees their place for a recruit (one brought back later still comes back).
    /// </summary>
    private int LivingCompanions => _companions.Count(c => !c.Character.IsDead);

    /// <summary>The value of npc_light's "light" parameter that puts the light out.</summary>
    private static string NoLight(Language l) => l.Pick("aucune", "none");

    /// <summary>
    /// The engine's own actions about the party: <see cref="NpcLight"/> when the system has light sources,
    /// <see cref="PassItem"/> when the hero has companions.
    /// </summary>
    private IEnumerable<GmActionDefinition> PartyActions()
    {
        if (_rules.LightSources(Language) is { Count: > 0 } lights)
            yield return new GmActionDefinition(NpcLight,
                new("Un PNJ qui accompagne le personnage (pas un compagnon : light_source pour eux) porte une source de lumière allumée (il l'a, ou le personnage la lui confie), ou l'éteint : le moteur compte sa lumière pour tout le groupe, combats compris.",
                    "An NPC going along with the character (not a companion: light_source for them) carries a light source lit (they have one, or the character hands it to them), or puts it out: the engine counts its light for the whole party, fights included."),
                [
                    new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                    new("light", GmSchema.Enum([.. lights, NoLight(Language)]), new($"la lumière qu'il tient allumée, ou « {NoLight(Language.French)} »", $"the light they hold lit, or \"{NoLight(Language.English)}\"")),
                ]);
        if (_rules.RecruitClasses(Language) is { Count: > 0 } classes && _rules.CompanionTactics.Count > 0)
            yield return new GmActionDefinition(RecruitCompanionAction,
                new($"Un PNJ rencontré et présent, allié du personnage, rejoint durablement le groupe comme compagnon (le joueur le lui a proposé et il accepte) : le moteur lui crée une fiche au niveau du personnage ({GameSession.MaxCompanions} compagnons au plus). Pas pour un PNJ qui suit seulement un moment (npc_follow).",
                    $"An NPC met and present, friendly to the character, joins the party for good as a companion (the player offered and they accept): the engine creates their sheet at the character's level ({GameSession.MaxCompanions} companions at most). Not for an NPC who only follows for a while (npc_follow)."),
                [
                    new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                    new("class", GmSchema.Enum(classes), new("sa classe, selon ce qu'il sait faire", "their class, after what they can do")),
                    .. _rules.RecruitParameters(Language),
                ]);
        if (Session.Companions.Count == 0)
            yield break;
        var names = GmSchema.Enum([Character.Name, .. _companions.Select(c => c.Name)]);
        yield return new GmActionDefinition(PassItem,
            new("Un membre du groupe donne un objet qu'il possède à un autre membre (le personnage ou un compagnon) : le moteur le change de sac.",
                "A member of the party hands an item they own to another member (the character or a companion): the engine moves it to the other's pack."),
            [
                new("from", names, new("qui donne", "who gives")),
                new("to", names, new("qui reçoit", "who receives")),
                new("item", GmSchema.String(), new("nom de l'objet", "item name")),
                new("quantity", GmSchema.Integer(1, 1000), new("nombre", "how many")),
            ]);
    }

    /// <summary>The living member named by <paramref name="parameter"/> of <paramref name="action"/>; an error otherwise.</summary>
    private (PartyMember? Member, LocalizedText? Error) MemberOf(GmAction action, string parameter)
    {
        if (action.GetText(parameter) is not { } name)
            return (null, LocalizedText.Create(l => l.Pick($"« {parameter} » manque", $"\"{parameter}\" is missing")));
        if (Party.Find(name) is not { } member)
            return (null, LocalizedText.Create(l => l.Pick(
                $"« {name} » n'est pas membre du groupe ({string.Join(", ", Party.Members.Select(m => m.Name))}).",
                $"\"{name}\" is not a member of the party ({string.Join(", ", Party.Members.Select(m => m.Name))}).")));
        return member.Character.IsDead
            ? (null, LocalizedText.Create(l => l.Pick($"{member.Name} est mort.", $"{member.Name} is dead.")))
            : (member, null);
    }

    /// <param name="world">The world as the answer's earlier actions left it (validation), else the game's.</param>
    private LocalizedText? ValidateNpcLight(GmAction action, World.WorldState? world = null)
    {
        if (action.GetText("name") is not { } name)
            return new("« name » manque", "\"name\" is missing");
        if ((world ?? Session.World).FindNpc(name) is not { } npc)
            return LocalizedText.Create(l => l.Pick($"PNJ inconnu : « {name} ».", $"Unknown NPC: \"{name}\"."));
        if (npc.Companion)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} est un compagnon : sa lumière passe par light_source (« by » = {npc.Name}).",
                $"{npc.Name} is a companion: their light goes through light_source (\"by\" = {npc.Name})."));
        if (!npc.Following || npc.Status != World.NpcStatus.Alive)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} n'accompagne pas le personnage (npc_follow d'abord).", $"{npc.Name} does not go along with the character (npc_follow first)."));
        var light = action.GetText("light");
        if (light is null || (!World.WorldState.SameName(light, NoLight(Language)) && !_rules.LightSources(Language).Any(s => World.WorldState.SameName(s, light))))
            return LocalizedText.Create(l => l.Pick($"lumière inconnue « {light} » : ", $"unknown light \"{light}\": ") + string.Join(", ", [.. _rules.LightSources(Language), NoLight(Language)]));
        return null;
    }

    private GmActionResult ApplyNpcLight(GmAction action)
    {
        if (ValidateNpcLight(action) is { } error)
            return new GmActionRejected(error);
        var npc = Session.World.FindNpc(action.GetText("name")!)!;
        var wanted = action.GetText("light")!;
        var light = _rules.LightSources(Language).FirstOrDefault(s => World.WorldState.SameName(s, wanted));
        if (light == npc.Light)
            return new GmActionApplied(LocalizedText.Empty);
        npc.Light = light;
        return new GmActionApplied(light is null
            ? LocalizedText.Create(l => l.Pick($"{npc.Name} éteint sa lumière.", $"{npc.Name} puts out their light."))
            : LocalizedText.Create(l => l.Pick($"{npc.Name} porte : {light} (allumée).", $"{npc.Name} carries: {light} (lit).")));
    }

    /// <summary>
    /// A creature summoned to follow the party (<see cref="GmActionApplied.Summons"/>): an NPC following the hero with its creature,
    /// here and met; the one summoned before by the same key is gone.
    /// </summary>
    private void Summon(SummonedFollower summoned)
    {
        var world = Session.World;
        var source = "summon:" + summoned.Key;
        foreach (var previous in world.Npcs.Where(n => n.SourceId == source && n.Status == World.NpcStatus.Alive))
        {
            previous.Status = World.NpcStatus.Missing;
            previous.Following = false;
            previous.Light = null;
        }
        world.Npcs.Add(new World.Npc
        {
            Id = World.WorldState.NewId(summoned.Name[Language], world.Npcs.Select(n => n.Id)),
            Name = summoned.Name[Language],
            Description = summoned.Description[Language],
            Attitude = World.NpcAttitude.Friendly,
            Following = true,
            Met = true,
            LocationId = world.CurrentLocationId,
            Creature = summoned.Creature,
            SourceId = source,
        });
        RefreshParty();
    }

    /// <param name="world">The world as the answer's earlier actions left it (validation), else the game's.</param>
    private LocalizedText? ValidateRecruit(GmAction action, World.WorldState? world = null)
    {
        if (action.GetText("name") is not { } name)
            return new("« name » manque", "\"name\" is missing");
        if ((world ?? Session.World).FindNpc(name) is not { } npc)
            return LocalizedText.Create(l => l.Pick($"PNJ inconnu : « {name} ».", $"Unknown NPC: \"{name}\"."));
        if (npc.Companion)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} est déjà un compagnon.", $"{npc.Name} is already a companion."));
        if (npc.Status != World.NpcStatus.Alive || (!npc.Met && npc.RecruitClass is null) || npc.SourceId?.StartsWith("summon:", StringComparison.Ordinal) == true)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} ne peut pas devenir compagnon.", $"{npc.Name} cannot become a companion."));
        if (!npc.Following && npc.LocationId != (world ?? Session.World).CurrentLocationId)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} n'est pas avec le personnage.", $"{npc.Name} is not with the character."));
        if (npc.Attitude == World.NpcAttitude.Hostile)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} est hostile.", $"{npc.Name} is hostile."));
        if (LivingCompanions >= GameSession.MaxCompanions)
            return LocalizedText.Create(l => l.Pick($"Le groupe a déjà {GameSession.MaxCompanions} compagnons.", $"The party already has {GameSession.MaxCompanions} companions."));
        if (Party.Find(npc.Name) is not null)
            return LocalizedText.Create(l => l.Pick($"Un membre du groupe s'appelle déjà {npc.Name}.", $"A member of the party is already called {npc.Name}."));
        if (npc.RecruitClass is not null)
            return _rules.ValidateRecruit(RecruitOf(action, npc));
        var wanted = action.GetText("class");
        if (wanted is null || !_rules.RecruitClasses(Language).Any(c => World.WorldState.SameName(c, wanted)))
            return LocalizedText.Create(l => l.Pick($"classe inconnue « {wanted} » : ", $"unknown class \"{wanted}\": ") + string.Join(", ", _rules.RecruitClasses(Language)));
        return _rules.ValidateRecruit(RecruitOf(action, npc));
    }

    /// <summary>
    /// The recruit an action describes: the NPC, the class (the one the content gives a recruit waiting at an inn, whatever the
    /// GM wrote), the hero's level and the system's own parameters.
    /// </summary>
    private Recruit RecruitOf(GmAction action, World.Npc npc) => new(npc.Name, npc.RecruitClass ?? action.GetText("class") ?? "", Character.Level ?? 1, npc.Description,
        _rules.RecruitParameters(Language).Where(p => action.GetText(p.Name) is not null).ToDictionary(p => p.Name, p => action.GetText(p.Name)!));

    /// <summary>
    /// The NPC joins the party as a companion: a sheet generated by the rule system at the hero's level, a companion state saved
    /// with the game, the NPC marked as a companion (following, friendly); the GM's actions are built again (the new "by").
    /// </summary>
    private GmActionResult RecruitCompanion(GmAction action)
    {
        if (ValidateRecruit(action) is { } error)
            return new GmActionRejected(error);
        var npc = Session.World.FindNpc(action.GetText("name")!)!;
        var character = _rules.CreateCompanion(RecruitOf(action, npc));
        if (character is null)
            return new GmActionRejected(LocalizedText.Create(l => l.Pick($"Le système ne sait pas créer la fiche de {npc.Name}.", $"The system cannot create {npc.Name}'s sheet.")));
        var id = World.WorldState.NewId(npc.Name, [Party.HeroId, .. Session.Companions.Select(c => c.Id)]);
        Session.Party.Add(new MemberState { Id = id, NpcId = npc.Id, Character = character.Save() });
        _companions.Add(new PartyMember(id, character, npc.Id));
        npc.Companion = true;
        npc.Met = true;
        npc.Following = true;
        npc.Attitude = World.NpcAttitude.Friendly;
        npc.Creature = null;
        npc.Description = character.Summary[Language];
        RefreshParty();
        _actions = BuildActions();
        _schema = GmResponse.Schema(_actions, decisions: _decisions, suggestions: _options.SuggestActions, rolls: GmResponse.RollChoices(Language));
        return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{npc.Name} rejoint le groupe comme compagnon : {character.Summary[l]}.",
            $"{npc.Name} joins the party as a companion: {character.Summary[l]}.")));
    }

    private LocalizedText? ValidatePassItem(GmAction action)
    {
        var (from, fromError) = MemberOf(action, "from");
        if (fromError is not null)
            return fromError;
        var (to, toError) = MemberOf(action, "to");
        if (toError is not null)
            return toError;
        if (from == to)
            return new("« from » et « to » sont le même membre.", "\"from\" and \"to\" are the same member.");
        if (action.GetText("item") is not { } item)
            return new("« item » manque", "\"item\" is missing");
        if (action.GetInt("quantity") is not (>= 1 and var quantity))
            return new("« quantity » invalide", "invalid \"quantity\"");
        return from!.Character.CanRelease(item, quantity);
    }

    private GmActionResult ApplyPassItem(GmAction action)
    {
        if (ValidatePassItem(action) is { } error)
            return new GmActionRejected(error);
        var from = MemberOf(action, "from").Member!;
        var to = MemberOf(action, "to").Member!;
        int quantity = action.GetInt("quantity")!.Value;
        var name = from.Character.Release(action.GetText("item")!, quantity)[Language];
        var received = to.Character.Receive(name, quantity)[Language];
        var label = quantity > 1 ? $"{received} ×{quantity}" : received;
        return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{from.Name} donne à {to.Name} : {label}", $"{from.Name} gives {to.Name}: {label}")));
    }

    /// <summary>
    /// When the living members are fewer than the party the adventure (or the campaign) is written for and the world has
    /// NPCs who would join (<see cref="World.Npc.RecruitClass"/>): who would join here, or where such NPCs wait; null otherwise.
    /// A companion lost on the way is replaced there instead of leaving the hero alone for the rest of the campaign.
    /// </summary>
    private LocalizedText? RecruitReminder()
    {
        int advised = Math.Max(Adventure?.PartySize ?? 1, Session.Setting?.Campaign?.PartySize ?? 1);
        int living = Party.Living.Count();
        if (living >= advised || LivingCompanions >= GameSession.MaxCompanions || _rules.RecruitClasses(Language).Count == 0)
            return null;
        var world = Session.World;
        var recruits = world.Npcs.Where(n => n.RecruitClass is not null && !n.Companion && n.Status == World.NpcStatus.Alive
            && n.Attitude != World.NpcAttitude.Hostile).ToList();
        if (recruits.Count == 0)
            return null;
        var here = recruits.Where(n => n.Following || n.LocationId == world.CurrentLocationId).ToList();
        static string Named(World.Npc n, Language l) => $"{n.Name} ({n.RecruitClass}{(n.RecruitTerms is { } terms ? l.Pick(" ; ", "; ") + terms : "")})";
        if (here.Count > 0)
            return LocalizedText.Create(l => l.Pick(
                $"Le groupe compte {living} membre(s) sur les {advised} prévus par l'aventure. Ici, {string.Join(", ", here.Select(n => Named(n, l)))} se joindrait au groupe comme compagnon si le joueur le demande (recruit_companion, après qu'il a accepté) : proposez-le parmi les suggestions.",
                $"The party has {living} member(s) of the {advised} the adventure is written for. Here, {string.Join(", ", here.Select(n => Named(n, l)))} would join the party as a companion if the player asks (recruit_companion, once they accept): offer it among the suggestions."));
        var places = recruits.Select(n => (Npc: n, Place: world.LocationById(n.LocationId))).Where(p => p.Place is { InGlossary: true }).ToList();
        if (places.Count == 0)
            return null;
        return LocalizedText.Create(l => l.Pick(
            $"Le groupe compte {living} membre(s) sur les {advised} prévus par l'aventure. Des compagnons attendent un groupe à rejoindre : {string.Join(", ", places.Select(p => $"{Named(p.Npc, l)} à {p.Place!.Name}"))} ; quand l'histoire le permet (entre deux scènes, de retour en ville), une suggestion peut proposer d'y aller.",
            $"The party has {living} member(s) of the {advised} the adventure is written for. Companions are waiting for a party to join: {string.Join(", ", places.Select(p => $"{Named(p.Npc, l)} at {p.Place!.Name}"))}; when the story allows (between scenes, back in town), a suggestion may offer to go there."));
    }
}
