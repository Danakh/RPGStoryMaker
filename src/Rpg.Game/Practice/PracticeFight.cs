using System.Text.Json;
using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Practice;

/// <summary>Someone with a character sheet in a practice fight: a copy, whose original never changes.</summary>
/// <param name="Character">The rule system's own format (<see cref="IPlayerCharacter.Save"/>).</param>
/// <param name="Tactics">As <see cref="PartyMember.Tactics"/>.</param>
public sealed record PracticeMember(string Id, JsonElement Character, string? Tactics = null);

/// <summary>What a practice fight is made of.</summary>
/// <param name="Members">The party, whoever leads it first.</param>
/// <param name="Followers">People of a game without a sheet who fight at the party's side (<see cref="Npc.Creature"/>).</param>
/// <param name="Option">The way of fighting: one of the system's own options (<see cref="PracticeFight.Modes"/>); null: its ordinary fights.</param>
/// <param name="Terrain">Id of the land it takes place on (<see cref="IGameRules.Terrains"/>); null: none in particular.</param>
/// <param name="Rested">The party recovers first, as between two adventures (<see cref="IPartyRules.Downtime"/>).</param>
public sealed record PracticeSetup(IReadOnlyList<PracticeMember> Members, IReadOnlyList<Npc> Followers, IReadOnlyList<AdventureFoe> Foes,
    string? Option = null, string? Terrain = null, bool Rested = false);

/// <summary>A practice fight as it is kept between two commands.</summary>
public sealed class PracticeState
{
    public required List<PracticeMember> Members { get; init; }
    public required List<Npc> Followers { get; init; }
    public string? Option { get; init; }
    public string? Terrain { get; init; }
    public required RandomState Random { get; set; }
    /// <summary>Null once the fight is over.</summary>
    public JsonElement? Encounter { get; set; }
    /// <summary>Everything that happened, from the start.</summary>
    public List<LocalizedText> Lines { get; init; } = [];
}

/// <summary>
/// A fight tried outside any game: characters against creatures of the rule system, resolved by the system as in a game, without
/// a game master nor a model. Everybody in it is a copy: no sheet and no game changes.
/// </summary>
public sealed class PracticeFight
{
    /// <summary>Party members and followers together.</summary>
    public const int MaxParty = 6;

    /// <summary>Foes in all.</summary>
    public const int MaxFoes = 20;

    private readonly IGameRules _rules;
    private readonly SeededRandomSource _random;
    private readonly List<PartyMember> _members;
    private readonly IPartyRules _party;

    private PracticeFight(IGameRules rules, PracticeState state)
    {
        _rules = rules;
        State = state;
        _random = SeededRandomSource.FromState(state.Random);
        _members = [.. state.Members.Select(m => new PartyMember(m.Id, rules.LoadCharacter(m.Character), Tactics: m.Tactics))];
        _party = rules.Party(new Party(_members[0].Character, _members.Skip(1), state.Followers.Select(f => new Follower(f))));
        _party.Configure(GameOptions.With(state.Option is { } option ? [option] : []));
        _party.Perceive(new Surroundings(null, LightLevel.Bright, Terrain: state.Terrain));
    }

    public PracticeState State { get; }

    /// <summary>The fight, over or not; null when it was over before this was loaded.</summary>
    public IEncounter? Encounter { get; private set; }

    public bool IsOver => State.Encounter is null;

    /// <summary>The ways of fighting that only this system has (a map, a formation), besides its ordinary fights.</summary>
    public static IReadOnlyList<GameOptionDefinition> Modes(IGameRules rules) =>
        [.. GameOptions.For(rules).Where(o => o.Id is GameOptions.TacticalCombatId or GameOptions.FormationFightsId)];

    /// <exception cref="LocalizedException">Nobody on a side, too many, two of the same name, or a fight the system refuses.</exception>
    public static PracticeFight Start(IGameRules rules, PracticeSetup setup, Language language, ulong seed)
    {
        Check(rules, setup);
        // The first leads: the hero for the rules.
        var members = new List<PracticeMember>();
        foreach (var member in setup.Members)
            members.Add(member with
            {
                Id = members.Count == 0 ? Party.HeroId
                    : WorldState.NewId(rules.LoadCharacter(member.Character).Name, members.Select(m => m.Id)),
            });
        var fight = new PracticeFight(rules, new PracticeState
        {
            Members = members, Followers = [.. setup.Followers], Option = setup.Option, Terrain = setup.Terrain, Random = new SeededRandomSource(seed).GetState(),
        });
        fight.Begin(setup, language);
        return fight;
    }

    /// <summary>A fight kept earlier (<see cref="State"/>).</summary>
    public static PracticeFight Resume(IGameRules rules, PracticeState state)
    {
        var fight = new PracticeFight(rules, state);
        if (state.Encounter is { } encounter)
        {
            fight.Encounter = fight._party.LoadEncounter(encounter, fight._random);
            // Lines produced before were already kept.
            fight.Encounter.TakeNewLines();
        }
        return fight;
    }

    private static void Check(IGameRules rules, PracticeSetup setup)
    {
        if (setup.Members.Count == 0)
            throw new LocalizedException("Choisissez au moins un personnage qui a une fiche.", "Choose at least one character with a sheet.");
        if (setup.Members.Count + setup.Followers.Count > MaxParty)
            throw new LocalizedException($"{MaxParty} combattants au plus dans le groupe.", $"{MaxParty} fighters at most in the party.");
        // The rules link the members by their names (spells kept up, commands).
        var names = setup.Members.Select(m => rules.LoadCharacter(m.Character).Name).Concat(setup.Followers.Select(f => f.Name));
        if (names.GroupBy(TextKeys.Normalize).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new LocalizedException($"{twice.First()} est là deux fois : gardez-en un seul.", $"{twice.First()} is there twice: keep only one.");
        if (setup.Foes.Count == 0)
            throw new LocalizedException("Choisissez au moins un adversaire.", "Choose at least one foe.");
        if (setup.Foes.Any(f => f.Count < 1) || setup.Foes.Sum(f => (long)f.Count) > MaxFoes)
            throw new LocalizedException($"De 1 à {MaxFoes} adversaires.", $"From 1 to {MaxFoes} foes.");
        if (setup.Option is { } option && Modes(rules).All(m => m.Id != option))
            throw new LocalizedException($"Ce système n'a pas ce mode de combat : {option}.", $"This system does not have this way of fighting: {option}.");
        if (setup.Terrain is { } terrain && rules.Terrains.All(t => t.Id != terrain))
            throw new LocalizedException($"Terrain inconnu : {terrain}.", $"Unknown terrain: {terrain}.");
        if (setup.Foes.Select(rules.ValidateFoe).FirstOrDefault(e => e is not null) is { } foe)
            throw new LocalizedException(foe);
        if (rules.ValidateEncounter(setup.Foes) is { } encounter)
            throw new LocalizedException(encounter);
    }

    private void Begin(PracticeSetup setup, Language language)
    {
        if (setup.Rested)
            _party.Downtime();
        var actions = setup.Foes.Select(f => _rules.FoeAction(f, language)
            ?? throw new LocalizedException("Ce système ne sait pas lancer de combat.", "This system cannot start a fight.")).ToList();
        if (actions.Select(_members[0].Character.Validate).FirstOrDefault(e => e is not null) is { } refused)
            throw new LocalizedException(refused);
        Encounter = _party.StartEncounter(actions, _random);
        Keep();
    }

    /// <summary>A command of the player. Returns what happened: the list of the commands when it only asked for help.</summary>
    /// <exception cref="LocalizedException">The command is invalid (nothing changes), or the fight is over.</exception>
    public IReadOnlyList<LocalizedText> Act(string command)
    {
        if (IsOver || Encounter is null)
            throw new LocalizedException("Ce combat est terminé.", "This fight is over.");
        return Encounter.Act(command.Trim()) ? Keep() : [Encounter.Help];
    }

    /// <summary>Brings <see cref="State"/> up to date; returns the new lines.</summary>
    private List<LocalizedText> Keep()
    {
        var lines = Encounter!.TakeNewLines().Select(l => l.Text).ToList();
        State.Lines.AddRange(lines);
        for (int i = 0; i < _members.Count; i++)
            State.Members[i] = State.Members[i] with { Character = _members[i].Character.Save() };
        // An ended fight already gave its consequences to the sheets: loaded again, it would give them twice.
        State.Encounter = Encounter.IsOver ? null : Encounter.Save();
        State.Random = _random.GetState();
        return lines;
    }
}
