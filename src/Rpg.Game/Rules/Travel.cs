using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// A travel pace of the rule system (<see cref="IGameRules.TravelPaces"/>), chosen by the GM with the travel action.
/// </summary>
/// <param name="Id">Stable id ("normal", "fast"…).</param>
/// <param name="Name">The value the GM gives, in the system's official terms ("allure rapide" / "fast pace").</param>
/// <param name="TimeFactor">Time on the road compared with the durations written on the links (given at a normal pace): 0.75 =
/// a quarter faster.</param>
/// <param name="HoursPerDay">Hours on the road per day; the rest of the day (night) is spent resting.</param>
/// <param name="Effect">What the pace changes on the way, for the GM (e.g. Disadvantage on Perception); empty when nothing.</param>
public sealed record TravelPace(string Id, LocalizedText Name, double TimeFactor, int HoursPerDay, LocalizedText Effect)
{
    /// <summary>The pace of a system that has only one: link durations as written, 8 hours a day.</summary>
    public static TravelPace Normal { get; } = new("normal", new("allure normale", "normal pace"), 1, 8, LocalizedText.Empty);
}

/// <summary>
/// A journey of the travel action (<see cref="GameMaster.WorldActions.Travel"/>), planned by the engine from the durations of
/// the known links (<see cref="LocationLink.Travel"/>, read with <see cref="GameTime.Parse"/>) and the pace. The rule system
/// applies what it costs (<see cref="IPlayerCharacter.Travel"/>: nights of rest, the fatigue of a forced march…); the engine
/// moves the clock by <see cref="Elapsed"/>.
/// </summary>
/// <param name="Days">Minutes on the road each day of the journey, in order (several days: a night of rest between two).</param>
/// <param name="Elapsed">Minutes between departure and arrival, nights included.</param>
/// <param name="Unknown">Stages whose link gives no duration (counted as nothing).</param>
public sealed record Journey(TravelPace Pace, IReadOnlyList<int> Days, int Elapsed, IReadOnlyList<string> Unknown)
{
    /// <summary>Minutes on the road, all days together.</summary>
    public int OnTheRoad => Days.Sum();

    /// <summary>Nights spent on the way.</summary>
    public int Nights => Math.Max(0, Days.Count - 1);

    /// <summary>
    /// The journey along <paramref name="stages"/> (from <see cref="WorldState.Route"/>) at <paramref name="pace"/>; a day of
    /// travel written on a link ("une journée de marche") is <see cref="GameTime.TravelDayMinutes"/> on the road.
    /// </summary>
    public static Journey Plan(IReadOnlyList<(Location Place, string Travel)> stages, TravelPace pace)
    {
        double road = 0;
        var unknown = new List<string>();
        foreach (var (place, travel) in stages)
        {
            if (GameTime.Parse(travel, GameTime.TravelDayMinutes) is { } minutes)
                road += minutes;
            else
                unknown.Add(place.Name);
        }
        int total = (int)Math.Round(road * pace.TimeFactor);
        int perDay = Math.Max(60, pace.HoursPerDay * 60);
        var days = new List<int>();
        for (int left = total; left > 0; left -= perDay)
            days.Add(Math.Min(left, perDay));
        int elapsed = days.Count == 0 ? 0 : (days.Count - 1) * GameTime.MinutesPerDay + days[^1];
        return new Journey(pace, days, elapsed, unknown);
    }

    /// <summary>
    /// For the player and the GM: "Voyage, allure normale : 2 jours (16 h de route, 1 nuit en chemin)", with the stages whose
    /// duration is unknown; empty when nothing is known.
    /// </summary>
    public LocalizedText Describe() => LocalizedText.Create(l =>
    {
        if (Days.Count == 0)
            return Unknown.Count == 0 ? "" : l.Pick($"Durée du trajet inconnue (jusqu'à {string.Join(", ", Unknown)}).",
                $"Unknown travel time (to {string.Join(", ", Unknown)}).");
        var text = l.Pick($"Voyage, {Pace.Name[l]} : ", $"Journey, {Pace.Name[l]}: ")
            + (Days.Count == 1 ? GameTime.Duration(OnTheRoad)[l] + l.Pick(" de route", " on the road")
                : GameTime.Duration(Elapsed)[l] + l.Pick($" ({GameTime.Duration(OnTheRoad)[l]} de route, {Nights} nuit(s) en chemin)",
                    $" ({GameTime.Duration(OnTheRoad)[l]} on the road, {Nights} night(s) on the way)"))
            + ".";
        if (Unknown.Count > 0)
            text += l.Pick($" Durée inconnue jusqu'à : {string.Join(", ", Unknown)}.", $" Unknown time to: {string.Join(", ", Unknown)}.");
        if (Pace.Effect[l].Length > 0)
            text += " " + Pace.Effect[l];
        return text;
    });
}
