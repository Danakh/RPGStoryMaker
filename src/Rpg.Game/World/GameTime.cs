using System.Globalization;
using System.Text.RegularExpressions;
using Rpg.Localization;

namespace Rpg.Game.World;

/// <summary>
/// The game's clock, kept roughly (<see cref="Story.StoryState.Time"/>): minutes since midnight of day 1. Time passes with
/// the scenes (the duration the GM gives when ending one, else <see cref="DefaultSceneMinutes"/>), the rests and the journeys
/// counted by the engine; effects lasting a number of hours are counted down from it (<see cref="Rules.IPartyRules.TimePasses"/>).
/// </summary>
public static partial class GameTime
{
    /// <summary>A game starts on day 1 at 8 in the morning.</summary>
    public const long StartMinutes = 8 * 60;

    /// <summary>A scene the GM ends without a duration lasted an hour (at least what the engine counted in it).</summary>
    public const int DefaultSceneMinutes = 60;

    public const int MinutesPerDay = 24 * 60;

    /// <summary>A day of travel: 8 hours on the road (link durations such as "a day's walk").</summary>
    public const int TravelDayMinutes = 8 * 60;

    /// <summary>The day number (1 = the first day of the game).</summary>
    public static int Day(long time) => (int)(time / MinutesPerDay) + 1;

    /// <summary>The last minute of the day that comes <paramref name="days"/> days after <paramref name="time"/>: a deadline.</summary>
    public static long EndOfDay(long time, int days) => (long)(Day(time) + days) * MinutesPerDay - 1;

    /// <summary>"The next dawn": 6 am, the moment things regained at dawn come back.</summary>
    public const int DawnMinutes = 6 * 60;

    /// <summary>A night begun from this hour on waits for the evening: it ends at the next dawn, not some hours later in the day. Before it, one catches up on sleep and wakes the same day.</summary>
    public const int NightWaitsFrom = 12 * 60;

    /// <summary>
    /// How long a night of <paramref name="sleep"/> minutes lasts when the party settles down at <paramref name="time"/>: the
    /// sleep alone late at night or in the morning, else the rest of the day and the night, up to dawn. The systems' rest
    /// actions tell the GM so.
    /// </summary>
    public static int NightMinutes(long time, int sleep)
    {
        int now = (int)(time % MinutesPerDay);
        return now < NightWaitsFrom ? sleep : Math.Max(sleep, MinutesPerDay - now + DawnMinutes);
    }

    /// <summary>How many dawns the clock passes going from <paramref name="from"/> to <paramref name="to"/> (dawn itself reached counts).</summary>
    public static int DawnsBetween(long from, long to) =>
        to <= from ? 0 : (int)(Math.Floor((to - DawnMinutes) / (double)MinutesPerDay) - Math.Floor((from - DawnMinutes) / (double)MinutesPerDay));

    /// <summary>"jour 2, après-midi (vers 14 h)" / "day 2, afternoon (around 2 pm)".</summary>
    public static LocalizedText Describe(long time)
    {
        int day = Day(time);
        int hour = (int)(time % MinutesPerDay / 60);
        var part = hour switch
        {
            < 5 => new LocalizedText("nuit", "night"),
            < 12 => new LocalizedText("matin", "morning"),
            < 18 => new LocalizedText("après-midi", "afternoon"),
            < 22 => new LocalizedText("soir", "evening"),
            _ => new LocalizedText("nuit", "night"),
        };
        string english = hour switch { 0 => "midnight", 12 => "noon", < 12 => $"{hour} am", _ => $"{hour - 12} pm" };
        return LocalizedText.Create(l => l.Pick($"jour {day}, {part[l]} (vers {hour} h)", $"day {day}, {part[l]} (around {english})"));
    }

    /// <summary>"2 h 30", "3 jours et 4 h", "45 min" / "2 h 30 min", "3 days and 4 h".</summary>
    public static LocalizedText Duration(int minutes)
    {
        int days = minutes / MinutesPerDay;
        int hours = minutes % MinutesPerDay / 60;
        int rest = minutes % 60;
        return LocalizedText.Create(l =>
        {
            var parts = new List<string>();
            if (days > 0)
                parts.Add(l.Pick(days == 1 ? "1 jour" : $"{days} jours", days == 1 ? "1 day" : $"{days} days"));
            string clock = hours > 0 && rest > 0 ? l.Pick($"{hours} h {rest:00}", $"{hours} h {rest} min")
                : hours > 0 ? $"{hours} h"
                : rest > 0 || days == 0 ? $"{rest} min" : "";
            if (clock.Length > 0)
                parts.Add(clock);
            return string.Join(l.Pick(" et ", " and "), parts);
        });
    }

    /// <summary>
    /// Reads a duration written in words, in French or English ("deux heures de marche", "une demi-journée", "half a day's
    /// walk", "un quart d'heure", "1h30", "30 minutes", "a few minutes by boat"), in minutes; a day counts <paramref name="dayMinutes"/> (a
    /// calendar day, or <see cref="TravelDayMinutes"/> for a journey). Null when the text gives no duration.
    /// </summary>
    public static int? Parse(string? text, int dayMinutes = MinutesPerDay)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        double total = 0;
        bool found = false;
        double? number = null;
        bool numberIsDigits = false;
        double? fraction = null;
        bool few = false;
        double? lastUnit = null;
        foreach (Match match in TokenPattern().Matches(text))
        {
            var token = TextKeys.Normalize(match.Value);
            if (match.Value.Length > 0 && char.IsDigit(match.Value[0]))
            {
                Flush();
                number = double.Parse(match.Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                numberIsDigits = true;
                continue;
            }
            if (Numbers.TryGetValue(token, out var value))
            {
                number = value;
                numberIsDigits = false;
                continue;
            }
            if (token is "demi" or "demie" or "half")
            {
                fraction = 0.5;
                continue;
            }
            if (token is "quart" or "quarts" or "quarter" or "quarters")
            {
                fraction = 0.25;
                continue;
            }
            if (token is "quelques" or "few" or "plusieurs" or "several")
            {
                few = true;
                continue;
            }
            // "A few steps", « quelques pas »: a minute.
            if (few && token is ("steps" or "pas"))
            {
                total += 1;
                found = true;
                few = false;
                continue;
            }
            if (Unit(token, dayMinutes) is { } unit)
            {
                double quantity = few ? (unit == 1 ? 10 : 3) : number ?? 1;
                if (fraction is { } part)
                    quantity *= part;
                total += quantity * unit;
                found = true;
                lastUnit = unit;
                number = null;
                fraction = null;
                few = false;
                continue;
            }
        }
        Flush();
        return found ? (int)Math.Round(total) : null;

        // What is left after a unit: "et demie" (half of it), "et quart", "1h30" (minutes after hours).
        void Flush()
        {
            if (lastUnit is { } unit)
            {
                if (fraction is { } part)
                    total += part * unit;
                else if (number is { } minutes && numberIsDigits && unit == 60)
                    total += minutes;
            }
            number = null;
            fraction = null;
            few = false;
        }
    }

    private static double? Unit(string token, int dayMinutes) => token switch
    {
        "minute" or "minutes" or "min" or "mn" or "mins" => 1,
        "heure" or "heures" or "h" or "hour" or "hours" or "hr" or "hrs" => 60,
        "jour" or "jours" or "journee" or "journees" or "day" or "days" => dayMinutes,
        "semaine" or "semaines" or "week" or "weeks" => 7 * dayMinutes,
        "mois" or "month" or "months" => 30 * dayMinutes,
        _ => null,
    };

    private static readonly Dictionary<string, double> Numbers = new(StringComparer.Ordinal)
    {
        ["un"] = 1, ["une"] = 1, ["a"] = 1, ["an"] = 1, ["one"] = 1,
        ["deux"] = 2, ["two"] = 2, ["trois"] = 3, ["three"] = 3, ["quatre"] = 4, ["four"] = 4,
        ["cinq"] = 5, ["five"] = 5, ["six"] = 6, ["sept"] = 7, ["seven"] = 7, ["huit"] = 8, ["eight"] = 8,
        ["neuf"] = 9, ["nine"] = 9, ["dix"] = 10, ["ten"] = 10, ["douze"] = 12, ["twelve"] = 12,
        ["quinze"] = 15, ["fifteen"] = 15, ["vingt"] = 20, ["twenty"] = 20, ["trente"] = 30, ["thirty"] = 30,
    };

    [GeneratedRegex(@"\d+(?:[.,]\d+)?|\p{L}+")]
    private static partial Regex TokenPattern();
}
