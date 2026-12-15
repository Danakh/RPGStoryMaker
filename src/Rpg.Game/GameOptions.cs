using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// The options of one game, kept in its save (<see cref="GameSession.Options"/>): chosen when the game is created, changed
/// during play (<see cref="GameEngine.SetOption"/>, logged as <see cref="OptionChanged"/>). Every solo play tool is an option,
/// **off by default**: a game without options plays as before. A new option = a property + its <see cref="Definitions"/> entry.
/// </summary>
public sealed class GameOptions
{
    /// <summary>The solo oracle: an input starting with "?" is a closed question the engine answers with the dice (<see cref="Story.Oracle"/>).</summary>
    public bool Oracle { get; set; }

    /// <summary>
    /// Random events drawn by the engine for the GM to weave in: at the start of a scene (a d10 within half the chaos factor)
    /// and, with the oracle, on a double within the chaos factor.
    /// </summary>
    public bool RandomEvents { get; set; }

    public const string OracleId = "oracle", RandomEventsId = "random-events";

    /// <summary>Every option, in the order shown to the player.</summary>
    public static IReadOnlyList<GameOptionDefinition> Definitions { get; } =
    [
        new(OracleId,
            new("Oracle", "Oracle"),
            new("Une saisie qui commence par « ? » (?+ probable, ?- improbable…) pose une question fermée : le moteur répond oui ou non aux dés, et le MJ raconte avec cette réponse.",
                "An input starting with \"?\" (?+ likely, ?- unlikely…) asks a closed question: the engine answers yes or no with the dice, and the GM narrates with that answer."),
            o => o.Oracle, (o, on) => o.Oracle = on),
        new(RandomEventsId,
            new("Événements aléatoires", "Random events"),
            new("Le moteur tire des événements imprévus (un PNJ agit, une menace approche, un rebondissement…) au début des scènes et sur les doubles de l'oracle ; le MJ doit les faire survenir. Plus tout réussit au personnage, plus ils sont fréquents (facteur de chaos).",
                "The engine draws unforeseen events (an NPC acts, a threat draws near, a twist…) at the start of scenes and on the oracle's doubles; the GM must make them happen. The more everything succeeds for the character, the more often they come (chaos factor)."),
            o => o.RandomEvents, (o, on) => o.RandomEvents = on),
    ];

    /// <summary>The option <paramref name="id"/> (case and dashes ignored: "random-events", "randomEvents").</summary>
    /// <exception cref="LocalizedException">Unknown option.</exception>
    public static GameOptionDefinition Find(string id) =>
        Definitions.FirstOrDefault(d => Key(d.Id) == Key(id))
        ?? throw new LocalizedException(
            $"Option inconnue : {id}. Options : {string.Join(", ", Definitions.Select(d => d.Id))}.",
            $"Unknown option: {id}. Options: {string.Join(", ", Definitions.Select(d => d.Id))}.");

    /// <summary>Options with only <paramref name="enabled"/> on (ids as <see cref="Find"/> reads them).</summary>
    /// <exception cref="LocalizedException">An unknown option.</exception>
    public static GameOptions With(IEnumerable<string> enabled)
    {
        var options = new GameOptions();
        foreach (var id in enabled.Where(id => !string.IsNullOrWhiteSpace(id)))
            Find(id.Trim()).Set(options, true);
        return options;
    }

    /// <summary>The ids of the options that are on.</summary>
    public IReadOnlyList<string> Enabled => [.. Definitions.Where(d => d.Get(this)).Select(d => d.Id)];

    private static string Key(string id) => id.Replace("-", "").Replace("_", "").ToLowerInvariant();
}

/// <summary>One option of a game: its id (stable: CLI, API), name and description in both languages, and how to read and set it.</summary>
public sealed record GameOptionDefinition(string Id, LocalizedText Name, LocalizedText Description,
    Func<GameOptions, bool> Get, Action<GameOptions, bool> Set);
