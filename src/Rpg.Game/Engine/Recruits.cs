using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>
/// The NPCs who would join the party as companions: those the content writes (<see cref="Npc.RecruitClass"/>), who is here,
/// what they ask and whether it was paid already, and the reminder that tells the GM where the party can grow.
/// </summary>
internal sealed class Recruits(GameEngine engine) : EnginePart(engine)
{
    /// <summary>
    /// The companions who take a place in the party (<see cref="GameSession.MaxCompanions"/>): the living ones. A dead companion
    /// stays in the save and the history, but frees their place for a recruit (one brought back later still comes back).
    /// </summary>
    public int LivingCompanions => Engine.Companions.Count(c => !c.Character.IsDead);

    /// <summary>
    /// The NPC <paramref name="name"/> for recruit_companion: the world's, else a recruit written by the current adventure scene
    /// (<see cref="AdventureNpc.Recruit"/>) the GM has not introduced yet — met here, added to the world when
    /// <paramref name="add"/> (the recruitment itself), only described otherwise (validation).
    /// </summary>
    public Npc? RecruitNamed(string name, WorldState world, bool add)
    {
        if (world.FindNpc(name) is { } known)
            return known;
        var written = Director.CurrentSceneNpcs().FirstOrDefault(n => !n.FromWorld && n.Recruit is not null && WorldState.SameName(n.Name[Language], name));
        if (written is null)
            return null;
        var npc = WorldNpc(written, world);
        if (add)
            world.Npcs.Add(npc);
        return npc;
    }

    /// <summary>
    /// The recruit an action describes: the NPC, the class (the one the content gives a recruit waiting at an inn, whatever the
    /// GM wrote), the hero's level and the system's own parameters.
    /// </summary>
    public Recruit RecruitOf(GmAction action, Npc npc) => new(npc.Name, npc.RecruitClass ?? action.GetText("class") ?? "", Character.Level ?? 1, npc.Description,
        Rules.RecruitParameters(Language).Select(p => (p.Name, Value: npc.RecruitOptions?.GetValueOrDefault(p.Name) ?? action.GetText(p.Name)))
            .Where(p => p.Value is not null).ToDictionary(p => p.Name, p => p.Value!));

    /// <summary>Why whoever <paramref name="action"/> makes join, or go along to fight, does not do so for money (<see cref="IGameRules.RefusesHire"/>); null otherwise.</summary>
    public LocalizedText? RefusesHire(GmAction action) =>
        action.Type == EngineActions.RecruitCompanion
            ? action.GetText("name") is { } name && RecruitNamed(name, Session.World, add: false) is { } npc ? Rules.RefusesHire(RecruitOf(action, npc)) : null
        : WorldActions.Joins(action) && action.GetText(WorldFamily.FightsAs) is { } role && Rules.FollowerCreature(role, Character.Level ?? 1) is not null ? Rules.RefusesHire(null) : null;

    /// <summary>A recruit written by an adventure, as a world NPC met at the character's place.</summary>
    private Npc WorldNpc(AdventureNpc written, WorldState world)
    {
        var npc = new Npc
        {
            Id = WorldState.NewId(written.Name[Language], world.Npcs.Select(n => n.Id)),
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
    private IEnumerable<Npc> WrittenRecruitsHere(WorldState world) => Director.CurrentSceneNpcs()
        .Where(n => !n.FromWorld && n.Recruit is not null && world.Npcs.All(w => w.SourceId != n.Id && !WorldState.SameName(w.Name, n.Name[Language])))
        .Select(n => WorldNpc(n, world));

    /// <summary>
    /// When the living members are fewer than the party the adventure (or the campaign) is written for and the world has
    /// NPCs who would join (<see cref="Npc.RecruitClass"/>): who would join here, or where such NPCs wait; null otherwise.
    /// A companion lost on the way is replaced there instead of leaving the hero alone for the rest of the campaign.
    /// </summary>
    public LocalizedText? RecruitReminder()
    {
        // In the town of an open world the party may grow to its full size: the guild's board follows its strength.
        int advised = Town.InTown ? 1 + GameSession.MaxCompanions : Math.Max(Adventure?.PartySize ?? 1, Session.Setting?.Campaign?.PartySize ?? 1);
        int living = Party.Living.Count();
        if (living >= advised || LivingCompanions >= GameSession.MaxCompanions || Rules.RecruitClasses(Language).Count == 0)
            return null;
        var world = Session.World;
        var recruits = world.Npcs.Where(n => n.RecruitClass is not null && !n.Companion && n.Status == NpcStatus.Alive
            && n.Attitude != NpcAttitude.Hostile).ToList();
        if (recruits.Count == 0 && !WrittenRecruitsHere(world).Any())
            return null;
        var here = recruits.Where(n => n.Following || n.LocationId == world.CurrentLocationId || Director.InCurrentScene(n))
            .Concat(WrittenRecruitsHere(world).Where(n => n.Attitude != NpcAttitude.Hostile)).ToList();
        string Named(Npc n, Language l) => $"{n.Name} ({n.RecruitClass}{(n.RecruitTerms is { } terms ? l.Pick(" ; ", "; ") + terms : "")}"
            + (n.RecruitCost is { } price ? l.Pick($" ; prix : {HirePrice(price, l)}, pris par le moteur", $"; price: {HirePrice(price, l)}, taken by the engine") : "") + ")";
        if (Town.InTown)
        {
            var inTown = recruits.Where(n => n.Following || n.LocationId == world.CurrentLocationId || Within(world, n.LocationId, Town.OpenWorld!.Hub)).ToList();
            if (inTown.Count == 0)
                return null;
            return LocalizedText.Create(l => l.Pick(
                $"Le groupe compte {living} membre(s) ; il peut en compter jusqu'à {advised} (le héros et {GameSession.MaxCompanions} compagnons), et les quêtes du tableau suivent sa force (seul, des quêtes plus faciles). En ville, prêts à rejoindre le groupe si le joueur le demande (recruit_companion, après qu'il a accepté) : {string.Join(", ", inTown.Select(n => $"{Named(n, l)} à {world.LocationById(n.LocationId)?.Name ?? Town.TownName}"))}. Ne le proposez qu'en passant, parmi les suggestions.",
                $"The party has {living} member(s); it may have up to {advised} (the hero and {GameSession.MaxCompanions} companions), and the board's quests follow its strength (alone, easier quests). In town, ready to join the party if the player asks (recruit_companion, once they accept): {string.Join(", ", inTown.Select(n => $"{Named(n, l)} at {world.LocationById(n.LocationId)?.Name ?? Town.TownName}"))}. Only offer it in passing, among the suggestions."));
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
    private static bool Within(WorldState world, string? id, string ancestor)
    {
        var seen = new HashSet<string>();
        for (var current = id; current is not null && seen.Add(current); current = world.LocationById(current)?.ParentId)
            if (current == ancestor)
                return true;
        return false;
    }

    /// <summary>A recruit's price in words (<see cref="IGameRules.DescribeAction"/>, else the action's values).</summary>
    public string HirePrice(GmAction price, Language l) => Rules.DescribeAction(price)?[l] ?? GmPrompts.ActionValues(price);

    /// <summary>
    /// Whether the hero already paid <paramref name="price"/> by a GM action in the current scene, since the last hire at that
    /// price (the player paid first, the GM recruited in a later answer): the engine does not take it a second time.
    /// </summary>
    public bool HirePaidBefore(GmAction price)
    {
        foreach (var applied in Session.Log.SinceScene().OfType<ActionApplied>().Reverse())
            switch (applied)
            {
                case { Type: EngineActions.RecruitCompanion, Action: { } hire }
                    when hire.GetText("name") is { } name && Session.World.FindNpc(name) is { RecruitCost: { } other } && Likeness.SamePayment(other, price):
                    return false;
                case { Action: { } paid } when Likeness.SamePayment(paid, price):
                    return true;
            }
        return false;
    }

    /// <summary>The NPCs who joined the party in the current scene at a price (<see cref="Npc.RecruitCost"/>), the latest first.</summary>
    public IEnumerable<Npc> HiredThisScene() => Session.Log.SinceScene().OfType<ActionApplied>().Reverse()
        .Where(a => a.Type == EngineActions.RecruitCompanion)
        .Select(a => a.Action?.GetText("name") is { } name ? Session.World.FindNpc(name) : null)
        .OfType<Npc>().Where(npc => npc.RecruitCost is not null);

    /// <summary>
    /// The actions of an answer that pay the price of a recruit the same answer hires (recruit_companion, then or before
    /// take_money for the same sum): the engine takes the price itself, so they are dropped — paid once.
    /// </summary>
    public List<GmAction> HirePayments(IReadOnlyList<GmAction> actions)
    {
        var payments = new List<GmAction>();
        foreach (var hire in actions.Where(a => a.Type == EngineActions.RecruitCompanion))
            if (hire.GetText("name") is { } name && RecruitNamed(name, Session.World, add: false) is { RecruitCost: { } price, Companion: false } && !HirePaidBefore(price)
                && actions.FirstOrDefault(a => a.Type != EngineActions.RecruitCompanion && !payments.Any(p => ReferenceEquals(p, a)) && Likeness.SamePayment(a, price)) is { } payment)
                payments.Add(payment);
        return payments;
    }
}
