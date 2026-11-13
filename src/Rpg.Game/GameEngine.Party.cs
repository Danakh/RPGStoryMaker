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

    /// <summary>The items every living member carries (<see cref="IPlayerCharacter.CarriedItems"/>), for the continuity nets.</summary>
    private IReadOnlyList<LocalizedText> PartyCarriedItems => [.. Party.Living.SelectMany(m => m.Character.CarriedItems)];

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
