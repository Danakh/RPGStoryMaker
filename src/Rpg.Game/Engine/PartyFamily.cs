using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The engine's own actions on the party: an item handed from a member to another, a follower who carries a light, an NPC who
/// joins as a companion (<see cref="Recruits"/>), a companion who leaves.
/// </summary>
internal sealed class PartyFamily(GameEngine engine) : ActionFamily(engine)
{
    /// <summary>The value of npc_light's "light" parameter that puts the light out.</summary>
    private static string NoLight(Language l) => l.Pick("aucune", "none");

    public override IEnumerable<GmActionDefinition> Definitions()
    {
        if (Rules.LightSources(Language) is { Count: > 0 } lights)
            yield return new GmActionDefinition(EngineActions.NpcLight,
                new("Un PNJ qui accompagne le personnage (pas un compagnon : light_source pour eux) porte une source de lumière allumée (il l'a, ou le personnage la lui confie), ou l'éteint : le moteur compte sa lumière pour tout le groupe, combats compris.",
                    "An NPC going along with the character (not a companion: light_source for them) carries a light source lit (they have one, or the character hands it to them), or puts it out: the engine counts its light for the whole party, fights included."),
                [
                    new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                    new("light", GmSchema.Enum([.. lights, NoLight(Language)]), new($"la lumière qu'il tient allumée, ou « {NoLight(Language.French)} »", $"the light they hold lit, or \"{NoLight(Language.English)}\"")),
                ]);
        if (Rules.RecruitClasses(Language) is { Count: > 0 } classes && Rules.CompanionTactics.Count > 0)
            yield return new GmActionDefinition(EngineActions.RecruitCompanion,
                new($"Un PNJ rencontré et présent, allié du personnage, rejoint durablement le groupe comme compagnon (le joueur le lui a proposé et il accepte) : le moteur lui crée une fiche au niveau du personnage ({GameSession.MaxCompanions} compagnons vivants au plus) et prend lui-même le prix d'une recrue qui en a un (n'ajoute aucune action pour le payer). Pas pour un PNJ qui suit seulement un moment (npc_follow).",
                    $"An NPC met and present, friendly to the character, joins the party for good as a companion (the player offered and they accept): the engine creates their sheet at the character's level ({GameSession.MaxCompanions} living companions at most) and takes itself the price of a recruit who has one (add no action to pay it). Not for an NPC who only follows for a while (npc_follow)."),
                [
                    new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                    new("class", GmSchema.Enum(classes), new("sa classe, selon ce qu'il sait faire", "their class, after what they can do")),
                    .. Rules.RecruitParameters(Language),
                ]);
        if (Session.Companions.Count == 0)
            yield break;
        if (Engine.Companions.Any(c => !c.Character.IsDead))
            yield return new GmActionDefinition(EngineActions.CompanionLeaves,
                new("Un compagnon quitte le groupe pour de bon (il l'a décidé, ou le joueur le renvoie) : il reste dans le monde comme PNJ, avec ce qu'il porte.",
                    "A companion leaves the party for good (they decided to, or the player sends them away): they stay in the world as an NPC, with what they carry."),
                [new("name", GmSchema.Enum([.. Engine.Companions.Where(c => !c.Character.IsDead).Select(c => c.Name)]), new("le compagnon qui part", "the companion who leaves"))]);
        var names = GmSchema.Enum([Character.Name, .. Engine.Companions.Select(c => c.Name)]);
        yield return new GmActionDefinition(EngineActions.PassItem,
            new("Un membre du groupe donne un objet qu'il possède à un autre membre (le personnage ou un compagnon) : le moteur le change de sac.",
                "A member of the party hands an item they own to another member (the character or a companion): the engine moves it to the other's pack."),
            [
                new("from", names, new("qui donne", "who gives")),
                new("to", names, new("qui reçoit", "who receives")),
                new("item", GmSchema.String(), new("nom de l'objet", "item name")),
                new("quantity", GmSchema.Integer(1, 1000), new("nombre", "how many")),
            ]);
    }

    public override bool Knows(string type) => type is EngineActions.PassItem or EngineActions.NpcLight or EngineActions.RecruitCompanion or EngineActions.CompanionLeaves;

    public override LocalizedText? Validate(GmAction action, WorldState world) => action.Type switch
    {
        EngineActions.PassItem => ValidatePassItem(action),
        EngineActions.NpcLight => ValidateNpcLight(action, world),
        EngineActions.RecruitCompanion => ValidateRecruit(action, world),
        _ => ValidateCompanionLeaves(action),
    };

    public override GmActionResult Apply(GmAction action) => action.Type switch
    {
        EngineActions.PassItem => ApplyPassItem(action),
        EngineActions.NpcLight => ApplyNpcLight(action),
        EngineActions.RecruitCompanion => RecruitCompanion(action),
        _ => CompanionLeaves(action),
    };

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
    private LocalizedText? ValidateNpcLight(GmAction action, WorldState? world = null)
    {
        if (action.GetText("name") is not { } name)
            return new("« name » manque", "\"name\" is missing");
        if ((world ?? Session.World).FindNpc(name) is not { } npc)
            return LocalizedText.Create(l => l.Pick($"PNJ inconnu : « {name} ».", $"Unknown NPC: \"{name}\"."));
        if (npc.Companion)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} est un compagnon : sa lumière passe par light_source (« by » = {npc.Name}).",
                $"{npc.Name} is a companion: their light goes through light_source (\"by\" = {npc.Name})."));
        if (!npc.Following || npc.Status != NpcStatus.Alive)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} n'accompagne pas le personnage (npc_follow d'abord).", $"{npc.Name} does not go along with the character (npc_follow first)."));
        var light = action.GetText("light");
        if (light is null || (!WorldState.SameName(light, NoLight(Language)) && !Rules.LightSources(Language).Any(s => WorldState.SameName(s, light))))
            return LocalizedText.Create(l => l.Pick($"lumière inconnue « {light} » : ", $"unknown light \"{light}\": ") + string.Join(", ", [.. Rules.LightSources(Language), NoLight(Language)]));
        return null;
    }

    private GmActionResult ApplyNpcLight(GmAction action)
    {
        if (ValidateNpcLight(action) is { } error)
            return new GmActionRejected(error);
        var npc = Session.World.FindNpc(action.GetText("name")!)!;
        var wanted = action.GetText("light")!;
        var light = Rules.LightSources(Language).FirstOrDefault(s => WorldState.SameName(s, wanted));
        if (light == npc.Light)
            return new GmActionApplied(LocalizedText.Empty);
        npc.Light = light;
        return new GmActionApplied(light is null
            ? LocalizedText.Create(l => l.Pick($"{npc.Name} éteint sa lumière.", $"{npc.Name} puts out their light."))
            : LocalizedText.Create(l => l.Pick($"{npc.Name} porte : {light} (allumée).", $"{npc.Name} carries: {light} (lit).")));
    }

    /// <param name="world">The world as the answer's earlier actions left it (validation), else the game's.</param>
    private LocalizedText? ValidateRecruit(GmAction action, WorldState? world = null)
    {
        if (action.GetText("name") is not { } name)
            return new("« name » manque", "\"name\" is missing");
        if (Recruits.RecruitNamed(name, world ?? Session.World, add: false) is not { } npc)
            return LocalizedText.Create(l => l.Pick($"PNJ inconnu : « {name} ».", $"Unknown NPC: \"{name}\"."));
        if (npc.Companion)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} est déjà un compagnon.", $"{npc.Name} is already a companion."));
        if (npc.Status != NpcStatus.Alive || (!npc.Met && npc.RecruitClass is null) || npc.SourceId?.StartsWith("summon:", StringComparison.Ordinal) == true)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} ne peut pas devenir compagnon.", $"{npc.Name} cannot become a companion."));
        if (!npc.Following && npc.LocationId != (world ?? Session.World).CurrentLocationId && !Director.InCurrentScene(npc))
            return LocalizedText.Create(l => l.Pick($"{npc.Name} n'est pas avec le personnage.", $"{npc.Name} is not with the character."));
        if (Events.Holds(npc))
            return LocalizedText.Create(l => l.Pick($"{npc.Name} rejoindra le groupe par l'événement en cours (event_outcome), pas par recruit_companion.",
                $"{npc.Name} will join the party through the event under way (event_outcome), not recruit_companion."));
        if (npc.Attitude == NpcAttitude.Hostile)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} est hostile.", $"{npc.Name} is hostile."));
        if (Recruits.LivingCompanions >= GameSession.MaxCompanions)
            return LocalizedText.Create(l => l.Pick($"Le groupe a déjà {GameSession.MaxCompanions} compagnons.", $"The party already has {GameSession.MaxCompanions} companions."));
        if (Party.Find(npc.Name) is not null)
            return LocalizedText.Create(l => l.Pick($"Un membre du groupe s'appelle déjà {npc.Name}.", $"A member of the party is already called {npc.Name}."));
        if (npc.RecruitCost is { } price && !Recruits.HirePaidBefore(price) && Character.Validate(price) is { } unpaid)
            return LocalizedText.Create(l => l.Pick(
                $"{npc.Name} demande {Recruits.HirePrice(price, l)} pour rejoindre le groupe, et le personnage ne peut pas payer ({unpaid[l]}) : sans cela, {npc.Name} ne se joint pas au groupe.",
                $"{npc.Name} asks {Recruits.HirePrice(price, l)} to join the party, and the character cannot pay ({unpaid[l]}): without it, {npc.Name} does not join the party."));
        if (npc.RecruitClass is not null)
            return Rules.ValidateRecruit(RecruitOf(action, npc));
        var wanted = action.GetText("class");
        if (wanted is null || !Rules.RecruitClasses(Language).Any(c => WorldState.SameName(c, wanted)))
            return LocalizedText.Create(l => l.Pick($"classe inconnue « {wanted} » : ", $"unknown class \"{wanted}\": ") + string.Join(", ", Rules.RecruitClasses(Language)));
        return Rules.ValidateRecruit(RecruitOf(action, npc));
    }

    /// <summary>
    /// The recruit an action describes: the NPC, the class (the one the content gives a recruit waiting at an inn, whatever the
    /// GM wrote), the hero's level and the system's own parameters.
    /// </summary>
    private Recruit RecruitOf(GmAction action, Npc npc) => new(npc.Name, npc.RecruitClass ?? action.GetText("class") ?? "", Character.Level ?? 1, npc.Description,
        Rules.RecruitParameters(Language).Select(p => (p.Name, Value: npc.RecruitOptions?.GetValueOrDefault(p.Name) ?? action.GetText(p.Name)))
            .Where(p => p.Value is not null).ToDictionary(p => p.Name, p => p.Value!));

    /// <summary>
    /// The NPC joins the party as a companion: a sheet generated by the rule system at the hero's level, a companion state saved
    /// with the game, the NPC marked as a companion (following, friendly); the GM's actions are built again (the new "by").
    /// </summary>
    private GmActionResult RecruitCompanion(GmAction action)
    {
        if (ValidateRecruit(action) is { } error)
            return new GmActionRejected(error);
        var npc = Recruits.RecruitNamed(action.GetText("name")!, Session.World, add: true)!;
        var character = Rules.CreateCompanion(RecruitOf(action, npc));
        if (character is null)
            return new GmActionRejected(LocalizedText.Create(l => l.Pick($"Le système ne sait pas créer la fiche de {npc.Name}.", $"The system cannot create {npc.Name}'s sheet.")));
        // The hire's price, taken from the hero by the engine (validated above), unless paid earlier in the scene.
        var payment = LocalizedText.Empty;
        if (npc.RecruitCost is { } price)
        {
            if (Recruits.HirePaidBefore(price))
                payment = LocalizedText.Create(l => l.Pick($" Embauche déjà payée ({Recruits.HirePrice(price, l)}).", $" Hire already paid ({Recruits.HirePrice(price, l)})."));
            else if (Character.Apply(price) is GmActionApplied paid)
                payment = LocalizedText.Create(l => l.Pick($" Prix de l'embauche : {paid.Note[l]}.", $" Price of the hire: {paid.Note[l]}."));
            else
                return new GmActionRejected(LocalizedText.Create(l => l.Pick($"Le personnage ne peut pas payer {Recruits.HirePrice(price, l)} à {npc.Name}.", $"The character cannot pay {npc.Name} {Recruits.HirePrice(price, l)}.")));
        }
        var id = WorldState.NewId(npc.Name, [Party.HeroId, .. Session.Companions.Select(c => c.Id)]);
        Engine.AddCompanion(id, character, npc.Id);
        npc.Companion = true;
        npc.Met = true;
        npc.Following = true;
        npc.Attitude = NpcAttitude.Friendly;
        npc.Creature = null;
        npc.Description = character.Summary[Language];
        Engine.RefreshParty();
        Catalog.Refresh();
        return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{npc.Name} rejoint le groupe comme compagnon : {character.Summary[l]}.",
            $"{npc.Name} joins the party as a companion: {character.Summary[l]}.") + payment[l]));
    }

    private LocalizedText? ValidateCompanionLeaves(GmAction action) => MemberOf(action, "name") switch
    {
        (_, { } error) => error,
        ({ Id: global::Rpg.Game.Rules.Party.HeroId }, _) => new("Le personnage ne quitte pas son propre groupe.", "The character does not leave their own party."),
        _ => null,
    };

    /// <summary>The companion leaves: out of the party and the save's members, an NPC of the world again, where the party stands.</summary>
    private GmActionResult CompanionLeaves(GmAction action)
    {
        if (ValidateCompanionLeaves(action) is { } error)
            return new GmActionRejected(error);
        var member = MemberOf(action, "name").Member!;
        Engine.RemoveCompanion(member.Id);
        if (member.NpcId is { } npcId && Session.World.Npcs.FirstOrDefault(n => n.Id == npcId) is { } npc)
        {
            npc.Companion = false;
            npc.Following = false;
            npc.LocationId = Session.World.CurrentLocationId;
        }
        Engine.RefreshParty();
        Catalog.Refresh();
        return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{member.Name} quitte le groupe.", $"{member.Name} leaves the party.")));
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
}
