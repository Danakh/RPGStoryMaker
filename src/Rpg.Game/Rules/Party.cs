using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// A member of the hero's party: the player character or one of their companions — another character of the same rule
/// system, with a full sheet, who goes along with them, fights at their side (played by the system's tactics, no language
/// model), rests with them and shares their Experience Points. Members never decide for the player; the GM may have
/// companions speak and act in the story.
/// </summary>
/// <param name="Id">Id of the member in the game: <see cref="Party.HeroId"/> for the player character, the companion's slug otherwise.</param>
/// <param name="NpcId">Id of the companion's NPC in the world (<see cref="Npc.Companion"/>), through which the GM sees them; null for the hero.</param>
/// <param name="Tactics">How a companion fights: a preset id of <see cref="IGameRules.CompanionTactics"/> or the system's own format; null: the default.</param>
public sealed record PartyMember(string Id, IPlayerCharacter Character, string? NpcId = null, string? Tactics = null)
{
    public bool IsHero => Id == Party.HeroId;

    public string Name => Character.Name;
}

/// <summary>
/// An NPC of the world who follows the hero (npc_follow) without being a member: no character sheet, at most a creature of the
/// rule system (<see cref="Npc.Creature"/>). A follower may carry a light (<see cref="Npc.Light"/>), fight at the party's side
/// now and then (played by the system's tactics, never commanded), flee or die without the party losing, and leave when the
/// story wants.
/// </summary>
public sealed record Follower(Npc Npc)
{
    public string Name => Npc.Name;

    /// <summary>Id of the creature of the rule system giving the follower's statistics; null: it does not fight.</summary>
    public string? Creature => Npc.Creature;
}

/// <summary>
/// The hero's party, built by the engine from the game (<see cref="GameSession.Companions"/> and the world's followers): the
/// members, solidary, each with a full sheet (the hero first), and the followers. The rule system answers questions about the
/// party as a whole through <see cref="IPartyRules"/> (<see cref="IGameRules.Party"/>).
/// </summary>
public sealed class Party
{
    /// <summary>Id of the player character among the members.</summary>
    public const string HeroId = "hero";

    /// <summary>The value of the actor parameter meaning the whole party (<see cref="GmActionDefinition.GroupMayAct"/>).</summary>
    public static string GroupName(Language language) => language.Pick("le groupe", "the party");

    /// <summary>Whether <paramref name="name"/> names the whole party (in either language).</summary>
    public static bool IsGroup(string? name) => name is not null
        && (WorldState.SameName(name, GroupName(Language.French)) || WorldState.SameName(name, GroupName(Language.English)));

    /// <summary>Whether <paramref name="action"/> is done by the whole party together (its actor parameter, <see cref="IsGroup"/>).</summary>
    public static bool ByGroup(GmAction action) => IsGroup(action.GetText(GmAction.ActorParameter));

    private readonly List<PartyMember> _members;
    private readonly List<Follower> _followers;

    public Party(IPlayerCharacter hero, IEnumerable<PartyMember>? companions = null, IEnumerable<Follower>? followers = null)
    {
        _members = [new PartyMember(HeroId, hero), .. companions ?? []];
        if (_members.Skip(1).Any(m => m.IsHero))
            throw new ArgumentException("A companion cannot have the hero's id.", nameof(companions));
        _followers = [.. followers ?? []];
    }

    public PartyMember Hero => _members[0];

    /// <summary>Every member, dead ones included, the hero first.</summary>
    public IReadOnlyList<PartyMember> Members => _members;

    /// <summary>The members other than the hero, dead ones included.</summary>
    public IReadOnlyList<PartyMember> Companions => _members.Skip(1).ToList();

    /// <summary>The members alive, the hero first.</summary>
    public IEnumerable<PartyMember> Living => _members.Where(m => !m.Character.IsDead);

    /// <summary>The NPCs of the world following the party, alive (<see cref="WorldState.Party"/> minus the companions).</summary>
    public IReadOnlyList<Follower> Followers => _followers;

    /// <summary>The followers who fight: those with a creature.</summary>
    public IEnumerable<Follower> Fighters => _followers.Where(f => f.Creature is not null);

    /// <summary>The member of id <paramref name="id"/>, or null.</summary>
    public PartyMember? Member(string id) => _members.FirstOrDefault(m => m.Id == id);

    /// <summary>The member called <paramref name="name"/> (full name or first name, accents and case ignored), dead or alive; null otherwise.</summary>
    public PartyMember? Find(string name) =>
        _members.FirstOrDefault(m => WorldState.SameName(m.Name, name))
        ?? _members.FirstOrDefault(m => WorldState.SameName(FirstName(m.Name), name));

    /// <summary>
    /// The living companion named in <paramref name="text"/> (a word of the player's input equal to their first name or full
    /// name), or null when none is: what the player asks of that companion rather than of the hero.
    /// </summary>
    public PartyMember? Named(string text)
    {
        // Whole words: "Mira" is not named in "admirable".
        var words = TextKeys.Words(text).ToHashSet(StringComparer.Ordinal);
        return Living.Where(m => !m.IsHero).FirstOrDefault(m => words.Contains(TextKeys.Normalize(FirstName(m.Name)))
            || TextKeys.Words(m.Name).ToList() is { Count: > 0 } name && name.All(words.Contains));
    }

    /// <summary>The follower called <paramref name="name"/> (as <see cref="WorldState.FindNpc"/> reads names), or null.</summary>
    public Follower? FindFollower(string name) =>
        _followers.FirstOrDefault(f => WorldState.SameName(f.Name, name)) ?? _followers.FirstOrDefault(f => WorldState.SameName(FirstName(f.Name), name));

    /// <summary>
    /// Who does <paramref name="action"/>: the member named by its <see cref="GmAction.ActorParameter"/>, or the hero when it
    /// names none. Null with an error when it names someone who is not a member, or a dead member.
    /// </summary>
    public (PartyMember? Member, LocalizedText? Error) ActorOf(GmAction action)
    {
        if (_members.Count == 1 || action.GetText(GmAction.ActorParameter) is not { } name || WorldState.SameName(name, Hero.Name) || IsGroup(name))
            return (Hero, null);
        var member = Find(name);
        if (member is null)
            return (null, LocalizedText.Create(l => l.Pick(
                $"« {name} » n'est ni le personnage ni un de ses compagnons ({string.Join(", ", Companions.Select(c => c.Name))}).",
                $"\"{name}\" is neither the character nor one of their companions ({string.Join(", ", Companions.Select(c => c.Name))}).")));
        if (member.Character.IsDead)
            return (null, LocalizedText.Create(l => l.Pick($"{member.Name} est mort.", $"{member.Name} is dead.")));
        return (member, null);
    }

    private static string FirstName(string name) => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;
}

/// <summary>
/// The rule system's answers about the party as a whole (<see cref="IGameRules.Party"/>), where <see cref="IPlayerCharacter"/>
/// answers for one sheet: what the party sees, what its situation calls for, what passing time, travel and rest do to every
/// member, the encounters it fights together. Every member defaults to doing nothing (<see cref="SoloPartyRules"/>): a system
/// without these rules implements nothing more.
/// </summary>
public interface IPartyRules
{
    /// <summary>The party these rules answer for.</summary>
    Party Party { get; }

    /// <summary>
    /// The game is over (<see cref="GameEngine.IsOver"/>): by default when the hero is dead. A system with reversible death
    /// (resurrection) answers false while the party can still bring the hero back, and true once nothing can: the game then
    /// ends on the death of the hero without recourse.
    /// </summary>
    bool IsOver => Party.Hero.Character.IsDead;

    /// <summary>
    /// The game's options that concern the rules (<see cref="GameOptions.Difficulty"/>: how many foes), told whenever these rules
    /// are built and when an option changes. Nothing by default.
    /// </summary>
    void Configure(GameOptions options) { }

    /// <summary>
    /// The places of the game that carry data of the rule system (<see cref="Settings.SettingLocation.Rules"/>), told whenever
    /// these rules are built: what the system needs to know of places other than the current one. Nothing by default.
    /// </summary>
    void Survey(IReadOnlyList<RuledPlace> places) { }

    /// <summary>
    /// The hero died but the game's lethality spares them (<see cref="GameOptions.Lethality"/>: captured, left for dead, story
    /// mode): the system brings them back to the edge of life (e.g. 1 hit point, conscious) and says so. Null: it cannot (the
    /// default, and a hero lost for good) — the system's own rule then applies.
    /// </summary>
    LocalizedText? SpareHero() => null;

    /// <summary>
    /// Where the party is and how lit it is, told by the engine whenever it may have changed (loading, after the GM's actions,
    /// before prompts, rolls, commands and encounters). The system decides what each member sees (light sources of the whole
    /// party, special senses) and what that changes. Returns a notice for the player and the GM when the change matters (e.g.
    /// "they take back the lamp set down", "they see nothing here"), shown when it follows a GM action; empty by default.
    /// </summary>
    LocalizedText Perceive(Surroundings surroundings) => LocalizedText.Empty;

    /// <summary>
    /// Inputs the system suggests to the player now (e.g. "I light my lamp" in a darkness the party cannot see in), put before
    /// the GM's suggestions once the player may act. None by default.
    /// </summary>
    IReadOnlyList<LocalizedText> SuggestedInputs => [];

    /// <summary>
    /// What the player must learn now that no action told (e.g. a job just unlocked): asked at the end of each turn outside an
    /// encounter, always shown, so that the system may count it as told. Empty by default.
    /// </summary>
    LocalizedText TakeNews() => LocalizedText.Empty;

    /// <summary>Ids of the states the hero is in now, among those of the system (<see cref="IGameRules.HeroStates"/>). None by default.</summary>
    IReadOnlyList<string> HeroStates => [];

    /// <summary>
    /// A short note on the party's situation for the end of the GM conversation (e.g. "nobody sees anything: darkness"), where
    /// small models heed it; empty when there is nothing to stress. Empty by default.
    /// </summary>
    LocalizedText Situation => LocalizedText.Empty;

    /// <summary>
    /// For the GM, after the hero's sheet: what the party adds to it — each companion's useful sheet, who sees what, the
    /// party's strength for balancing fights. Empty by default.
    /// </summary>
    LocalizedText Describe() => LocalizedText.Empty;

    /// <summary>
    /// Deterministic check of the GM's first answer to a player input: something the player clearly asked for (e.g. casting a
    /// spell a member knows) that the answer neither handles with <paramref name="actions"/> nor leaves for later in
    /// <paramref name="remaining"/>. Sent back once to the GM as a remark, which may keep its answer. Null when nothing is missing.
    /// </summary>
    /// <param name="actions">The answer's actions, including those the engine derives from it (planned checks and fights).</param>
    /// <param name="intents">What the input attempts, by kind: read instead of its words when known (null: not known).</param>
    /// <param name="refused">The actions the engine refused in the GM's earlier tries at this answer: the GM took them out as told, they are not asked for again.</param>
    LocalizedText? MissedIntent(string playerInput, IReadOnlyList<GmAction> actions, IReadOnlyList<string> remaining, IReadOnlyList<GmIntent>? intents = null,
        IReadOnlyList<GmAction>? refused = null) => null;

    /// <summary>
    /// Time passes between two adventures of a campaign (days of travel and quiet): the system lets every member recover as its
    /// rules allow (SRD: a Long Rest). Returns what changed, for the player and the GM; null when nothing does (default).
    /// </summary>
    LocalizedText? Downtime() => null;

    /// <summary>
    /// How hard <paramref name="adventure"/> is for the living party as it stands (members, levels, fighting followers): its
    /// hardest planned fight measured against the party's strength. The open world's board offers the quests that suit the
    /// party first (<see cref="Settings.OpenWorldDefinition.DrawBoard"/>), so that a hero alone is offered easier ones. Null
    /// when the system cannot tell (default): the board then goes by the adventure's level only.
    /// </summary>
    Challenge? ChallengeOf(Adventures.Adventure adventure) => null;

    /// <summary>
    /// The party made <paramref name="journey"/> (the travel action): the system applies what it costs — SRD: a Long Rest each
    /// night on the way, Constitution saves for the hours of a forced march past 8 a day — and returns it for the player and the
    /// GM; empty when nothing (default). The engine then moves the clock (<see cref="TimePasses"/>).
    /// </summary>
    LocalizedText Travel(Journey journey, IRandomSource random) => LocalizedText.Empty;

    /// <summary>
    /// What happens on the way of <paramref name="journey"/>, asked before the party sets out: the system draws it stage by
    /// stage from the land crossed (<see cref="JourneyStage.Terrain"/>; SRD: a table per terrain) and stops at the first
    /// encounter — the journey ends at that stage and the fight starts. None by default.
    /// </summary>
    IReadOnlyList<TravelEvent> TravelEvents(Journey journey, IRandomSource random) => [];

    /// <summary>
    /// Travel paces the party adds to the system's (<see cref="IGameRules.TravelPaces"/>): ways of travelling of its own (a
    /// vehicle that sets its own speed). None by default.
    /// </summary>
    IReadOnlyList<TravelPace> TravelPaces => [];

    /// <summary>
    /// <paramref name="pace"/> as the party goes, asked when a journey is planned: what it rides changes it (SRD: every member
    /// mounted → <see cref="TravelPace.GallopMinutes"/>; a vessel of its own → <see cref="TravelPace.AboardFactor"/>). The pace
    /// unchanged by default.
    /// </summary>
    TravelPace Ride(TravelPace pace) => pace;

    /// <summary>
    /// <paramref name="minutes"/> of game time went by (a scene, a rest, a journey; <see cref="GameTime"/>): effects lasting a
    /// number of minutes or hours are counted down for every member, and those that run out end. Returns what ended, for the
    /// player; empty when nothing did (default).
    /// </summary>
    /// <param name="uncertain">The rest of a scene's duration, given when it ends: an effect started since the previous call
    /// (cast during the scene, maybe just before it ended) ran for part of it only — the SRD counts half.</param>
    /// <param name="random">The game's dice, for what time brings that asks a roll (a poison's saving throw at midnight or
    /// every 24 hours); null when no roll can be made (what needs one then waits).</param>
    LocalizedText TimePasses(int minutes, bool uncertain = false, Core.Dice.IRandomSource? random = null) => LocalizedText.Empty;

    /// <summary>
    /// How much more merchants pay this party for what it sells, in percent of their usual price (a skill of one of its members).
    /// 0 by default.
    /// </summary>
    int SellingBonusPercent => 0;

    /// <summary>
    /// The clock passed dawn (<see cref="World.GameTime.DawnMinutes"/>): what is regained "at dawn" (SRD: magic items' charges).
    /// Returns what changed, for the player and the GM; empty by default.
    /// </summary>
    LocalizedText Dawn(Core.Dice.IRandomSource random) => LocalizedText.Empty;

    /// <summary>
    /// The ground of the encounter about to start, drawn by the author of the content; null: nobody drew it. Told just before each
    /// <see cref="StartEncounter"/>; a system without maps ignores it.
    /// </summary>
    void LayOut(Settings.TacticalMapDefinition? map) { }

    /// <summary>
    /// Starts the encounter requested by the actions of one GM answer for which <see cref="IPlayerCharacter.Apply"/> returned
    /// <see cref="GmEncounterRequired"/> (e.g. one action per group of enemies), the living members fighting together and the
    /// followers who fight at their side. The encounter updates the members when it ends.
    /// </summary>
    /// <param name="survivors">Just after an encounter the party lost: the foes still standing (<see cref="IEncounter.Survivors"/>),
    /// which the system may bring back instead of fresh foes. Null: a fresh encounter.</param>
    IEncounter StartEncounter(IReadOnlyList<GmAction> actions, IRandomSource random, JsonElement? survivors = null) =>
        throw new NotSupportedException("This rule system has no encounters.");

    /// <summary>Restores an encounter saved with <see cref="IEncounter.Save"/>.</summary>
    IEncounter LoadEncounter(JsonElement state, IRandomSource random) =>
        throw new NotSupportedException("This rule system has no encounters.");
}

/// <summary>The party rules of a system that has none: every question about the party gets the default answer.</summary>
public sealed class SoloPartyRules(Party party) : IPartyRules
{
    public Party Party { get; } = party;
}

/// <summary>A state the rules may put the hero in, for good or until they lift it (<see cref="IGameRules.HeroStates"/>).</summary>
/// <param name="Id">The id the content names it by.</param>
public sealed record HeroState(string Id, LocalizedText Name);

/// <summary>A place of the game with the rule system's own data (<see cref="IPartyRules.Survey"/>).</summary>
/// <param name="Id">The place's id in the game (that of <see cref="World.Surroundings.Area"/> and <see cref="World.Surroundings.Place"/>).</param>
/// <param name="Name">Its name in the game's language.</param>
/// <param name="Data">The system's data, as the content wrote it.</param>
public sealed record RuledPlace(string Id, string Name, System.Text.Json.JsonElement Data);
