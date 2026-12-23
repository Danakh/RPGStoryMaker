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
    /// <summary>
    /// Minutes at the start of each day of the journey that cover twice the road (riding mounts: SRD "Travel Pace", twice the
    /// distance for 1 hour, then the mounts need a rest); 0 on foot. Set by <see cref="IPartyRules.Ride"/>.
    /// </summary>
    public int GallopMinutes { get; init; }

    /// <summary>
    /// Time aboard compared with the durations written on the links crossed aboard a vessel (<see cref="Terrain.Aboard"/>): the
    /// vessel the party sails changes it (0.5 = a vessel twice as fast as the one the content writes for). Set by
    /// <see cref="IPartyRules.Ride"/>; 1 by default.
    /// </summary>
    public double AboardFactor { get; init; } = 1;

    /// <summary>The vessel the party sails on stages aboard ("drakkar"), shown with the journey; empty when none of its own.</summary>
    public LocalizedText Vessel { get; init; } = LocalizedText.Empty;

    /// <summary>The pace of a system that has only one: link durations as written, 8 hours a day.</summary>
    public static TravelPace Normal { get; } = new("normal", new("allure normale", "normal pace"), 1, 8, LocalizedText.Empty);
}

/// <summary>
/// A kind of land of the rule system (<see cref="IGameRules.Terrains"/>: forest, road, marsh, underground…), named by the
/// content on its places and links (<see cref="Settings.SettingLocation.Terrain"/>). The system decides what happens there on
/// a journey (<see cref="IPartyRules.TravelEvents"/>).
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

    /// <summary>
    /// Crossed aboard a vessel (SRD "Waterborne": no travel pace, the vessel's speed): a stage across it takes the time written
    /// on the link whatever the pace, a day written there being a whole day — a crewed ship sails day and night.
    /// </summary>
    public bool Aboard { get; init; }

    /// <summary>The color of this land on the player's map (CSS, "#7a9a5b"); null: left blank.</summary>
    public string? Color { get; init; }
}

/// <summary>
/// A journey the player may set out on from the map (<see cref="GameEngine.JourneyOffers"/>), planned as the engine would count
/// it, without what may happen on the way.
/// </summary>
/// <param name="Id">What to send back to <see cref="GameEngine.TravelAsync"/>.</param>
/// <param name="To">Id of the place.</param>
/// <param name="Pace">The pace, in the system's words.</param>
/// <param name="Duration">How long it takes, nights included; empty when no way says.</param>
/// <param name="Effect">What the pace changes on the way; empty when nothing.</param>
/// <param name="Through">Names of the known places on the way, the destination apart.</param>
public sealed record JourneyOffer(string Id, string To, LocalizedText Pace, LocalizedText Duration, LocalizedText Effect, IReadOnlyList<string> Through);

/// <summary>One stage of a journey: the place reached, the time on the road to it at the journey's pace and the land crossed.</summary>
/// <param name="Minutes">Minutes on the road (0 when the link gives no duration).</param>
/// <param name="Terrain">Id of the <see cref="Rules.Terrain"/> crossed; null when the content does not say.</param>
public sealed record JourneyStage(string PlaceId, string Place, int Minutes, string? Terrain)
{
    /// <summary>The pace on this stage: the journey's, or slower when the land allows no faster (<see cref="Rules.Terrain.MaxPace"/>); null: the journey's.</summary>
    public TravelPace? Pace { get; init; }

    /// <summary>The place reached had been visited before setting out: the way to it is known (nobody gets lost there).</summary>
    public bool Known { get; init; }

    /// <summary>Crossed aboard a vessel (<see cref="Rules.Terrain.Aboard"/>): no pace, day and night.</summary>
    public bool Aboard { get; init; }

    /// <summary>Minutes between the departure and the start of this stage (nights included).</summary>
    public int Start { get; init; }
}

/// <summary>
/// Something that happens on a journey (<see cref="IPartyRules.TravelEvents"/>), during the stage of index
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

    /// <summary>Minutes this stage takes beyond the planned time (the party lost its way); 0 when none.</summary>
    public int Delay { get; init; }
}

/// <summary>
/// A journey of the travel action (<see cref="GameMaster.WorldActions.Travel"/>), planned by the engine from the durations of
/// the known links (<see cref="LocationLink.Travel"/>, read with <see cref="GameTime.Parse"/>) and the pace. The rule system
/// applies what it costs (<see cref="IPartyRules.Travel"/>: nights of rest, the fatigue of a forced march…); the engine
/// moves the clock by <see cref="Elapsed"/>.
/// </summary>
/// <param name="Days">Minutes on the road each day of the journey, in order (several days: a night of rest between two).</param>
/// <param name="Elapsed">Minutes between departure and arrival, nights included.</param>
/// <param name="Unknown">Stages whose link gives no duration (counted as nothing).</param>
public sealed record Journey(TravelPace Pace, IReadOnlyList<int> Days, int Elapsed, IReadOnlyList<string> Unknown)
{
    /// <summary>The stages in order, each with its time on the road and the land crossed.</summary>
    public IReadOnlyList<JourneyStage> Stages { get; init; } = [];

    /// <summary>The game time of the departure (<see cref="Story.StoryState.Time"/>), set by the engine: the hour of each stage; null when unknown.</summary>
    public long? Departure { get; init; }

    /// <summary>The same journey stopped once the stage of index <paramref name="stage"/> is done (an encounter on the way).</summary>
    public Journey Until(int stage)
    {
        var kept = Stages.Take(stage + 1).ToList();
        return Build(Pace, kept, Unknown.Where(name => kept.Any(s => s.Place == name)).ToList()) with { Departure = Departure };
    }

    /// <summary>The same journey with <paramref name="minutes"/> more on the stage of index <paramref name="stage"/> (lost on the way).</summary>
    public Journey Delayed(int stage, int minutes)
    {
        if (minutes <= 0 || stage < 0 || stage >= Stages.Count)
            return this;
        var stages = Stages.Select((s, i) => i == stage ? s with { Minutes = s.Minutes + minutes } : s).ToList();
        return Build(Pace, stages, Unknown) with { Departure = Departure };
    }

    /// <summary>The game time <paramref name="minutes"/> after the start of the stage of index <paramref name="stage"/>; null when the departure is unknown.</summary>
    public long? ClockAt(int stage, int minutes) =>
        Departure + (stage >= 0 && stage < Stages.Count ? Stages[stage].Start : Elapsed) + Math.Max(0, minutes);

    /// <summary>Minutes on the road, all days together (aboard a vessel not counted).</summary>
    public int OnTheRoad => Days.Sum();

    /// <summary>Nights spent on the way (on the road or aboard).</summary>
    public int Nights => Elapsed / GameTime.MinutesPerDay;

    /// <summary>
    /// The journey along <paramref name="stages"/> (from <see cref="WorldState.Route"/>) at <paramref name="pace"/>; a day of
    /// travel written on a link ("une journée de marche") is <see cref="GameTime.TravelDayMinutes"/> on the road.
    /// </summary>
    /// <param name="terrains">The land crossed by each stage (<see cref="WorldState.TerrainBetween"/>), in order; null when unknown.</param>
    /// <param name="lands">The system's terrains (<see cref="IGameRules.Terrains"/>), for the pace each allows (<see cref="Terrain.MaxPace"/>).</param>
    /// <param name="paces">The paces the <see cref="Terrain.MaxPace"/> ids name.</param>
    /// <param name="from">Where the journey starts; null when unknown.</param>
    public static Journey Plan(IReadOnlyList<(Location Place, string Travel)> stages, TravelPace pace, IReadOnlyList<string?>? terrains = null,
        IReadOnlyList<Terrain>? lands = null, IReadOnlyList<TravelPace>? paces = null, Location? from = null)
    {
        var unknown = new List<string>();
        var planned = new List<JourneyStage>();
        for (int i = 0; i < stages.Count; i++)
        {
            var (place, travel) = stages[i];
            var terrain = terrains?.ElementAtOrDefault(i);
            var land = lands?.FirstOrDefault(t => t.Id == terrain);
            bool aboard = land?.Aboard == true;
            // Aboard, a day written on the link is a whole day of sailing; on foot, a day on the road.
            int? minutes = GameTime.Parse(travel, aboard ? GameTime.MinutesPerDay : GameTime.TravelDayMinutes);
            // Between a place and the one containing it (the inn and its town), no time is written because there is none to speak of.
            if (minutes is null && !(travel.Length == 0 && Nested(i == 0 ? from : stages[i - 1].Place, place)))
                unknown.Add(place.Name);
            var stagePace = aboard ? pace : PaceAcross(pace, land, paces);
            planned.Add(new JourneyStage(place.Id, place.Name, (int)Math.Round((minutes ?? 0) * (aboard ? pace.AboardFactor : stagePace.TimeFactor)), terrain)
            {
                Pace = aboard ? null : stagePace,
                Known = place.Visited && place.Id.Length > 0,
                Aboard = aboard,
            });
        }
        return Build(pace, planned, unknown);
    }

    /// <summary>Whether one place is inside the other, a region apart (an area, not a place one steps out of).</summary>
    private static bool Nested(Location? one, Location other) => one is not null
        && (one.ParentId == other.Id && other.Kind != Settings.LocationKind.Region || other.ParentId == one.Id && one.Kind != Settings.LocationKind.Region);

    /// <summary><paramref name="pace"/>, or the land's fastest pace when that one is slower (a longer time on the road).</summary>
    public static TravelPace PaceAcross(TravelPace pace, Terrain? land, IReadOnlyList<TravelPace>? paces) =>
        land?.MaxPace is { } id && paces?.FirstOrDefault(p => p.Id == id) is { } limit && limit.TimeFactor > pace.TimeFactor ? limit : pace;

    /// <summary>The pace on <paramref name="stage"/>.</summary>
    public TravelPace PaceOf(JourneyStage stage) => stage.Pace ?? Pace;

    /// <summary>
    /// Walks the stages on the clock: on the road, <see cref="TravelPace.HoursPerDay"/> hours a day (the first
    /// <see cref="TravelPace.GallopMinutes"/> of each day cover twice the road), a night between two days; aboard a vessel,
    /// day and night, the next day on the road starting on landing.
    /// </summary>
    private static Journey Build(TravelPace pace, IReadOnlyList<JourneyStage> stages, IReadOnlyList<string> unknown)
    {
        int perDay = Math.Max(60, pace.HoursPerDay * 60);
        int gallop = Math.Clamp(pace.GallopMinutes, 0, perDay);
        var days = new List<int>();
        var timed = new List<JourneyStage>();
        int position = 0, dayStart = 0, today = 0, galloped = 0;
        void CloseDay()
        {
            days.Add(today);
            dayStart += GameTime.MinutesPerDay;
            position = dayStart;
            today = 0;
            galloped = 0;
        }
        foreach (var stage in stages)
        {
            if (stage.Aboard)
            {
                if (today > 0)
                    days.Add(today);
                timed.Add(stage with { Start = position });
                position += stage.Minutes;
                dayStart = position;
                today = galloped = 0;
                continue;
            }
            if (today >= perDay && stage.Minutes > 0)
                CloseDay();
            timed.Add(stage with { Start = position });
            // The road left, in minutes at the pace; galloping covers two of them per minute.
            int road = stage.Minutes;
            while (road > 0)
            {
                if (today >= perDay)
                    CloseDay();
                int take;
                if (galloped < gallop)
                {
                    take = Math.Min(gallop - galloped, (road + 1) / 2);
                    galloped += take;
                    road -= Math.Min(road, take * 2);
                }
                else
                {
                    take = Math.Min(road, perDay - today);
                    road -= take;
                }
                today += take;
                position += take;
            }
        }
        if (today > 0)
            days.Add(today);
        return new Journey(pace, days, position, unknown) { Stages = timed };
    }

    /// <summary>
    /// For the player and the GM: "Voyage, allure normale : 2 jours (16 h de route, 1 nuit en chemin)", with the stages whose
    /// duration is unknown; empty when nothing is known.
    /// </summary>
    public LocalizedText Describe() => LocalizedText.Create(l =>
    {
        if (Elapsed == 0)
            return Unknown.Count == 0 ? "" : l.Pick($"Durée du trajet inconnue (jusqu'à {string.Join(", ", Unknown)}).",
                $"Unknown travel time (to {string.Join(", ", Unknown)}).");
        bool afloat = Stages.Any(s => s.Aboard && s.Minutes > 0);
        var road = OnTheRoad > 0 ? GameTime.Duration(OnTheRoad)[l] + l.Pick(" de route", " on the road") : "";
        var vessel = Pace.Vessel[l].Length > 0 ? $" ({Pace.Vessel[l]})" : "";
        var aboard = afloat ? GameTime.Duration(Stages.Where(s => s.Aboard).Sum(s => s.Minutes))[l] + l.Pick(" à bord", " aboard") + vessel : "";
        var parts = string.Join(", ", new[] { road, aboard }.Where(p => p.Length > 0));
        var text = (OnTheRoad > 0 ? l.Pick($"Voyage, {Pace.Name[l]} : ", $"Journey, {Pace.Name[l]}: ") : l.Pick("Voyage : ", "Journey: "))
            + (Nights == 0 && !afloat ? parts
                : Nights == 0 ? GameTime.Duration(Elapsed)[l] + $" ({parts})"
                : GameTime.Duration(Elapsed)[l] + l.Pick($" ({parts}, {Nights} nuit(s) en chemin)", $" ({parts}, {Nights} night(s) on the way)"))
            + ".";
        if (Pace.GallopMinutes > 0 && OnTheRoad > 0)
            text += l.Pick($" Montures au galop la première heure de chaque jour (double distance).", $" Mounts at a gallop the first hour of each day (twice the distance).");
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
