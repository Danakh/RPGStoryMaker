using System.Text.Json.Serialization;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Combat;

/// <summary>Yielded: the hero gave up against people.</summary>
public enum FightOutcome { None, Victory, Defeat, Fled, Yielded }

/// <summary>Double Chant in a turn: not used, a first spell declared and a second one to choose, over.</summary>
public enum DoubleChant { None, SecondSpell, Done }

public enum ChantKind { Bolt, Storm, Heal, GroupHeal, Wall, Starfall, StellarBurst, TotalRelease, LawOf99, Purification }

/// <summary>A spell declared, or a monster's circle: it takes effect at the end of the round.</summary>
/// <param name="Delay">Rounds it is put off (Rabbit card).</param>
/// <param name="Delayed">Already put off once: it is not a second time, else a hit every round would silence a boss for good.</param>
/// <param name="Greater">A Greater spell: half as many dice again.</param>
/// <param name="Spent">MP spent on it: Total Release's power.</param>
/// <param name="Raw">The Sage's Raw Magic: without element, which nothing resists.</param>
public sealed record Chant(ChantKind Kind, string? Target, Element? Element, int Delay = 0, bool Delayed = false, bool Greater = false, int Spent = 0, bool Raw = false);

/// <summary>Bulwark: Defense + Rank for one side, until the end of round <paramref name="Until"/>.</summary>
/// <param name="Sacred">Sacred Bulwark: spells and circles lose as much.</param>
public sealed record Rampart(bool Foes, int Rank, int Until, bool Sacred = false);

/// <summary>A monster of their labyrinth that answers its Lord, once a day (docs/SECRETS.md, Domain).</summary>
/// <param name="Day">The day of the call.</param>
public sealed record DomainCall(string Species, int Level, long Day);

/// <summary>A Wall that stands: whoever attacks its caster's side in melee takes (Rank)d6.</summary>
/// <param name="Until">The round at the end of which it falls.</param>
public sealed record StandingWall(string Caster, Element Element, int Rank, int Until);

/// <summary>
/// Someone in a fight: a member of the party (<see cref="Member"/>) or a foe (<see cref="Creature"/>), who is a monster or a
/// person with a sheet (<see cref="Person"/>). Saved as is.
/// </summary>
public sealed class Fighter
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    /// <summary>Id of the party member; null for a monster.</summary>
    public string? Member { get; init; }
    /// <summary>Id of the monster ("kobold-digger-2") or the person ("outlaw-8"); null for a member.</summary>
    public string? Creature { get; init; }
    /// <summary>The sheet of a person who is a foe or goes along with the party, as it stands; null for a monster or a member.</summary>
    public CharacterSheet? Person { get => Character?.Sheet; init => Character = value is null ? null : new HitloawCharacter(value); }
    [JsonIgnore]
    public HitloawCharacter? Character { get; private init; }
    /// <summary>Who brought this one down.</summary>
    public string? FelledBy { get; set; }
    /// <summary>A Beast Tamer's ally (docs/SECRETS.md, Bond): the species of a monster that fights on the party's side, and its level.</summary>
    public string? Beast { get; init; }
    public int BeastLevel { get; init; }
    /// <summary>That monster was only called for this fight (Domain): nobody's ally.</summary>
    public bool Called { get; init; }
    /// <summary>The NPC of the world this monster is, when it is one.</summary>
    public string? Npc { get; init; }

    public required int MaxHitPoints { get; set; }
    public int HitPoints { get; set; }
    /// <summary>In the back row.</summary>
    public bool Back { get; set; }
    /// <summary>In formation (<see cref="FightState.Formation"/>): waits out of play for a free place; own initiative; already changed rows this turn; left to their tactics by the player.</summary>
    public bool Reserve { get; set; }
    public int Initiative { get; set; }
    public bool Moved { get; set; }
    /// <summary>A second change of row left this turn (Ox card, bonus boots).</summary>
    public bool SecondMove { get; set; }
    public bool Delegated { get; set; }
    /// <summary>A member at 0 HP.</summary>
    public bool Down { get; set; }
    public int Successes { get; set; }
    public int Failures { get; set; }
    public bool Dead { get; set; }
    public bool Fled { get; set; }
    /// <summary>Rank of the source; 0: not Poisoned.</summary>
    public int Poison { get; set; }
    /// <summary>The member whose weapon poisoned this one.</summary>
    public string? PoisonedBy { get; set; }
    public bool Asleep { get; set; }
    /// <summary>Loses its next action.</summary>
    public bool Webbed { get; set; }
    public bool Defending { get; set; }
    public bool Helped { get; set; }
    /// <summary>A person turned to stone: out of play, alive; only an elixir or Purification brings them back.</summary>
    public bool Stone { get; set; }
    /// <summary>The last round this one took a blow in place of another (Interposition).</summary>
    public int Interposed { get; set; }
    /// <summary>Refusal was used this fight.</summary>
    public bool Refused { get; set; }
    /// <summary>Under a Jinx: conditions happen on two more results of the die.</summary>
    public bool Jinxed { get; set; }
    /// <summary>Slow World or Overdrive: actions left this turn beyond the one that ends it, turns of Overdrive to come, +4 Evasion, nausea next turn.</summary>
    public int Spare { get; set; }
    public int Overdrive { get; set; }
    public bool Quickened { get; set; }
    public int Nausea { get; set; }
    public Chant? Chant
    {
        get;
        set
        {
            field = value;
            if (value is null)
                Also = [];
        }
    }
    /// <summary>The other spells declared in the same turn (Double Chant): held, delayed and lost with <see cref="Chant"/>.</summary>
    public IReadOnlyList<Chant> Also { get; set; } = [];
    /// <summary>Spells declared this turn; where Double Chant stands this turn.</summary>
    public int Spells { get; set; }
    public DoubleChant Double { get; set; }
    /// <summary>Plating: the next attack that hits deals half damage.</summary>
    public bool Plated { get; set; }
    /// <summary>No action until a VIT check at the end of a turn.</summary>
    public bool Paralyzed { get; set; }
    /// <summary>A boss turned to stone: turns left. An ordinary monster crumbles at once.</summary>
    public int Petrified { get; set; }
    /// <summary>Whom this one last hit, and how many times in a row (Bee card).</summary>
    public string? StreakOn { get; set; }
    public int Streak { get; set; }
    [JsonIgnore]
    public bool Helpless => Asleep || Paralyzed || Petrified > 0;
    /// <summary>Mana charges of the monsters a member finished off (Crystallization).</summary>
    public int Charges { get; set; }
    /// <summary>What a member did, for the deeds recorded at the end.</summary>
    public List<string> Deeds { get; init; } = [];

    /// <summary>A person who laid down their arms when asked to: down for the fight, unhurt by it.</summary>
    public bool Surrendered { get; set; }

    [JsonIgnore]
    public bool IsFoe => Creature is not null;
    /// <summary>An NPC or a tamed monster going along with the party: on its side, without a member's sheet.</summary>
    [JsonIgnore]
    public bool Ally => !IsFoe && Member is null;
    [JsonIgnore]
    public bool IsMonster => Beast is not null || IsFoe && Character is null;
    [JsonIgnore]
    public bool Gone => Dead || Fled;
    /// <summary>In the fight and on their feet, not waiting in reserve.</summary>
    [JsonIgnore]
    public bool Stands => !Gone && !Down && !Reserve;
    [JsonIgnore]
    public MonsterStats Monster => Beast is { } tamed ? new MonsterStats(Catalog.Instance.Monsters.First(m => m.Id == tamed), BeastLevel, false) : Catalog.Instance.FindCreature(Creature ?? "") as MonsterStats ?? throw new InvalidOperationException($"\"{Creature}\" is not a monster.");
}

/// <summary>A fight as saved.</summary>
public sealed class FightState
{
    public List<Fighter> Fighters { get; init; } = [];
    public int Round { get; set; }
    /// <summary>Ids of those who still have to act this round, in order.</summary>
    public List<string> Queue { get; init; } = [];
    /// <summary>The first of the queue has begun its turn.</summary>
    public bool Started { get; set; }
    public bool PartyFirst { get; set; }
    /// <summary>Rows of three, a turn each, every member commanded (RULES.md, 6.7). Set at the start: a fight does not change mode.</summary>
    public bool Formation { get; init; }
    /// <summary>In formation: the last round the party tried to flee.</summary>
    public int FledRound { get; set; }
    /// <summary>Fought inside a labyrinth.</summary>
    public bool Labyrinth { get; set; }
    /// <summary>The labyrinth's place (<see cref="Rpg.Game.World.Surroundings.Area"/>): the bosses defeated are recorded for it; null outside one.</summary>
    public string? Area { get; set; }
    /// <summary>Fought in a member's own labyrinth: its monsters give neither XP, loot nor charges.</summary>
    public bool Domain { get; init; }
    /// <summary>The monster its Lord may still call; null: none, or already called today.</summary>
    public DomainCall? Call { get; set; }
    public List<StandingWall> Walls { get; init; } = [];
    public List<Rampart> Ramparts { get; init; } = [];
    /// <summary>Why people are fought; null when only monsters are.</summary>
    public FightCause? Cause { get; init; }
    /// <summary>
    /// After a Character Reset in this fight: the lowest level each growth option had since it began, the only one that counts at its
    /// end (RULES.md, 13.5). Null: no reset.
    /// </summary>
    public IReadOnlyDictionary<string, int>? Growth { get; set; }
    /// <summary>The hero already asked the opponents to surrender.</summary>
    public bool Demanded { get; set; }
    public FightOutcome Outcome { get; set; }
}

/// <summary>A group of monsters or people asked for by the GM or an adventure.</summary>
public sealed record FoeGroup(IFoe Foe, int Count, string? Npc = null)
{
    /// <summary>Null: monsters.</summary>
    public PersonFoe? Person => Foe as PersonFoe;
}

/// <summary>An NPC going along with the party who fights at its side: a person of a job, equipped as their Rank is.</summary>
public sealed record FightAlly(string Name, PersonFoe Person);

/// <summary>A member who fights, with the way a companion plays (<see cref="Tactics"/>).</summary>
public sealed record FightMember(string Id, HitloawCharacter Character, string? Tactics = null);
