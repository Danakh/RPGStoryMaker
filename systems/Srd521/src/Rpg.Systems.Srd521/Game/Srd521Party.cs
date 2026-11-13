using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The SRD party (<see cref="IPartyRules"/>): the hero and their companions are linked (each sees with the others' lights,
/// rests, travels and fights with them), the followers go along. Built by <see cref="Srd521GameRules.Party"/>.
/// </summary>
public sealed class Srd521Party : IPartyRules
{
    public Srd521Party(Party party)
    {
        Party = party;
        Hero = party.Hero.Character as Srd521PlayerCharacter
            ?? throw new ArgumentException("The hero is not an SRD 5.2.1 character.", nameof(party));
        Hero.JoinParty(party);
    }

    public Party Party { get; }

    /// <summary>The hero's sheet, through which the party's rules are applied.</summary>
    public Srd521PlayerCharacter Hero { get; }

    /// <summary>The living members' sheets, the hero first.</summary>
    public IEnumerable<Srd521PlayerCharacter> Members => Party.Living.Select(m => (Srd521PlayerCharacter)m.Character);

    public LocalizedText Perceive(Surroundings surroundings)
    {
        // Companions are where the character is (what they notice is not told).
        foreach (var companion in Members.Skip(1))
            companion.Perceive(surroundings);
        return Hero.Perceive(surroundings);
    }

    public IReadOnlyList<LocalizedText> SuggestedInputs => Hero.SuggestedInputs;

    public LocalizedText Situation => Hero.Situation;

    public LocalizedText Describe() => LocalizedText.Create(l => Hero.CompanionSheets(l) ?? "");

    public LocalizedText? MissedIntent(string playerInput, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining) =>
        Hero.MissedIntent(playerInput, actions, remaining);

    public LocalizedText? Downtime() => Hero.Downtime();

    public LocalizedText Travel(Journey journey, IRandomSource random) => Hero.Travel(journey, random);

    public IReadOnlyList<TravelEvent> TravelEvents(Journey journey, IRandomSource random) => Hero.TravelEvents(journey, random);

    public TravelPace Ride(TravelPace pace) => Hero.Ride(pace);

    public LocalizedText TimePasses(int minutes, bool uncertain = false) => Hero.TimePasses(minutes, uncertain);

    public IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random, JsonElement? survivors = null) =>
        Hero.StartEncounter(actions, random, survivors);

    public IEncounter LoadEncounter(JsonElement state, IRandomSource random) => Hero.LoadEncounter(state, random);
}
