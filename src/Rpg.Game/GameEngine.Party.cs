using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game;

// The hero's party: actions between its members.
public sealed partial class GameEngine
{
    /// <summary>A member hands items to another member (games with companions only).</summary>
    public const string PassItem = "pass_item";

    /// <summary>The items every living member carries (<see cref="IPlayerCharacter.CarriedItems"/>), for the continuity nets.</summary>
    private IReadOnlyList<LocalizedText> PartyCarriedItems => [.. Party.Living.SelectMany(m => m.Character.CarriedItems)];

    /// <summary>The engine's own actions about the party: <see cref="PassItem"/> when the hero has companions.</summary>
    private IEnumerable<GmActionDefinition> PartyActions()
    {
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
