using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.GameMaster;

/// <summary>
/// The conditions a game or an adventure starts in, as its opening text tells them (an adventure's hook and first scene, say
/// "the alarm bell rings at nightfall"). The engine knows nothing of them before the GM reads that text: the opening answer
/// (a new game, the next adventure of a campaign) carries one required field per condition, before the narration, and the
/// engine applies the value it recognizes. Only the hour for now; the weather would be another field of the same kind.
/// </summary>
public static class OpeningConditions
{
    /// <summary>Field of the opening answer: the moment of the day the opening starts at.</summary>
    public const string TimeField = "start_time";

    /// <summary>Every field of the opening answer (reserved: a rule system's decision field cannot use these names).</summary>
    public static IReadOnlyList<string> Fields { get; } = [TimeField];

    /// <summary>A moment of the day the GM may choose, and the hour it sets (minutes since midnight).</summary>
    public sealed record Moment(LocalizedText Name, int Minutes);

    /// <summary>"Not stated": the engine keeps its hour.</summary>
    public static LocalizedText Unstated { get; } = new("non précisé", "not stated");

    /// <summary>The moments offered, in the order of the day; dawn, dusk and nightfall fall in the twilight (dim light outdoors).</summary>
    public static IReadOnlyList<Moment> Moments { get; } =
    [
        new(new("aube", "dawn"), 5 * 60 + 30),
        new(new("matin", "morning"), 8 * 60),
        new(new("midi", "noon"), 12 * 60),
        new(new("après-midi", "afternoon"), 14 * 60),
        new(new("fin d'après-midi", "late afternoon"), 17 * 60),
        // Not offered at first: a story opening "at dusk" was given the closest word, "dawn" (Qwen4, 2026-12-29).
        new(new("crépuscule", "dusk"), 19 * 60 + 30),
        new(new("tombée de la nuit", "nightfall"), 20 * 60),
        new(new("soir", "evening"), 21 * 60 + 30),
        new(new("nuit", "night"), 23 * 60),
        new(new("cœur de la nuit", "dead of night"), 2 * 60),
    ];

    /// <summary>Values of <see cref="TimeField"/>: "not stated", then the moments.</summary>
    public static IReadOnlyList<string> TimeChoices(Language l) => [Unstated[l], .. Moments.Select(m => m.Name[l])];

    /// <summary>The hour (minutes since midnight) a value of <see cref="TimeField"/> sets; null for "not stated" or an unknown value.</summary>
    public static int? Time(string? value, Language l) =>
        value is null ? null : Moments.FirstOrDefault(m => WorldState.SameName(m.Name[l], value))?.Minutes;

    /// <summary>
    /// When the clock shows <paramref name="now"/>, the time the opening starts at, <paramref name="minutes"/> past midnight:
    /// the same day for a new game (nothing has happened yet: even earlier than the engine's start), else the next such hour.
    /// </summary>
    public static long StartTime(long now, int minutes, bool newGame)
    {
        long day = now - (now % GameTime.MinutesPerDay + GameTime.MinutesPerDay) % GameTime.MinutesPerDay;
        long time = day + minutes;
        return newGame || time >= now ? time : time + GameTime.MinutesPerDay;
    }

    /// <summary>
    /// A new adventure scene whose moment is later than the clock (« le matin » after a siege at night) moves it on to the next
    /// such hour, unless that is further than this: the moment is then the current one, a little past its hour (« nightfall »
    /// at 9 pm is not tomorrow's).
    /// </summary>
    public const int MaxSceneWait = 18 * 60;

    /// <summary>What the GM is told about the time field of a new adventure scene (<see cref="GmQuality.Medium"/>), in place of the usual hour reminder.</summary>
    public static string SceneInstruction(Language l, long now) => l.Pick(
        $"Champ « {TimeField} » (avant la narration) : le moment de la journée où commence cette nouvelle scène quand ses notes ou ce qui précède le disent (« au matin », « à l'aube », « la nuit suivante ») ; « {Unstated[l]} » sinon, le plus souvent : l'heure du moteur, {GameTime.Describe(now)[l]}, continue. Le ciel, la lumière du jour et ce que font les gens suivent ce moment.",
        $"\"{TimeField}\" field (before the narration): the moment of the day this new scene starts at when its notes or what came before say so (\"in the morning\", \"at dawn\", \"the next night\"); \"{Unstated[l]}\" otherwise, most often: the engine's hour, {GameTime.Describe(now)[l]}, goes on. The sky, daylight and what people are doing follow that moment.");

    /// <summary>What the GM is told about the opening fields, in place of the usual hour reminder.</summary>
    public static string Instruction(Language l, long now) => l.Pick(
        $"Champ « {TimeField} » (avant la narration) : le moment de la journée où commence ce que tu présentes, tel que le dit le texte d'ouverture (accroche, notes de la scène) ; « {Unstated[l]} » s'il n'en dit rien, et l'heure du moteur reste {GameTime.Describe(now)[l]}. Le ciel, la lumière du jour et ce que font les gens suivent ce moment.",
        $"\"{TimeField}\" field (before the narration): the moment of the day what you present starts at, as the opening text says (hook, scene notes); \"{Unstated[l]}\" if it says nothing, and the engine's hour stays {GameTime.Describe(now)[l]}. The sky, daylight and what people are doing follow that moment.");
}
