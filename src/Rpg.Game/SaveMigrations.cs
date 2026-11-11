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
    private static readonly IReadOnlyList<Action<JsonObject>> Steps = [];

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
