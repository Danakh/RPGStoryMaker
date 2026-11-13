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

    /// <summary>
    /// When the hero sees nothing: alone or with nobody seeing either, the hero's own note; when a companion sees (Darkvision),
    /// who sees and who does not — what the party sees comes through them.
    /// </summary>
    public LocalizedText Situation
    {
        get
        {
            var members = Members.ToList();
            if (members.Count == 1 || Hero.Ambient == LightLevel.Bright || Hero.InFightNow)
                return Hero.Situation;
            var blind = members.Where(m => m.Sees == LightLevel.Darkness).ToList();
            if (blind.Count == 0)
                return LocalizedText.Empty;
            if (blind.Count == members.Count)
                return LocalizedText.Create(l => l.Pick(
                    "Le groupe est dans les Ténèbres sans lumière ni Vision dans le noir : personne ne voit rien, décris seulement ce qu'ils entendent, sentent et touchent.",
                    "The party is in Darkness without light or Darkvision: nobody sees anything, only describe what they hear, smell and touch."));
            var seeing = members.Except(blind).ToList();
            return LocalizedText.Create(l => l.Pick(
                $"{Names(blind, l)} ne {(blind.Count > 1 ? "voient" : "voit")} rien (Ténèbres) ; {Names(seeing, l)} {(seeing.Count > 1 ? "voient" : "voit")} : ce que le groupe voit passe par {(seeing.Count > 1 ? "eux" : "lui")}, et un test qui demande la vue est fait par {(seeing.Count > 1 ? "l'un d'eux" : "lui")} (« {GmAction.ActorParameter} »).",
                $"{Names(blind, l)} {(blind.Count > 1 ? "see" : "sees")} nothing (Darkness); {Names(seeing, l)} {(seeing.Count > 1 ? "see" : "sees")}: what the party sees comes through {(seeing.Count > 1 ? "them" : "them")}, and a check that needs sight is made by {(seeing.Count > 1 ? "one of them" : "them")} (\"{GmAction.ActorParameter}\")."));
        }
    }

    private static string Names(IEnumerable<Srd521PlayerCharacter> members, Language l) => string.Join(l.Pick(" et ", " and "), members.Select(m => m.Name));

    /// <summary>The companions' sheets and the party's budget, then, where the place is not brightly lit, what each member sees.</summary>
    public LocalizedText Describe() => LocalizedText.Create(l =>
    {
        var parts = new List<string>();
        if (Hero.CompanionSheets(l) is { } sheets)
            parts.Add(sheets);
        if (Party.Followers.Count > 0)
            parts.Add(l.Pick("Accompagnants (PNJ qui suivent, joués par le moteur en combat) : ", "Followers (NPCs going along, played by the engine in fights): ")
                + string.Join(", ", Party.Followers.Select(f => f.Name + " (" + (f.Creature is { } c && Srd521GameRules.Instance.Catalog.Monsters.TryGetValue(c, out var creature)
                    ? l.Pick($"{creature.Name[l]}, combat aux côtés du groupe", $"{creature.Name[l]}, fights at the party's side")
                    : l.Pick("ne combat pas", "does not fight")) + ")")) + ".");
        var members = Members.ToList();
        if (members.Count > 1)
        {
            var watch = members.Select(m => (m.Name, Passive: m.Stats().PassivePerception)).MaxBy(m => m.Passive);
            parts.Add(l.Pick(
                $"Perception passive du groupe : {watch.Passive} ({watch.Name}). Tests faits ensemble (se faufiler, escalader, fouiller à plusieurs) : « {GmAction.ActorParameter} » = « {Rpg.Game.Rules.Party.GroupName(l)} ».",
                $"The party's Passive Perception: {watch.Passive} ({watch.Name}). Checks made together (sneaking, climbing, searching together): \"{GmAction.ActorParameter}\" = \"{Rpg.Game.Rules.Party.GroupName(l)}\"."));
        }
        if (members.Count > 1 && Hero.Ambient != LightLevel.Bright && !Hero.InFightNow)
            parts.Add(l.Pick("Vision du groupe : ", "The party's sight: ") + string.Join(" ; ", members.Select(m => $"{m.Name} {m.SightSummary(l)}")) + ".");
        return string.Join(Environment.NewLine, parts);
    });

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
