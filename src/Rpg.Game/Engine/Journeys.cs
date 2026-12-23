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

    /// <summary>
    /// The journeys the player may set out on from their map: to every place they know and a known way leads to, at each pace
    /// that makes a difference. Nothing is drawn: what the way holds stays unknown, and so do the places on it the player never
    /// heard of.
    /// </summary>
    public IReadOnlyList<JourneyOffer> Offers()
    {
        var world = Session.World;
        if (world.CurrentLocation is not { } here)
            return [];
        var offers = new List<JourneyOffer>();
        var routes = world.Routes(here);
        foreach (var place in world.Locations.Where(p => p.InGlossary && !p.Destroyed && p != here && p.Kind != Settings.LocationKind.Region))
        {
            if (!routes.TryGetValue(place.Id, out var stages))
                continue;
            var through = stages.SkipLast(1).Where(s => s.Place.InGlossary).Select(s => s.Place.Name).ToList();
            foreach (var pace in Paces)
            {
                var journey = PlanAlong(here, stages, PartyRules.Ride(pace));
                offers.Add(new JourneyOffer($"{place.Id}{PaceMark}{pace.Id}", place.Id, pace.Name,
                    journey.Elapsed > 0 ? GameTime.Duration(journey.Elapsed) : LocalizedText.Empty, pace.Effect, through));
                // A few steps, a way of unknown length or a crossing: no pace to choose.
                if (journey.OnTheRoad == 0)
                    break;
            }
        }
        return offers;
    }

    /// <summary>Between the place and the pace in the id of an offer (neither has it: both are slugs).</summary>
    private const char PaceMark = '@';

    /// <summary>
    /// The travel action the player asked for from the map (<see cref="GameEngine.TravelAsync"/>), while the GM answers it; null: none.
    /// The GM emits it, or tells what holds the character back: a prisoner does not leave because the map has a button.
    /// </summary>
    public GmAction? Asked { get; private set; }

    /// <summary>The player sets out on an offered journey: what they say, and what the GM is told before.</summary>
    /// <exception cref="LocalizedException">The journey is not offered (any more).</exception>
    public (string Input, string ForGm) Ask(string offerId)
    {
        var offer = Offers().FirstOrDefault(o => o.Id == offerId)
            ?? throw new LocalizedException("Ce voyage n'est plus possible d'ici.", "This journey is not possible from here any more.");
        var name = Session.World.LocationById(offer.To)!.Name;
        var pace = offer.Pace[Language];
        var arguments = new Dictionary<string, string> { ["to"] = name };
        if (Paces.Count > 1)
            arguments[WorldActions.PaceParameter] = pace;
        Asked = new GmAction(WorldActions.Travel, System.Text.Json.JsonSerializer.SerializeToElement(arguments));
        bool usual = offer.Pace == Paces[0].Name;
        var duration = offer.Duration[Language];
        return (
            Language.Pick($"Je me rends à {name}{(usual ? "" : $" ({pace})")}.", $"I travel to {name}{(usual ? "" : $" ({pace})")}."),
            $"{GmPrompts.EngineTag(Language)} " + Language.Pick(
                $"Le joueur part en voyage depuis sa carte{(duration.Length > 0 ? $" ({duration})" : "")} : {AskedAction}. Si rien ne retient le personnage, donne cette action telle quelle et raconte le départ",
                $"The player sets out from their map{(duration.Length > 0 ? $" ({duration})" : "")}: {AskedAction}. If nothing holds the character back, give this action as is and narrate the departure")
            + (Adventure is null ? "" : Language.Pick(" (ou change de scène si une sortie de la scène mène là)", " (or change scene if an exit of the scene leads there)"))
            + Language.Pick(" ; sinon, raconte ce qui l'empêche de partir.", "; otherwise, narrate what keeps them from leaving."));
    }

    /// <summary>The turn that asked for a journey is over, made or not.</summary>
    public void Forget() => Asked = null;

    /// <summary>The asked action as the GM writes it.</summary>
    private string AskedAction => $"{WorldActions.Travel} " + string.Join(", ", Asked!.Arguments.EnumerateObject().Select(p => $"{p.Name}: \"{p.Value.GetString()}\""));

    /// <summary>
    /// One-shot net: the player set out from the map and the answer neither moves the character nor asks for a roll or a fight.
    /// The GM may send it back unchanged when something holds them back.
    /// </summary>
    public string? Missed(GmResponse answer) =>
        Asked is null || Reader.Leaves(answer) || Reader.DerivedActions(answer).Any(a => Director.PlannedTypes.Contains(a.Type) || !WorldActions.Types.Contains(a.Type) && Catalog.Find(a.Type) is { Declared: false }) ? null
            : Language.Pick(
                $"le joueur est parti en voyage depuis sa carte, mais ta réponse ne déplace pas le personnage : ajoute l'action {AskedAction}. Si quelque chose l'empêche de partir, raconte-le et renvoie ta réponse telle quelle.",
                $"the player set out from their map, but your answer does not move the character: add the action {AskedAction}. If something keeps them from leaving, narrate it and send your answer again unchanged.");

    /// <summary>The party goes: what the way took and cost, then what happened on it, for the player and the GM.</summary>
    public IReadOnlyList<LocalizedText> Make(Trip trip) => [.. Travel(trip.Way), .. TravelEvents(trip.Way, trip.Events, trip.Destination)];

    /// <summary>The journey of a travel action, planned along the known way from the current place (before the move).</summary>
    private Journey? PlanJourney(GmAction action)
    {
        if (Session.World.CurrentLocation is not { } here || action.GetText("to") is not { } to || Session.World.FindLocation(to) is not { } target
            || Session.World.Route(here, target) is not { } stages)
            return null;
        return PlanAlong(here, stages, PaceOf(action));
    }

    private Journey PlanAlong(Location here, IReadOnlyList<(Location Place, string Travel)> stages, TravelPace pace)
    {
        var terrains = new List<string?>();
        var from = here;
        foreach (var (place, _) in stages)
        {
            terrains.Add(Session.World.TerrainBetween(from, place));
            from = place;
        }
        return Journey.Plan(stages, pace, terrains, Rules.Terrains, Paces, here) with { Departure = Session.Story.Time };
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
