using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Engine;

/// <summary>A move about to be made, once the dice said what the way holds: an encounter stops the party at its stage.</summary>
/// <param name="Move">The action to apply: the GM's, or the move to the stage where the encounter waits.</param>
/// <param name="Way">The way the party really covers.</param>
/// <param name="Events">What happens on the way (<see cref="IPartyRules.TravelEvents"/>).</param>
/// <param name="Ambush">The one that stops the journey, if any.</param>
/// <param name="Destination">Where the party was going, when it stops before.</param>
internal sealed record Trip(GmAction Move, Journey Way, IReadOnlyList<TravelEvent> Events, TravelEvent? Ambush, string? Destination);

/// <summary>
/// Journeys: planned along the known way before the character moves, then made — what they cost, what happens on the way, when
/// the party arrives.
/// </summary>
internal sealed class Journeys(GameEngine engine) : EnginePart(engine)
{
    /// <summary>The system's travel paces (<see cref="IGameRules.TravelPaces"/>), the first being the default, then the party's own.</summary>
    public IReadOnlyList<TravelPace> Paces { get; } =
        [.. engine.Rules.TravelPaces.Count > 0 ? engine.Rules.TravelPaces : [TravelPace.Normal], .. engine.PartyRules.TravelPaces];

    /// <summary>
    /// The journey a move of the character is, planned from the known way before they move along it; null when the action moves
    /// nobody, or takes no way. What the way holds is drawn now.
    /// </summary>
    public Trip? Plan(GmAction action)
    {
        var journey = action.Type == WorldActions.Travel ? PlanJourney(action) : action.Type == WorldActions.ChangeLocation ? PlanLeap(action) : null;
        if (journey is null)
            return null;
        IReadOnlyList<TravelEvent> events = journey.Elapsed == 0 ? [] : PartyRules.TravelEvents(journey, Random);
        // A party that lost its way takes longer on that stage.
        foreach (var lost in events.Where(e => e.Delay > 0))
            journey = journey.Delayed(lost.Stage, lost.Delay);
        var ambush = events.FirstOrDefault(e => e.Halts);
        if (ambush is null || ambush.Stage >= journey.Stages.Count - 1)
            return new Trip(action, journey, events, ambush, null);
        var destination = journey.Stages[^1].Place;
        journey = journey.Until(ambush.Stage);
        return new Trip(WorldActions.TravelTo(action, journey.Stages[^1].Place), journey, events, ambush, destination);
    }

    /// <summary>The party goes: what the way took and cost, then what happened on it, for the player and the GM.</summary>
    public IReadOnlyList<LocalizedText> Make(Trip trip) => [.. Travel(trip.Way), .. TravelEvents(trip.Way, trip.Events, trip.Destination)];

    /// <summary>The journey of a travel action, planned along the known way from the current place (before the move).</summary>
    private Journey? PlanJourney(GmAction action)
    {
        if (Session.World.CurrentLocation is not { } here || action.GetText("to") is not { } to || Session.World.FindLocation(to) is not { } target
            || Session.World.Route(here, target) is not { } stages)
            return null;
        var terrains = new List<string?>();
        var from = here;
        foreach (var (place, _) in stages)
        {
            terrains.Add(Session.World.TerrainBetween(from, place));
            from = place;
        }
        return Journey.Plan(stages, PaceOf(action), terrains, Rules.Terrains, Paces, here) with { Departure = Session.Story.Time };
    }

    /// <summary>The pace of a travel action as the party goes (riding its mounts: <see cref="IPartyRules.Ride"/>).</summary>
    private TravelPace PaceOf(GmAction action) => PartyRules.Ride(WorldActions.PaceOf(action, Paces) ?? Paces[0]);

    /// <summary>
    /// The journey of a change_location to a place no known way leads to, when the GM gives how long the way takes
    /// (<see cref="WorldActions.LeapTravel"/>): one stage at the system's first pace, across the land of the place reached.
    /// </summary>
    private Journey? PlanLeap(GmAction action)
    {
        var world = Session.World;
        if (WorldActions.LeapTravel(action, world) is not { } travel || WorldActions.Validate(action, world, terrains: Rules.Terrains) is not null)
            return null;
        var name = action.GetText("location")!;
        var target = WorldActions.Destination(action, world);
        var terrain = target is not null ? world.TerrainOf(target) : WorldActions.TerrainOf(action, Rules.Terrains, out _);
        var stage = target ?? new Location { Id = "", Name = name, Description = "" };
        return Journey.Plan([(stage, travel)], PaceOf(action), [terrain], Rules.Terrains, Paces) with { Departure = Session.Story.Time };
    }

    /// <summary>
    /// What happened on the way (<see cref="IPartyRules.TravelEvents"/>), for the player and the GM: each event with the
    /// stage it happened on, and the journey cut short by an encounter (<paramref name="destination"/>: where it was going).
    /// </summary>
    private List<LocalizedText> TravelEvents(Journey journey, IReadOnlyList<TravelEvent> events, string? destination)
    {
        var lines = new List<LocalizedText>();
        foreach (var happened in events.Where(e => e.Stage < journey.Stages.Count))
        {
            var stage = journey.Stages[happened.Stage].Place;
            lines.Add(LocalizedText.Create(l => l.Pick($"En chemin vers {stage} : ", $"On the way to {stage}: ") + happened.Description[l]));
            Log(new TravelEventHappened(stage, happened.Description, happened.Encounter.Count > 0));
        }
        if (destination is not null)
            lines.Add(LocalizedText.Create(l => l.Pick(
                $"Le voyage s'arrête ici, avant {destination} : il reprendra après la rencontre (nouvelle action travel).",
                $"The journey stops here, short of {destination}: it resumes after the encounter (a new travel action).")));
        return lines;
    }

    /// <summary>
    /// The character made <paramref name="journey"/>: what it is (duration, pace), what it cost the party (the rule system's
    /// nights of rest, fatigue), then the clock moves. Returns the lines for the player and the GM.
    /// </summary>
    private List<LocalizedText> Travel(Journey journey)
    {
        var lines = new List<LocalizedText>();
        if (journey.Describe() is { } text && text[Language].Length > 0)
            lines.Add(text);
        if (journey.Elapsed == 0)
            return lines;
        if (PartyRules.Travel(journey, Random) is { } cost && cost[Language].Length > 0)
            lines.Add(cost);
        Sync();
        long arrival = Session.Story.Time + journey.Elapsed;
        lines.Add(LocalizedText.Create(l => l.Pick("Arrivée : ", "Arrival: ") + GameTime.Describe(arrival)[l] + "."));
        if (Clock.PassTime(journey.Elapsed) is { } ended && ended != LocalizedText.Empty)
            lines.Add(ended);
        return lines;
    }
}
