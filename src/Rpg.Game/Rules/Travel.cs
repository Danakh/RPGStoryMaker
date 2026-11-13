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
/// A kind of land of the rule system (<see cref="IGameRules.Terrains"/>: forest, road, marsh, underground…), named by the
/// content on its places and links (<see cref="Settings.SettingLocation.Terrain"/>). The system decides what happens there on
/// a journey (<see cref="IPlayerCharacter.TravelEvents"/>).
/// </summary>
/// <param name="Id">The id the content writes ("forest").</param>
/// <param name="Outdoors">Under the sky: a place of this terrain is lit by the hour of the day (<see cref="IGameRules.AmbientLight"/>).</param>
public sealed record Terrain(string Id, LocalizedText Name, bool Outdoors = true)
{
    /// <summary>
    /// Id of the fastest <see cref="TravelPace"/> this land allows (SRD "Travel Terrain": Slow in a swamp); null: any. A
    /// journey's stage across it at a faster pace goes at this one (<see cref="JourneyStage.Pace"/>).
    /// </summary>
    public string? MaxPace { get; init; }

    /// <summary>What the GM must know of this land (difficulties of foraging, finding one's way…); shown with the current place.</summary>
    public LocalizedText Guidance { get; init; } = LocalizedText.Empty;
}

/// <summary>One stage of a journey: the place reached, the time on the road to it at the journey's pace and the land crossed.</summary>
/// <param name="Minutes">Minutes on the road (0 when the link gives no duration).</param>
/// <param name="Terrain">Id of the <see cref="Rules.Terrain"/> crossed; null when the content does not say.</param>
public sealed record JourneyStage(string PlaceId, string Place, int Minutes, string? Terrain)
{
    /// <summary>The pace on this stage: the journey's, or slower when the land allows no faster (<see cref="Rules.Terrain.MaxPace"/>); null: the journey's.</summary>
    public TravelPace? Pace { get; init; }
}

/// <summary>
/// Something that happens on a journey (<see cref="IPlayerCharacter.TravelEvents"/>), during the stage of index
/// <paramref name="Stage"/>: a discovery or a sign the GM narrates (<paramref name="Description"/> alone), or an encounter —
/// <paramref name="Encounter"/> holds the system's actions starting it (one per group of foes, like a planned fight); the
/// journey then stops at that stage and the fight is played.
/// </summary>
public sealed record TravelEvent(int Stage, LocalizedText Description, IReadOnlyList<GmAction> Encounter)
{
    public TravelEvent(int stage, LocalizedText description) : this(stage, description, [])
    {
    }

    /// <summary>
    /// The journey stops at this stage without a fight (creatures that stop to talk, a way blocked): the GM narrates it and
    /// the player decides what comes next. Always true with an <see cref="Encounter"/>.
    /// </summary>
    public bool Halts
    {
        get => field || Encounter.Count > 0;
        init;
    }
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
    /// <summary>The stages in order, each with its time on the road and the land crossed.</summary>
    public IReadOnlyList<JourneyStage> Stages { get; init; } = [];

    /// <summary>The same journey stopped once the stage of index <paramref name="stage"/> is done (an encounter on the way).</summary>
    public Journey Until(int stage)
    {
        var kept = Stages.Take(stage + 1).ToList();
        return Build(Pace, kept, Unknown.Where(name => kept.Any(s => s.Place == name)).ToList());
    }

    /// <summary>Minutes on the road, all days together.</summary>
    public int OnTheRoad => Days.Sum();

    /// <summary>Nights spent on the way.</summary>
    public int Nights => Math.Max(0, Days.Count - 1);

    /// <summary>
    /// The journey along <paramref name="stages"/> (from <see cref="WorldState.Route"/>) at <paramref name="pace"/>; a day of
    /// travel written on a link ("une journée de marche") is <see cref="GameTime.TravelDayMinutes"/> on the road.
    /// </summary>
    /// <param name="terrains">The land crossed by each stage (<see cref="WorldState.TerrainBetween"/>), in order; null when unknown.</param>
    /// <param name="lands">The system's terrains (<see cref="IGameRules.Terrains"/>), for the pace each allows (<see cref="Terrain.MaxPace"/>).</param>
    /// <param name="paces">The paces the <see cref="Terrain.MaxPace"/> ids name.</param>
    public static Journey Plan(IReadOnlyList<(Location Place, string Travel)> stages, TravelPace pace, IReadOnlyList<string?>? terrains = null,
        IReadOnlyList<Terrain>? lands = null, IReadOnlyList<TravelPace>? paces = null)
    {
        var unknown = new List<string>();
        var planned = new List<JourneyStage>();
        for (int i = 0; i < stages.Count; i++)
        {
            var (place, travel) = stages[i];
            int? minutes = GameTime.Parse(travel, GameTime.TravelDayMinutes);
            if (minutes is null)
                unknown.Add(place.Name);
            var terrain = terrains?.ElementAtOrDefault(i);
            var stagePace = PaceAcross(pace, lands?.FirstOrDefault(t => t.Id == terrain), paces);
            planned.Add(new JourneyStage(place.Id, place.Name, (int)Math.Round((minutes ?? 0) * stagePace.TimeFactor), terrain) { Pace = stagePace });
        }
        return Build(pace, planned, unknown);
    }

    /// <summary><paramref name="pace"/>, or the land's fastest pace when that one is slower (a longer time on the road).</summary>
    public static TravelPace PaceAcross(TravelPace pace, Terrain? land, IReadOnlyList<TravelPace>? paces) =>
        land?.MaxPace is { } id && paces?.FirstOrDefault(p => p.Id == id) is { } limit && limit.TimeFactor > pace.TimeFactor ? limit : pace;

    /// <summary>The pace on <paramref name="stage"/>.</summary>
    public TravelPace PaceOf(JourneyStage stage) => stage.Pace ?? Pace;

    private static Journey Build(TravelPace pace, IReadOnlyList<JourneyStage> stages, IReadOnlyList<string> unknown)
    {
        int total = stages.Sum(s => s.Minutes);
        int perDay = Math.Max(60, pace.HoursPerDay * 60);
        var days = new List<int>();
        for (int left = total; left > 0; left -= perDay)
            days.Add(Math.Min(left, perDay));
        int elapsed = days.Count == 0 ? 0 : (days.Count - 1) * GameTime.MinutesPerDay + days[^1];
        return new Journey(pace, days, elapsed, unknown) { Stages = stages };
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
        foreach (var slowed in Stages.Where(s => s.Pace is { } p && p.Id != Pace.Id).GroupBy(s => s.Pace!.Id))
        {
            var places = string.Join(", ", slowed.Select(s => s.Place));
            var name = slowed.First().Pace!.Name[l];
            text += l.Pick($" Le terrain impose l'{name} jusqu'à : {places}.", $" The land allows only a {name} to: {places}.");
        }
        if (Pace.Effect[l].Length > 0)
            text += " " + Pace.Effect[l];
        return text;
    });
}
