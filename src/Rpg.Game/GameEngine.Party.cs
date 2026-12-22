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

    /// <summary>A living companion leaves the party and stays in the world as an NPC (offered when the hero has companions).</summary>
    public const string CompanionLeavesAction = "companion_leaves";

    /// <summary>The items every living member carries (<see cref="IPlayerCharacter.CarriedItems"/>), for the continuity nets.</summary>
    private IReadOnlyList<LocalizedText> PartyCarriedItems => [.. Party.Living.SelectMany(m => m.Character.CarriedItems)];

    /// <summary>
    /// The companions who take a place in the party (<see cref="GameSession.MaxCompanions"/>): the living ones. A dead companion
    /// stays in the save and the history, but frees their place for a recruit (one brought back later still comes back).
    /// </summary>
    private int LivingCompanions => _companions.Count(c => !c.Character.IsDead);

    /// <summary>The value of npc_light's "light" parameter that puts the light out.</summary>
    private static string NoLight(Language l) => l.Pick("aucune", "none");

    /// <summary>npc_follow's parameter saying how the NPC fights at the party's side, when the system knows how (<see cref="IGameRules.FollowerRoles"/>).</summary>
    internal const string FightsAs = "fights_as";

    /// <summary>The value of <see cref="FightsAs"/> for someone who keeps out of fights.</summary>
    private static string NoFight(Language l) => l.Pick("ne se bat pas", "does not fight");

    /// <summary>npc_follow with <see cref="FightsAs"/> when the system gives followers a role in fights; the other actions unchanged.</summary>
    private GmActionDefinition WithFightRole(GmActionDefinition definition) =>
        definition.Type != WorldActions.NpcFollow || _rules.FollowerRoles(Language) is not { Count: > 0 } roles ? definition
        : definition with
        {
            Parameters = [.. definition.Parameters, new(FightsAs, GmSchema.Enum([.. roles, NoFight(Language)]),
                new($"comment il se bat aux côtés du personnage, joué par le moteur (un chasseur, un garde, un mercenaire se bat ; un enfant, un porteur, un blessé : « {NoFight(Language.French)} »)",
                    $"how they fight at the character's side, played by the engine (a hunter, a guard, a hired blade fights; a child, a porter, someone wounded: \"{NoFight(Language.English)}\")"))],
        };

    /// <summary>An NPC who just joined, or already follows, gets the creature of the role the GM gave them: the fights then include them.</summary>
    private GmActionResult FightsAlong(GmAction action, GmActionApplied followed)
    {
        if (!WorldActions.Joins(action) || action.GetText(FightsAs) is not { } role || Session.World.FindNpc(action.GetText("name")!) is not { Companion: false, Creature: null } npc
            || _rules.FollowerCreature(role, Character.Level ?? 1) is not { } creature)
            return followed;
        npc.Creature = creature;
        Sync();
        var note = LocalizedText.Create(l => l.Pick($"{npc.Name} se battra à ses côtés ({role})", $"{npc.Name} will fight at their side ({role})"));
        return followed with { Note = followed.Note == LocalizedText.Empty ? note : LocalizedText.Create(l => $"{followed.Note[l]} ; {note[l]}") };
    }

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
                new($"Un PNJ rencontré et présent, allié du personnage, rejoint durablement le groupe comme compagnon (le joueur le lui a proposé et il accepte) : le moteur lui crée une fiche au niveau du personnage ({GameSession.MaxCompanions} compagnons vivants au plus) et prend lui-même le prix d'une recrue qui en a un (n'ajoute aucune action pour le payer). Pas pour un PNJ qui suit seulement un moment (npc_follow).",
                    $"An NPC met and present, friendly to the character, joins the party for good as a companion (the player offered and they accept): the engine creates their sheet at the character's level ({GameSession.MaxCompanions} living companions at most) and takes itself the price of a recruit who has one (add no action to pay it). Not for an NPC who only follows for a while (npc_follow)."),
                [
                    new("name", GmSchema.String(), new("nom exact du PNJ", "exact NPC name")),
                    new("class", GmSchema.Enum(classes), new("sa classe, selon ce qu'il sait faire", "their class, after what they can do")),
                    .. _rules.RecruitParameters(Language),
                ]);
        if (Session.Companions.Count == 0)
            yield break;
        if (_companions.Any(c => !c.Character.IsDead))
            yield return new GmActionDefinition(CompanionLeavesAction,
                new("Un compagnon quitte le groupe pour de bon (il l'a décidé, ou le joueur le renvoie) : il reste dans le monde comme PNJ, avec ce qu'il porte.",
                    "A companion leaves the party for good (they decided to, or the player sends them away): they stay in the world as an NPC, with what they carry."),
                [new("name", GmSchema.Enum([.. _companions.Where(c => !c.Character.IsDead).Select(c => c.Name)]), new("le compagnon qui part", "the companion who leaves"))]);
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
        if (RecruitNamed(name, world ?? Session.World, add: false) is not { } npc)
            return LocalizedText.Create(l => l.Pick($"PNJ inconnu : « {name} ».", $"Unknown NPC: \"{name}\"."));
        if (npc.Companion)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} est déjà un compagnon.", $"{npc.Name} is already a companion."));
        if (npc.Status != World.NpcStatus.Alive || (!npc.Met && npc.RecruitClass is null) || npc.SourceId?.StartsWith("summon:", StringComparison.Ordinal) == true)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} ne peut pas devenir compagnon.", $"{npc.Name} cannot become a companion."));
        if (!npc.Following && npc.LocationId != (world ?? Session.World).CurrentLocationId && !InCurrentScene(npc))
            return LocalizedText.Create(l => l.Pick($"{npc.Name} n'est pas avec le personnage.", $"{npc.Name} is not with the character."));
        if (npc.Attitude == World.NpcAttitude.Hostile)
            return LocalizedText.Create(l => l.Pick($"{npc.Name} est hostile.", $"{npc.Name} is hostile."));
        if (LivingCompanions >= GameSession.MaxCompanions)
            return LocalizedText.Create(l => l.Pick($"Le groupe a déjà {GameSession.MaxCompanions} compagnons.", $"The party already has {GameSession.MaxCompanions} companions."));
        if (Party.Find(npc.Name) is not null)
            return LocalizedText.Create(l => l.Pick($"Un membre du groupe s'appelle déjà {npc.Name}.", $"A member of the party is already called {npc.Name}."));
        if (npc.RecruitCost is { } price && !HirePaidBefore(price) && Character.Validate(price) is { } unpaid)
            return LocalizedText.Create(l => l.Pick(
                $"{npc.Name} demande {HirePrice(price, l)} pour rejoindre le groupe, et le personnage ne peut pas payer ({unpaid[l]}) : sans cela, {npc.Name} ne se joint pas au groupe.",
                $"{npc.Name} asks {HirePrice(price, l)} to join the party, and the character cannot pay ({unpaid[l]}): without it, {npc.Name} does not join the party."));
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
        var npc = RecruitNamed(action.GetText("name")!, Session.World, add: true)!;
        var character = _rules.CreateCompanion(RecruitOf(action, npc));
        if (character is null)
            return new GmActionRejected(LocalizedText.Create(l => l.Pick($"Le système ne sait pas créer la fiche de {npc.Name}.", $"The system cannot create {npc.Name}'s sheet.")));
        // The hire's price, taken from the hero by the engine (validated above), unless paid earlier in the scene.
        var payment = LocalizedText.Empty;
        if (npc.RecruitCost is { } price)
        {
            if (HirePaidBefore(price))
                payment = LocalizedText.Create(l => l.Pick($" Embauche déjà payée ({HirePrice(price, l)}).", $" Hire already paid ({HirePrice(price, l)})."));
            else if (Character.Apply(price) is GmActionApplied paid)
                payment = LocalizedText.Create(l => l.Pick($" Prix de l'embauche : {paid.Note[l]}.", $" Price of the hire: {paid.Note[l]}."));
            else
                return new GmActionRejected(LocalizedText.Create(l => l.Pick($"Le personnage ne peut pas payer {HirePrice(price, l)} à {npc.Name}.", $"The character cannot pay {npc.Name} {HirePrice(price, l)}.")));
        }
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
        _companions.RemoveAll(c => c.Id == member.Id);
        Session.Party.RemoveAll(m => m.Id == member.Id);
        if (member.NpcId is { } npcId && Session.World.Npcs.FirstOrDefault(n => n.Id == npcId) is { } npc)
        {
            npc.Companion = false;
            npc.Following = false;
            npc.LocationId = Session.World.CurrentLocationId;
        }
        RefreshParty();
        _actions = BuildActions();
        _schema = GmResponse.Schema(_actions, decisions: _decisions, suggestions: _options.SuggestActions, rolls: GmResponse.RollChoices(Language));
        return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{member.Name} quitte le groupe.", $"{member.Name} leaves the party.")));
    }

    /// <summary>A recruit's price in words (<see cref="IGameRules.DescribeAction"/>, else the action's values).</summary>
    private string HirePrice(GmAction price, Language l) => _rules.DescribeAction(price)?[l] ?? GmPrompts.ActionValues(price);

    /// <summary>The same payment: the same action type with the same amounts (as the repeatedReward net compares them).</summary>
    private static bool SamePayment(GmAction action, GmAction price) => action.Type == price.Type
        && NumericArguments(action.Arguments) is { Count: > 0 } paid && NumericArguments(price.Arguments) is var asked
        && paid.Count == asked.Count && asked.All(paid.Contains);

    /// <summary>
    /// Whether the hero already paid <paramref name="price"/> by a GM action in the current scene, since the last hire at that
    /// price (the player paid first, the GM recruited in a later answer): the engine does not take it a second time.
    /// </summary>
    private bool HirePaidBefore(GmAction price)
    {
        for (int i = Session.Log.Count - 1; i >= 0; i--)
        {
            switch (Session.Log[i])
            {
                case SceneEnded or ChapterEnded or AdventureSceneStarted:
                    return false;
                case ActionApplied { Type: RecruitCompanionAction, Action: { } hire }
                    when hire.GetText("name") is { } name && Session.World.FindNpc(name) is { RecruitCost: { } other } && SamePayment(other, price):
                    return false;
                case ActionApplied { Action: { } paid } when SamePayment(paid, price):
                    return true;
            }
        }
        return false;
    }

    /// <summary>The NPCs who joined the party in the current scene at a price (<see cref="World.Npc.RecruitCost"/>).</summary>
    private IEnumerable<World.Npc> HiredThisScene()
    {
        for (int i = Session.Log.Count - 1; i >= 0; i--)
        {
            if (Session.Log[i] is SceneEnded or ChapterEnded or AdventureSceneStarted)
                yield break;
            if (Session.Log[i] is ActionApplied { Type: RecruitCompanionAction, Action: { } hire }
                && hire.GetText("name") is { } name && Session.World.FindNpc(name) is { RecruitCost: not null } npc)
                yield return npc;
        }
    }

    /// <summary>
    /// The actions of an answer that pay the price of a recruit the same answer hires (recruit_companion, then or before
    /// take_money for the same sum): the engine takes the price itself, so they are dropped — paid once.
    /// </summary>
    private List<GmAction> HirePayments(IReadOnlyList<GmAction> actions)
    {
        var payments = new List<GmAction>();
        foreach (var hire in actions.Where(a => a.Type == RecruitCompanionAction))
            if (hire.GetText("name") is { } name && RecruitNamed(name, Session.World, add: false) is { RecruitCost: { } price, Companion: false } && !HirePaidBefore(price)
                && actions.FirstOrDefault(a => a.Type != RecruitCompanionAction && !payments.Any(p => ReferenceEquals(p, a)) && SamePayment(a, price)) is { } payment)
                payments.Add(payment);
        return payments;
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
        // In the town of an open world the party may grow to its full size: the guild's board follows its strength.
        int advised = InTown ? 1 + GameSession.MaxCompanions : Math.Max(Adventure?.PartySize ?? 1, Session.Setting?.Campaign?.PartySize ?? 1);
        int living = Party.Living.Count();
        if (living >= advised || LivingCompanions >= GameSession.MaxCompanions || _rules.RecruitClasses(Language).Count == 0)
            return null;
        var world = Session.World;
        var recruits = world.Npcs.Where(n => n.RecruitClass is not null && !n.Companion && n.Status == World.NpcStatus.Alive
            && n.Attitude != World.NpcAttitude.Hostile).ToList();
        if (recruits.Count == 0 && !WrittenRecruitsHere(world).Any())
            return null;
        var here = recruits.Where(n => n.Following || n.LocationId == world.CurrentLocationId || InCurrentScene(n))
            .Concat(WrittenRecruitsHere(world).Where(n => n.Attitude != World.NpcAttitude.Hostile)).ToList();
        string Named(World.Npc n, Language l) => $"{n.Name} ({n.RecruitClass}{(n.RecruitTerms is { } terms ? l.Pick(" ; ", "; ") + terms : "")}"
            + (n.RecruitCost is { } price ? l.Pick($" ; prix : {HirePrice(price, l)}, pris par le moteur", $"; price: {HirePrice(price, l)}, taken by the engine") : "") + ")";
        if (InTown)
        {
            var inTown = recruits.Where(n => n.Following || n.LocationId == world.CurrentLocationId || Within(world, n.LocationId, OpenWorld!.Hub)).ToList();
            if (inTown.Count == 0)
                return null;
            return LocalizedText.Create(l => l.Pick(
                $"Le groupe compte {living} membre(s) ; il peut en compter jusqu'à {advised} (le héros et {GameSession.MaxCompanions} compagnons), et les quêtes du tableau suivent sa force (seul, des quêtes plus faciles). En ville, prêts à rejoindre le groupe si le joueur le demande (recruit_companion, après qu'il a accepté) : {string.Join(", ", inTown.Select(n => $"{Named(n, l)} à {world.LocationById(n.LocationId)?.Name ?? TownName}"))}. Ne le proposez qu'en passant, parmi les suggestions.",
                $"The party has {living} member(s); it may have up to {advised} (the hero and {GameSession.MaxCompanions} companions), and the board's quests follow its strength (alone, easier quests). In town, ready to join the party if the player asks (recruit_companion, once they accept): {string.Join(", ", inTown.Select(n => $"{Named(n, l)} at {world.LocationById(n.LocationId)?.Name ?? TownName}"))}. Only offer it in passing, among the suggestions."));
        }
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

    /// <summary>Whether the place <paramref name="id"/> is <paramref name="ancestor"/> or inside it (through its parents).</summary>
    private static bool Within(World.WorldState world, string? id, string ancestor)
    {
        var seen = new HashSet<string>();
        for (var current = id; current is not null && seen.Add(current); current = world.LocationById(current)?.ParentId)
            if (current == ancestor)
                return true;
        return false;
    }

    /// <summary>The NPCs the current adventure scene lists (<see cref="Adventures.AdventureScene.Npcs"/>); empty outside adventures.</summary>
    private IReadOnlyList<Adventures.AdventureNpc> CurrentSceneNpcs() =>
        Adventure is { } adventure && Session.Adventure is { } progress && adventure.FindScene(progress.SceneId) is { } scene
            ? [.. scene.Npcs.Select(adventure.FindNpc).OfType<Adventures.AdventureNpc>()]
            : [];

    /// <summary>A world NPC that is an NPC of the current adventure scene: the scene places them with the character.</summary>
    private bool InCurrentScene(World.Npc npc) => npc.SourceId is { } source && CurrentSceneNpcs().Any(n => n.Id == source);

    /// <summary>
    /// The NPC <paramref name="name"/> for recruit_companion: the world's, else a recruit written by the current adventure scene
    /// (<see cref="Adventures.AdventureNpc.Recruit"/>) the GM has not introduced yet — met here, added to the world when
    /// <paramref name="add"/> (the recruitment itself), only described otherwise (validation).
    /// </summary>
    private World.Npc? RecruitNamed(string name, World.WorldState world, bool add)
    {
        if (world.FindNpc(name) is { } known)
            return known;
        var written = CurrentSceneNpcs().FirstOrDefault(n => !n.FromWorld && n.Recruit is not null && World.WorldState.SameName(n.Name[Language], name));
        if (written is null)
            return null;
        var npc = WorldNpc(written, world);
        if (add)
            world.Npcs.Add(npc);
        return npc;
    }

    /// <summary>A recruit written by an adventure, as a world NPC met at the character's place.</summary>
    private World.Npc WorldNpc(Adventures.AdventureNpc written, World.WorldState world)
    {
        var npc = new World.Npc
        {
            Id = World.WorldState.NewId(written.Name[Language], world.Npcs.Select(n => n.Id)),
            SourceId = written.Id,
            Name = written.Name[Language],
            Description = written.Description[Language],
            Attitude = written.Attitude,
            Creature = written.Creature,
            Secret = written.Secret?[Language],
            LocationId = world.CurrentLocationId,
            Met = true,
        };
        npc.TakeRecruit(written.Recruit, Language);
        npc.TakeShop(written.Shop, Language);
        return npc;
    }

    /// <summary>The recruits written by the current adventure scene that are not in the world yet (not introduced), as world NPCs.</summary>
    private IEnumerable<World.Npc> WrittenRecruitsHere(World.WorldState world) => CurrentSceneNpcs()
        .Where(n => !n.FromWorld && n.Recruit is not null && world.Npcs.All(w => w.SourceId != n.Id && !World.WorldState.SameName(w.Name, n.Name[Language])))
        .Select(n => WorldNpc(n, world));
}
