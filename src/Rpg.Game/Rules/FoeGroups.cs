using System.Text.Json;
using System.Text.Json.Nodes;

namespace Rpg.Game.Rules;

/// <summary>What the start_combat actions of every rule system share: a number of foes ("count"), one of which may be an NPC ("name").</summary>
public static class FoeGroups
{
    public const string Count = "count", Name = "name";

    /// <summary>
    /// One foe of <paramref name="action"/> becomes the NPC <paramref name="name"/>, the others stay a group of their own. Null
    /// when the action already names someone or has no valid count. The caller checked that it is a fight against the NPC's
    /// creature (<see cref="IGameRules.NameFoe"/>).
    /// </summary>
    public static IReadOnlyList<GmAction>? NameOne(GmAction action, string name)
    {
        if (action.GetText(Name) is not null || action.GetInt(Count) is not (>= 1 and var count))
            return null;
        GmAction With(int number, string? npc)
        {
            var arguments = JsonNode.Parse(action.Arguments.GetRawText())!.AsObject();
            arguments[Count] = number;
            if (npc is not null)
                arguments[Name] = npc;
            return new GmAction(action.Type, JsonSerializer.SerializeToElement(arguments));
        }
        return count == 1 ? [With(1, name)] : [With(1, name), With(count - 1, null)];
    }

    /// <summary>
    /// The game's rule for the difficulty option: a group of unnamed foes has a third fewer creatures when easier (at least one;
    /// a lone foe stays), half again as many when harder (at least one more). A named foe stays alone: do not ask for it.
    /// </summary>
    public static int Adjusted(int count, GameDifficulty difficulty) => difficulty switch
    {
        GameDifficulty.Easier => Math.Max(1, count - count / 3),
        GameDifficulty.Harder => count + Math.Max(1, count / 2),
        _ => count,
    };
}
