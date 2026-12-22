using System.Text.Json.Nodes;

namespace Rpg.Game;

/// <summary>
/// The format of saved games (<see cref="GameSession.Format"/>) and how older saves are brought to the current one.
/// Each change in the shape of a save adds one step here, working on the JSON before it is deserialized, and one old
/// save to the tests. A rule system versions its own part (the character, the encounter) itself.
/// </summary>
public static class SaveMigrations
{
    /// <summary>Property of the save holding its format; saves written before formats were numbered have none (format 1).</summary>
    public const string FormatProperty = "format";

    /// <summary>Steps[i] turns a save of format i + 1 into format i + 2.</summary>
    private static readonly IReadOnlyList<Action<JsonObject>> Steps = [PartyOfMembers, KnownPlaces, ContentApart];

    /// <summary>
    /// Format 2: the player character ("character") and the companions ("companions") become one list of members ("party"),
    /// the hero first with the id "hero".
    /// </summary>
    private static void PartyOfMembers(JsonObject save)
    {
        if (save["character"] is not { } character)
            return;
        save.Remove("character");
        var party = new JsonArray(new JsonObject { ["id"] = Rules.Party.HeroId, ["character"] = character });
        if (save["companions"] is JsonArray companions)
        {
            save.Remove("companions");
            foreach (var companion in companions.ToList())
            {
                companions.Remove(companion);
                party.Add(companion);
            }
        }
        save["party"] = party;
    }

    /// <summary>
    /// Format 3: places and NPCs may be known without being visited or met (<c>known</c>, the campaign glossary). The places
    /// the GM made known during the game (create_location: no "sourceId", not visited) are known.
    /// </summary>
    private static void KnownPlaces(JsonObject save)
    {
        if (save["world"]?["locations"] is not JsonArray locations)
            return;
        foreach (var location in locations.OfType<JsonObject>())
        {
            bool fromContent = location["sourceId"] is JsonValue source && source.TryGetValue<string>(out _);
            bool visited = location["visited"] is not JsonValue value || !value.TryGetValue<bool>(out var flag) || flag;
            if (!fromContent && !visited)
                location["known"] = true;
        }
    }

    /// <summary>
    /// Format 4: a store keeps the content of a game and the exchanges of its past scenes apart from its state
    /// (<see cref="GameLayout"/>). A whole game is written as before: the number only keeps an older version, which would not
    /// find them, from playing on without them.
    /// </summary>
    private static void ContentApart(JsonObject save)
    {
    }

    /// <summary>Format written by this version.</summary>

    public static int Current => Steps.Count + 1;

    /// <summary>Brings a save to the current format, in place.</summary>
    /// <exception cref="InvalidDataException">The save was written by a newer version, or its format is not a number.</exception>
    public static void Upgrade(JsonObject save) => Upgrade(save, Steps);

    /// <summary>For tests: the same with the steps given.</summary>
    public static void Upgrade(JsonObject save, IReadOnlyList<Action<JsonObject>> steps)
    {
        int current = steps.Count + 1;
        int format;
        try
        {
            format = save[FormatProperty]?.GetValue<int>() ?? 1;
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("The format of the saved game is not a number.", ex);
        }
        if (format < 1 || format > current)
            throw new InvalidDataException(
                $"The saved game has format {format}; this version reads formats 1 to {current}. Update the application.");
        for (; format < current; format++)
            steps[format - 1](save);
        save[FormatProperty] = current;
    }
}
