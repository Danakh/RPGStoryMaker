using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The SRD party (<see cref="IPartyRules"/>): the hero and their companions, linked (each member's <see cref="Srd521PlayerCharacter.Group"/>
/// is this party: they see with each other's lights, heal each other, rest, travel and fight together), and the followers who go
/// along. Built by <see cref="Srd521GameRules.Party"/>; a character outside any game party is alone in one of its own. What
/// concerns the party as a whole (time, journeys, rests shared, experience shared, the companions in fights, the budget of an
/// improvised fight) lives here; what concerns one sheet stays in <see cref="Srd521PlayerCharacter"/>.
/// </summary>
public sealed partial class Srd521Party : IPartyRules
{
    private readonly List<(PartyMember Member, Srd521PlayerCharacter Character)> _companions;

    public Srd521Party(Party party)
    {
        Party = party;
        Hero = party.Hero.Character as Srd521PlayerCharacter
            ?? throw new ArgumentException("The hero is not an SRD 5.2.1 character.", nameof(party));
        _companions = party.Companions.Where(c => !c.Character.IsDead).Select(c => (c, c.Character as Srd521PlayerCharacter
            ?? throw new ArgumentException($"Companion {c.Id} is not an SRD 5.2.1 character.", nameof(party)))).ToList();
        foreach (var member in Sheets)
            member.JoinGroup(this);
        DropOrphanedSpells();
    }

    /// <summary>A character alone (no companion, no follower).</summary>
    public static Srd521Party Alone(Srd521PlayerCharacter character) => new(new Party(character));

    public Party Party { get; }

    /// <summary>The hero's sheet.</summary>
    public Srd521PlayerCharacter Hero { get; }

    /// <summary>The members linked when the party was built (the hero first), dead ones since included.</summary>
    internal IReadOnlyList<Srd521PlayerCharacter> Sheets => [Hero, .. _companions.Select(c => c.Character)];

    /// <summary>The living members' sheets, the hero first.</summary>
    public IEnumerable<Srd521PlayerCharacter> Members => Sheets.Where(m => !m.Sheet.Dead);

    /// <summary>The living members, <paramref name="first"/> first (for a companion: themselves, then the hero, then the others).</summary>
    internal IEnumerable<Srd521PlayerCharacter> MembersFrom(Srd521PlayerCharacter first) => [first, .. Members.Where(m => m != first)];

    /// <summary>The living companions, in order.</summary>
    internal IEnumerable<(PartyMember Member, Srd521PlayerCharacter Character)> LivingCompanions => _companions.Where(c => !c.Character.Sheet.Dead);

    /// <summary>The companion of id <paramref name="id"/> in the game, or null.</summary>
    internal Srd521PlayerCharacter? Companion(string id) => _companions.FirstOrDefault(c => c.Member.Id == id).Character;

    /// <summary>The followers (NPCs going along who are not members).</summary>
    internal IReadOnlyList<Follower> Followers => Party.Followers;

    /// <summary>
    /// Another living member than <paramref name="self"/> named by <paramref name="name"/> (full name or first name), or null:
    /// what a spell or an item does to them changes their sheet.
    /// </summary>
    internal Srd521PlayerCharacter? Other(Srd521PlayerCharacter self, string? name) => name is null ? null
        : Members.FirstOrDefault(p => p != self && (SameName(name, p.Name) || SameName(name, p.Name.Split(' ')[0])));

    private static bool SameName(string a, string b) => Text.RulesText.Normalize(a) == Text.RulesText.Normalize(b);

    /// <summary>Spells received from a member who no longer keeps them up end (<see cref="Magic.Spellcasting.DropOrphanedSpells"/>).</summary>
    internal void DropOrphanedSpells()
    {
        var sheets = Sheets.GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First().Sheet);
        foreach (var member in Sheets)
            member.Sheet = Magic.Spellcasting.DropOrphanedSpells(member.Sheet, sheets, member.Catalog);
    }

    public void LayOut(global::Rpg.Game.Settings.TacticalMapDefinition? map) => Hero.Ground = map;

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
    public LocalizedText Situation => DeadSituation() is { } dead && dead != LocalizedText.Empty
        ? LocalizedText.Create(l => dead[l] + (LightSituation[l].Length > 0 ? " " + LightSituation[l] : ""))
        : LightSituation;

    private LocalizedText LightSituation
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
        if (CompanionSheets(l) is { } sheets)
            parts.Add(sheets);
        if (Followers.Count > 0)
            parts.Add(l.Pick("Accompagnants (PNJ qui suivent, joués par le moteur en combat) : ", "Followers (NPCs going along, played by the engine in fights): ")
                + string.Join(", ", Followers.Select(f => f.Name + " (" + (f.Creature is { } c && Hero.Catalog.Monsters.TryGetValue(c, out var creature)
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

    public LocalizedText? MissedIntent(string playerInput, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining, IReadOnlyList<GmIntent>? intents = null,
        IReadOnlyList<GmAction>? refused = null) => Hero.MissedIntent(playerInput, actions, remaining, intents, refused);

    /// <summary>Between two adventures of a campaign: a Long Rest for every member (days pass).</summary>
    public LocalizedText? Downtime()
    {
        if (Hero.Sheet.Dead || Characters.Rests.CannotRest(Hero.Sheet, Characters.RestKind.Long) is not null)
            return null;
        return Srd521PlayerCharacter.Join(Hero.LongRest(), Rest(Characters.RestKind.Long, null));
    }

    public IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random, JsonElement? survivors = null) =>
        Hero.StartEncounter(actions, random, survivors);

    public IEncounter LoadEncounter(JsonElement state, IRandomSource random) => Hero.LoadEncounter(state, random);

    /// <summary>The difficulty of fights: the hero's encounters adjust the number of foes (<see cref="Srd521PlayerCharacter.Difficulty"/>) and are played on a map or not.</summary>
    public void Configure(global::Rpg.Game.GameOptions options)
    {
        Hero.Difficulty = options.Difficulty;
        Hero.TacticalCombat = options.TacticalCombat;
    }

    /// <summary>
    /// The lethality option spares the hero: back to life with 1 Hit Point, conscious, death saving throws and the time dead
    /// forgotten, one Exhaustion level below the sixth when that is what killed them. Not a hero turned into a monster.
    /// </summary>
    public LocalizedText? SpareHero()
    {
        if (!Hero.Sheet.Dead || Hero.Sheet.BecameMonster is not null)
            return null;
        Hero.Sheet = Hero.Sheet with
        {
            Dead = false,
            MinutesDead = null,
            PreservedMinutes = 0,
            CurrentHitPoints = 1,
            TemporaryHitPoints = 0,
            ExhaustionLevel = Math.Min(Hero.Sheet.ExhaustionLevel, 5),
            ActiveConditions = Hero.Sheet.ActiveConditions.Where(c => c is not Conditions.Condition.Unconscious).ToList(),
        };
        return LocalizedText.Create(l => l.Pick($"{Hero.Name} aurait dû mourir, mais survit avec 1 PV.", $"{Hero.Name} should have died, but survives with 1 HP."));
    }
}
