using System.Text;
using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

public enum CombatOutcome
{
    /// <summary>Every enemy is dead.</summary>
    Victory,
    /// <summary>The player character is dead, or stable at 0 HP at the mercy of the enemies.</summary>
    Defeat,
    /// <summary>The player character ran away.</summary>
    Escaped,
    /// <summary>Safety stop after <see cref="Fight.MaxRounds"/> rounds.</summary>
    Interrupted,
}

/// <summary>Enemies of an encounter: a monster of the catalog, how many, and how far from the player character they start.</summary>
/// <param name="Name">Name of a nonplayer character of the story (one foe): shown instead of the monster's, see <see cref="Combatant.Npc"/>.</param>
/// <param name="HitPoints">Current Hit Points of each foe of the group (survivors of an earlier fight); null: full.</param>
public sealed record EnemyGroup(string MonsterId, int Count = 1, CombatRange Range = CombatRange.Near, string? Name = null, int? HitPoints = null);

/// <summary>Who is caught unawares by the start of a fight: Disadvantage on their Initiative roll.</summary>
public enum FightSurprise
{
    None,
    /// <summary>Every enemy is surprised.</summary>
    Enemies,
    /// <summary>The player character is surprised.</summary>
    Player,
}

/// <param name="Highlight">
/// Set on decisive moments (killing blow, Critical Hit, character down, notable death saving throw):
/// a short statement of what happened, for the GM to narrate.
/// </param>
public sealed record CombatLogEntry(int Round, LocalizedText Text, LocalizedText? Highlight = null);

/// <summary>
/// An NPC following the hero (a follower): with the stat block of <paramref name="MonsterId"/>, it fights at the party's side,
/// played by the tactics, never commanded, out of the party's defeat; without one (null), it stays out of the fight and only
/// brings the light it holds (<see cref="Fight.Bystanders"/>).
/// </summary>
/// <param name="Name">The NPC's name (given back by <see cref="Fight.FallenAllies"/> when it dies).</param>
/// <param name="LightItemId">Id of a light source it holds lit, or null.</param>
/// <param name="SummonKey">For a creature a spell summoned before the fight: what summoned it (a new one of the same key replaces it).</param>
public sealed record FightAlly(string Name, string? MonsterId, string? LightItemId = null, string? SummonKey = null);

/// <summary>A companion joining a fight on the player character's side: its id in the game, sheet and tactics.</summary>
/// <param name="Id">Id of the companion in the game (given back by <see cref="Fight.CompanionId"/>), a slug.</param>
public sealed record FightCompanion(string Id, CharacterSheet Sheet, CompanionTactics Tactics);

/// <summary>
/// A fight between the player character's party (the player character and their companions) and monsters, resolved by the
/// SRD 5.2.1 rules in zones (see <see cref="CombatRange"/>): the party stands together, each enemy is at a distance from it.
/// Commands act for the current combatant (<see cref="Current"/>); after <see cref="EndTurn"/> the monsters
/// (<see cref="CombatTactics"/>) and the companions (<see cref="CompanionTactics"/>) play until it is the player character's
/// turn again or the fight is over. The rules read the sheet of the <see cref="Actor"/>: the party character whose turn it
/// is, or the one attacking or attacked during another's turn.
/// Everything that happens is written to <see cref="Log"/>; all randomness comes from the given <see cref="IRandomSource"/>.
/// </summary>
public sealed partial class Fight
{
    public const int MaxRounds = 100;
    /// <summary>Id of the player character's combatant.</summary>
    public const string HeroId = "pc";
    private const string CompanionPrefix = "companion:";
    private const string AllyPrefix = "ally:";

    private readonly RulesCatalog _catalog;
    private readonly IRandomSource _random;
    private readonly List<Combatant> _order = [];
    private readonly Dictionary<string, IReadOnlyList<AttackOption>> _monsterOptions = [];
    private readonly List<CombatLogEntry> _log = [];
    private int _turnIndex;
    private int _turnCounter;
    /// <summary>Thief's Reflexes: position in <see cref="_order"/> of the player character's extra round 1 turn, removed once it is taken; null otherwise.</summary>
    private int? _thiefReflexesExtraIndex;
    /// <summary>Set by <see cref="As{T}"/>: the party character the rules are about during another combatant's turn.</summary>
    private Combatant? _actorOverride;

    private Fight(RulesCatalog catalog, IRandomSource random)
    {
        _catalog = catalog;
        _random = random;
    }

    /// <summary>The player character.</summary>
    public Combatant Player { get; private set; } = null!;
    internal RulesCatalog Catalog => _catalog;
    public IReadOnlyList<Combatant> Enemies { get; private set; } = [];
    /// <summary>The player character's companions, in their order of the game.</summary>
    public IReadOnlyList<Combatant> Companions { get; private set; } = [];
    /// <summary>The player character then the companions.</summary>
    public IEnumerable<Combatant> Party => Companions.Prepend(Player);
    /// <summary>The creatures fighting on the party's side with a stat block (followers), in their order.</summary>
    public IReadOnlyList<Combatant> Allies { get; private set; } = [];
    /// <summary>Everyone on the party's side: the party characters, then the allies.</summary>
    public IEnumerable<Combatant> PartySide => Party.Concat(Allies);
    /// <summary>Followers who do not fight (no creature): they only bring the light they hold.</summary>
    public IReadOnlyList<FightAlly> Bystanders { get; private set; } = [];
    /// <summary>Names of the allies killed in this fight (followers who died).</summary>
    public IReadOnlyList<string> FallenAllies => [.. Allies.Where(a => a.Killed && a.Npc is not null).Select(a => a.Npc!)];

    /// <summary>
    /// The creatures summoned during this fight still here and not held by a Concentration (Find Steed's steed): they stay with
    /// the party once it is over.
    /// </summary>
    public IReadOnlyList<Combatant> Summoned => [.. Allies.Where(a => a.SummonKey is not null && a.Npc is null && a.SummonSpell is null && a.SummonItem is null && !a.Dead)];

    /// <summary>
    /// A creature summoned to the party's side during the fight (<paramref name="monster"/>'s stat block): it acts right after
    /// <paramref name="summoner"/> in the initiative order, played by the tactics like the other allies; it replaces the one
    /// the same <paramref name="key"/> summoned before, and vanishes when <paramref name="summoner"/>'s Concentration on
    /// <paramref name="concentrationSpell"/> ends (null: at 0 Hit Points, or with the fight); <paramref name="item"/>: the magic
    /// item that summoned it (it leaves with the fight).
    /// </summary>
    public Combatant AddAlly(LocalizedText name, MonsterDefinition monster, Combatant summoner, string key, string? concentrationSpell = null, string? item = null)
    {
        foreach (var previous in Allies.Where(a => a.SummonKey == key && !a.Dead).ToList())
            Vanish(previous);
        var ally = new Combatant(AllyPrefix + Rpg.Game.World.WorldState.NewId(name[Language.French], _order.Where(c => c.IsAlly).Select(c => c.Id[AllyPrefix.Length..])),
            name, CombatSide.Ally, monster)
        {
            SummonedBy = summoner.Id,
            SummonKey = key,
            SummonSpell = concentrationSpell,
            SummonItem = item,
            HitPoints = monster.HitPoints,
            MaxHitPoints = monster.HitPoints,
            ArmorClass = monster.ArmorClass,
            InitiativeModifier = monster.Initiative,
            Initiative = summoner.Initiative,
        };
        _monsterOptions[ally.Id] = AttackOptions.ForMonster(monster, () => ally.Conditions);
        int at = _order.IndexOf(summoner) + 1;
        _order.Insert(at, ally);
        if (at <= _turnIndex)
            _turnIndex++;
        Allies = [.. Allies, ally];
        Say(LocalizedText.Create(l => l.Pick($"  {name[l]} apparaît aux côtés du groupe ({monster.Name[l]}, PV {ally.HitPoints}, CA {ally.ArmorClass}) ; il agit après {summoner.Name[l]}.",
            $"  {name[l]} appears at the party's side ({monster.Name[l]}, HP {ally.HitPoints}, AC {ally.ArmorClass}); it acts after {summoner.Name[l]}.")));
        return ally;
    }

    /// <summary>A summoned creature disappears (its spell ended, or a new one replaces it): out of the fight, not killed.</summary>
    private void Vanish(Combatant summoned)
    {
        summoned.Dead = true;
        summoned.Vanished = true;
        foreach (var held in _order.Where(c => c.GrappledBy == summoned.Id).ToList())
            EndGrapple(held, new("l’agrippeur a disparu", "the grappler vanished"));
        Say(LocalizedText.Create(l => l.Pick($"  {summoned.Name[l]} disparaît.", $"  {summoned.Name[l]} disappears.")));
    }
    /// <summary>Initiative order.</summary>
    public IReadOnlyList<Combatant> Order => _order;
    public int Round { get; private set; } = 1;
    public Combatant Current => _order[_turnIndex];
    public CombatOutcome? Outcome { get; private set; }
    public bool IsOver => Outcome is not null;
    public IReadOnlyList<CombatLogEntry> Log => _log;

    /// <summary>
    /// The party character whose sheet and features the rules use now: the one attacking, attacked or saving during another
    /// combatant's turn (<see cref="As{T}"/>), else the party character whose turn it is, else the player character.
    /// </summary>
    public Combatant Actor => _actorOverride ?? (_order.Count > 0 && Current.IsPlayer ? Current : Player);

    private CharacterSheet ActorSheet
    {
        get => Actor.Sheet;
        set => Actor.Sheet = value;
    }

    /// <summary>Evaluates <paramref name="evaluate"/> with <paramref name="c"/> as the <see cref="Actor"/> (nothing changes for a monster).</summary>
    private T As<T>(Combatant c, Func<T> evaluate)
    {
        if (!c.IsPlayer || c == Actor)
            return evaluate();
        var saved = _actorOverride;
        _actorOverride = c;
        try
        {
            return evaluate();
        }
        finally
        {
            _actorOverride = saved;
        }
    }

    private void As(Combatant c, Action act) => As(c, () =>
    {
        act();
        return 0;
    });

    /// <summary>The game's id of a companion combatant, or null for another combatant.</summary>
    public static string? CompanionId(Combatant c) => c.IsCompanion && c.Id.StartsWith(CompanionPrefix, StringComparison.Ordinal) ? c.Id[CompanionPrefix.Length..] : null;

    /// <summary>The combatant of the companion of id <paramref name="companionId"/> in the game, or null when it does not fight.</summary>
    public Combatant? CompanionOf(string companionId) => Companions.FirstOrDefault(c => c.Id == CompanionPrefix + companionId);

    /// <summary>XP of the defeated enemies (their lair XP, in a lair fight).</summary>
    public int ExperienceEarned => Enemies.Where(e => e.Dead).Sum(e => ExperienceOf(e, Lair));

    /// <summary>The player character's sheet with the combat's consequences: hit points, conditions, expended uses.</summary>
    public CharacterSheet ResultingSheet => ResultingSheetOf(Player);

    /// <summary>A party character's sheet with the combat's consequences: hit points, conditions, expended uses.</summary>
    // Invisible comes only from the Invisibility spell, tracked in ActiveSpells (it ends with the fight), or from Dust of
    // Disappearance, an item effect on the sheet's clock.
    // Haste's lethargy lasts one turn of the fight.
    // A monster's condition that ends by itself at the start or end of a turn lasts no longer than the fight; one that outlasts
    // it (LastingConditions: the cockatrice's Petrified) goes on the sheet's clock while the character still has it.
    // A monster's spell (Hold Person, Sleep) lasts no longer than the fight either, nor an item's (Dust of Sneezing and Choking:
    // the character breathes again, the Exhaustion levels of choking are removed).
    public CharacterSheet ResultingSheetOf(Combatant c) => Poisons.Settle(c.LastingConditions.Where(l => c.Conditions.Has(l.Condition))
        .Aggregate(ResultingSheetCore(c), (sheet, l) => sheet.WithLastingCondition(l.Condition, l.End, l.Minutes,
            l.While is { } holder ? TimedEffect.Of(holder) : null, l.Wakes)));

    private CharacterSheet ResultingSheetCore(Combatant c) => c.Sheet.WithConditions(c.SpellConditions.Select(Enum.Parse<Condition>)
        .Concat(c.SleepStage > 0 ? [Condition.Incapacitated, Condition.Unconscious] : [])
        .Aggregate(c.TimedConditions.Aggregate(c.Conditions.Without(Condition.Invisible)
        .Without(c.LethargyActive ? Condition.Incapacitated : Condition.Invisible), (state, timed) => state.Without(timed.Condition)), (state, spell) => state.Without(spell))
        is var kept && c.ChokingExhaustion > 0 ? kept.WithExhaustion(Math.Max(0, kept.ExhaustionLevel - c.ChokingExhaustion)) : kept) with
    {
        CurrentHitPoints = c.HitPoints,
        TemporaryHitPoints = c.TemporaryHitPoints,
        BecameMonster = c.BecameMonster ?? c.Sheet.BecameMonster,
        // The Staff of the Python whose snake lives on is picked up again.
        Inventory = [.. c.Sheet.Inventory, .. ReturningItems(c).Select(item => new InventoryEntry(item))],
        // Wild Shape lasts its hours unless left in the fight; a Rage ends with it (no more attacks to keep it).
        WildShapeForm = c.WildShapeForm,
        Raging = false,
    };

    /// <summary>Creates the combatants, rolls initiative and plays the monsters (and companions) acting before the player character.</summary>
    /// <param name="companions">The player character's companions (one at 0 Hit Points stays out of the fight).</param>
    /// <param name="allies">NPCs following the hero who fight at the party's side (<see cref="FightAlly"/>).</param>
    public static Fight Start(RulesCatalog catalog, CharacterSheet sheet, IEnumerable<EnemyGroup> enemies, IRandomSource random,
        FightSurprise surprise = FightSurprise.None, LightLevel light = LightLevel.Bright, LocalizedText? intro = null,
        IReadOnlyList<FightCompanion>? companions = null, FightCover cover = FightCover.None, IReadOnlyList<FightAlly>? allies = null,
        bool sunlight = false, bool underwater = false, bool lair = false)
    {
        var combat = new Fight(catalog, random) { Light = light, Sunlight = sunlight && light == LightLevel.Bright && !underwater, Underwater = underwater, Lair = lair, Cover = cover };
        combat.Setup(Equipment.Upgrade(sheet, catalog), companions ?? [], enemies.ToList(), surprise, intro, allies ?? []);
        return combat;
    }

    /// <summary>Restores a fight saved with <see cref="Save"/>; <paramref name="random"/> continues the game's dice sequence.</summary>
    public static Fight Restore(RulesCatalog catalog, FightState state, IRandomSource random)
    {
        var fight = new Fight(catalog, random)
        {
            Round = state.Round,
            Outcome = state.Outcome,
            _turnIndex = state.TurnIndex,
            _turnCounter = state.TurnCounter,
            _thiefReflexesExtraIndex = state.ThiefReflexesExtraIndex,
            Light = state.Light,
            Sunlight = state.Sunlight,
            Underwater = state.Underwater,
            Lair = state.Lair,
            Cover = state.Cover,
        };
        fight._lingering.AddRange(state.LingeringAreas ?? []);
        int index = 0;
        foreach (var saved in state.Combatants)
        {
            // Thief's Reflexes: the extra round 1 turn is the same character object as the normal one, not a second hero.
            if (index == state.ThiefReflexesExtraIndex)
            {
                fight._order.Add(fight._order.First(c => c.IsHero));
                index++;
                continue;
            }
            var monster = saved.MonsterId is { } id
                ? catalog.Monsters.GetValueOrDefault(id) ?? throw new InvalidDataException($"Unknown monster in saved fight: \"{id}\".")
                : null;
            var combatant = saved.ToCombatant(monster);
            fight._order.Add(combatant);
            if (monster is not null)
                fight._monsterOptions[combatant.Id] = AttackOptions.ForMonster(monster, () => combatant.Conditions);
            if (combatant.IsHero)
                combatant.Sheet = Equipment.Upgrade(state.Sheet, catalog);
            else if (combatant.IsPlayer)
                combatant.Sheet = Equipment.Upgrade(saved.Sheet ?? throw new InvalidDataException($"Companion without a sheet in saved fight: \"{combatant.Id}\"."), catalog);
            index++;
        }
        fight.Player = fight._order.Single(c => c.IsHero);
        var companionOrder = state.CompanionIds ?? [];
        fight.Companions = fight._order.Where(c => c.IsCompanion).OrderBy(c => companionOrder.ToList().IndexOf(c.Id)).ToList();
        fight.Enemies = state.EnemyIds.Select(fight.Find).ToList();
        fight.Allies = (state.AllyIds ?? []).Select(fight.Find).ToList();
        fight.Bystanders = state.Bystanders ?? [];
        fight._log.AddRange(state.Log);
        return fight;
    }

    public FightState Save() => new()
    {
        Sheet = Player.Sheet,
        Round = Round,
        TurnIndex = _turnIndex,
        TurnCounter = _turnCounter,
        ThiefReflexesExtraIndex = _thiefReflexesExtraIndex,
        Outcome = Outcome,
        Combatants = _order.Select(CombatantState.From).ToList(),
        EnemyIds = Enemies.Select(e => e.Id).ToList(),
        CompanionIds = Companions.Count == 0 ? null : Companions.Select(c => c.Id).ToList(),
        AllyIds = Allies.Count == 0 ? null : Allies.Select(c => c.Id).ToList(),
        Bystanders = Bystanders.Count == 0 ? null : Bystanders,
        Log = _log.ToList(),
        Light = Light,
        Sunlight = Sunlight,
        Underwater = Underwater,
        Lair = Lair,
        Cover = Cover,
        LingeringAreas = _lingering.Count == 0 ? null : _lingering.ToList(),
    };

    /// <summary>A party character's combatant from its sheet (its state at the start of the fight).</summary>
    private Combatant Character(string id, CharacterSheet sheet, CompanionTactics? tactics)
    {
        var stats = Evaluate(sheet);
        var c = new Combatant(id, LocalizedText.Invariant(sheet.Name), CombatSide.Player, null)
        {
            Tactics = tactics,
            HitPoints = Math.Clamp(sheet.CurrentHitPoints, 0, stats.MaxHitPoints),
            MaxHitPoints = stats.MaxHitPoints,
            TemporaryHitPoints = sheet.TemporaryHitPoints,
            ArmorClass = stats.ArmorClass.Total,
            Conditions = sheet.ActiveSpells.Any(Spellcasting.InvisibilityEffects.Contains) || Consumables.InvisibleBy(sheet, _catalog) is not null ? sheet.Conditions.With(Condition.Invisible) : sheet.Conditions,
            InitiativeModifier = stats.InitiativeModifier,
        };
        c.Sheet = sheet;
        // Asleep from a poison or a monster before the fight: damage or a shake wakes them up.
        if (c.HitPoints > 0 && Poisons.SleepingFrom(sheet, _catalog) is { } sleep)
            c.PoisonSleep = sleep.Item.Id;
        else if (c.HitPoints > 0 && sheet.Slumbers)
            c.PoisonSleep = SlumberId;
        // A condition that lasts while another one does (Paralyzed while Poisoned) ends in the fight with it.
        c.LastingConditions = [.. sheet.Effects.Where(e => e.Condition is not null && e.Source is { } source && new TimedEffect(source).Condition is not null)
            .Select(e => new LastingCondition(e.Condition!.Value, e.EndsWith, e.Minutes, e.Wakes, new TimedEffect(e.Source!).Condition))];
        // Wild Shape or a Rage taken before the fight goes on in it.
        if (sheet.WildShapeForm is { } form && _catalog.Monsters.ContainsKey(form))
        {
            c.WildShapeForm = form;
            c.TemporaryHitPoints = Math.Max(c.TemporaryHitPoints, Math.Max(1, StatsOf(c).ClassLevel("druid")));
            c.ArmorClass = _catalog.Monsters[form].ArmorClass;
        }
        if (sheet.Raging)
            c.Raging = true;
        return c;
    }

    private void Setup(CharacterSheet sheet, IReadOnlyList<FightCompanion> companions, List<EnemyGroup> groups, FightSurprise surprise, LocalizedText? intro,
        IReadOnlyList<FightAlly> allies)
    {
        if (groups.Count == 0 || groups.Sum(g => g.Count) == 0)
            throw new LocalizedException("Un combat demande au moins un adversaire.", "A fight needs at least one enemy.");

        Player = Character(HeroId, sheet, null);
        if (Player.HitPoints == 0)
            throw new LocalizedException($"{sheet.Name} est à 0 point de vie et ne peut pas combattre.", $"{sheet.Name} is at 0 Hit Points and cannot fight.");
        if (companions.Select(c => c.Id).Distinct(StringComparer.Ordinal).Count() != companions.Count)
            throw new ArgumentException("Duplicate companion ids.", nameof(companions));
        Companions = companions
            .Select(c => Character(CompanionPrefix + c.Id, Equipment.Upgrade(c.Sheet, _catalog), c.Tactics))
            .Where(c => c.HitPoints > 0)
            .ToList();

        var enemies = new List<Combatant>();
        var totals = groups.GroupBy(g => g.MonsterId).ToDictionary(g => g.Key, g => g.Sum(x => x.Count));
        var numbers = new Dictionary<string, int>();
        foreach (var group in groups)
        {
            var monster = _catalog.Monsters.GetValueOrDefault(group.MonsterId)
                ?? throw new LocalizedException($"Monstre inconnu : « {group.MonsterId} ».", $"Unknown monster: \"{group.MonsterId}\".");
            for (int i = 0; i < group.Count; i++)
            {
                int number = numbers[monster.Id] = numbers.GetValueOrDefault(monster.Id) + 1;
                bool several = totals[monster.Id] > 1;
                var name = group.Name is { } npc ? LocalizedText.Invariant(group.Count > 1 ? $"{npc} {i + 1}" : npc)
                    : several ? LocalizedText.Create(l => $"{monster.Name[l]} {number}") : monster.Name;
                var enemy = new Combatant(several ? $"{monster.Id}-{number}" : monster.Id, name, CombatSide.Enemy, monster)
                {
                    Npc = group.Name,
                    HitPoints = Math.Clamp(group.HitPoints ?? monster.HitPoints, 1, monster.HitPoints),
                    MaxHitPoints = monster.HitPoints,
                    ArmorClass = monster.ArmorClass,
                    InitiativeModifier = monster.Initiative,
                    Range = group.Range,
                };
                foreach (var innate in monster.Traits.OfType<InnateConditionTrait>())
                    enemy.Conditions = enemy.Conditions.With(innate.Condition);
                _monsterOptions[enemy.Id] = AttackOptions.ForMonster(monster, () => enemy.Conditions);
                enemies.Add(enemy);
            }
        }
        Enemies = enemies;

        var allyCombatants = new List<Combatant>();
        Bystanders = [.. allies.Where(a => a.MonsterId is null && a.LightItemId is not null)];
        foreach (var ally in allies.Where(a => a.MonsterId is not null))
        {
            var monster = _catalog.Monsters.GetValueOrDefault(ally.MonsterId!)
                ?? throw new LocalizedException($"Monstre inconnu : « {ally.MonsterId} ».", $"Unknown monster: \"{ally.MonsterId}\".");
            var combatant = new Combatant(AllyPrefix + Rpg.Game.World.WorldState.NewId(ally.Name, allyCombatants.Select(a => a.Id[AllyPrefix.Length..])),
                LocalizedText.Invariant(ally.Name), CombatSide.Ally, monster)
            {
                Npc = ally.Name,
                LightItemId = ally.LightItemId,
                SummonKey = ally.SummonKey,
                HitPoints = monster.HitPoints,
                MaxHitPoints = monster.HitPoints,
                ArmorClass = monster.ArmorClass,
                InitiativeModifier = monster.Initiative,
            };
            _monsterOptions[combatant.Id] = AttackOptions.ForMonster(monster, () => combatant.Conditions);
            allyCombatants.Add(combatant);
        }
        Allies = allyCombatants;

        if (intro is not null)
            Say(intro);
        SayLighting();
        SayCover();

        // Initiative: a Dexterity check, with Disadvantage for the surprised. Ties: higher modifier first, then the player
        // character, then creation order.
        if (surprise != FightSurprise.None)
            Say(LocalizedText.Create(l => surprise == FightSurprise.Enemies
                ? l.Pick("Surprise : les adversaires sont pris au dépourvu (Désavantage à leur jet d’Initiative).",
                    "Surprise: the enemies are caught unawares (Disadvantage on their Initiative roll).")
                : Companions.Count == 0
                    ? l.Pick($"Surprise : {Player.Name[l]} est pris au dépourvu (Désavantage à son jet d’Initiative).",
                        $"Surprise: {Player.Name[l]} is caught unawares (Disadvantage on their Initiative roll).")
                    : l.Pick($"Surprise : {Player.Name[l]} et ses compagnons sont pris au dépourvu (Désavantage à leur jet d’Initiative).",
                        $"Surprise: {Player.Name[l]} and their companions are caught unawares (Disadvantage on their Initiative roll).")));
        // Ties: the player character, then the companions, then the enemies, in creation order.
        var rolls = new List<(Combatant Combatant, int Index)>();
        foreach (var member in PartySide.ToList())
        {
            member.Initiative = RollInitiative(member, surprise == FightSurprise.Player);
            rolls.Add((member, rolls.Count));
        }
        foreach (var enemy in enemies)
        {
            enemy.Initiative = RollInitiative(enemy, surprise == FightSurprise.Enemies);
            rolls.Add((enemy, rolls.Count));
        }
        _order.AddRange(rolls
            .OrderByDescending(r => r.Combatant.Initiative)
            .ThenByDescending(r => r.Combatant.InitiativeModifier)
            .ThenBy(r => r.Index)
            .Select(r => r.Combatant));
        // Thief's Reflexes: a second turn during round 1, at Initiative minus 10 (the same character, not a second hero).
        if (StatsOf(Player).ThiefsReflexesSource is { } reflexes)
            _thiefReflexesExtraIndex = InsertThiefsReflexesTurn(reflexes);
        Say(LocalizedText.Create(l => l.Pick("Ordre d’Initiative : ", "Initiative order: ")
            + string.Join(", ", _order.Select(c => $"{c.Name[l]} {c.Initiative}"))));

        foreach (var member in Party.ToList())
        {
            if (!As(member, UncannyMetabolism))
                As(member, PerfectFocus);
            As(member, PersistentRageRefresh);
            As(member, BoonOfFateRefresh);
            As(member, SuperiorInspirationRefresh);
            // Evergreen Wild Shape (Archdruid, level 20): a Wild Shape use is regained when rolling Initiative with none left.
            ApplyEvergreenWildShape(member);
        }
        _turnIndex = 0;
        BeginTurn();
        RunUntilPlayer();
    }

    /// <summary>Rolls the Initiative of <paramref name="combatant"/> and logs the dice ("Thorin, Initiative : [14] +2 DEX = 16").</summary>
    private int RollInitiative(Combatant combatant, bool surprised)
    {
        var setup = combatant.IsPlayer
            ? As(combatant, PlayerInitiative)
            : MonsterTest(combatant, D20TestSpec.Check(Ability.Dexterity), new("Initiative", "Initiative"), combatant.InitiativeModifier);
        if (surprised)
            setup.AddAdvantage(new("surpris", "surprised"), RollMode.Disadvantage);
        // Conditions: Incapacitated → Disadvantage, Invisible → Advantage on the Initiative roll.
        if (combatant.Incapacitated)
            setup.AddAdvantage(RulesText.Name(Condition.Incapacitated), RollMode.Disadvantage);
        if (combatant.Conditions.Has(Condition.Invisible))
            setup.AddAdvantage(RulesText.Name(Condition.Invisible), RollMode.Advantage);
        var result = D20TestResolver.Resolve(setup, _random);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, LocalizedText.Create(lang => $"{combatant.Name[lang]}, Initiative"))[l]));
        return result.Total;
    }

    private D20TestSetup PlayerInitiative()
    {
        var setup = Stats().BuildTest(D20TestSpec.Check(Ability.Dexterity));
        if (Stats().RemarkableAthleteSource is { } athlete)
            setup.AddAdvantage(athlete, RollMode.Advantage);
        if (Stats().InitiativeAdvantageSource is { } warned)
            setup.AddAdvantage(warned, RollMode.Advantage);
        foreach (var bonus in Stats().InitiativeBonuses)
            setup.AddModifier(bonus.Source, bonus.Value);
        return setup;
    }

    // ───────────────────────────── Information ─────────────────────────────

    /// <summary>The <see cref="Actor"/>'s statistics (the player character's when no other party character acts).</summary>
    public CharacterStats Stats() => StatsOf(Actor);

    /// <summary>A party character's statistics with the fight's hit points and conditions.</summary>
    public CharacterStats StatsOf(Combatant c) => Evaluate(c.Sheet.WithConditions(c.Conditions) with { CurrentHitPoints = c.HitPoints });

    private CharacterStats Evaluate(CharacterSheet sheet)
    {
        var evaluation = CharacterEvaluator.Evaluate(sheet, _catalog);
        if (evaluation.Stats is null || evaluation.Errors.Count > 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Fiche de {sheet.Name} invalide : ", $"Invalid character sheet for {sheet.Name}: ")
                + string.Join(" ", evaluation.Errors.Select(e => e[l]))));
        return evaluation.Stats;
    }

    public IReadOnlyList<AttackOption> AttacksOf(Combatant combatant) =>
        !combatant.IsPlayer ? FormOf(combatant) is { } form ? [.. _monsterOptions[combatant.Id].Where(o => o.Forms.Count == 0 || o.Forms.Contains(form.Id))] : _monsterOptions[combatant.Id]
        // Wild Shape: the Beast's attacks.
        : WildShapeBeastOf(combatant) is { } beast ? AttackOptions.ForMonster(beast, () => combatant.Conditions)
        : AttackOptions.ForCharacter(() => StatsOf(combatant), _catalog);

    public Combatant Find(string id) =>
        _order.FirstOrDefault(c => c.Id == id)
        ?? throw new LocalizedException($"Combattant inconnu : « {id} ».", $"Unknown combatant: \"{id}\".");

    /// <summary>
    /// Distance band between two combatants. The battlefield is a line of bands seen from the player character (who stays at
    /// 0): an enemy stands at its <see cref="Combatant.Range"/> (0 melee, 1 near, 2 far), a member of the party's side at its
    /// <see cref="Combatant.Advance"/> (0 with the player character, more when it stepped forward on its own); the band
    /// between two of them is how many bands apart they are (far at most).
    /// </summary>
    public static CombatRange RangeBetween(Combatant a, Combatant b) =>
        (CombatRange)Math.Min((int)CombatRange.Far, Math.Abs(BandIndex(a) - BandIndex(b)));

    /// <summary>Where a combatant stands on the line of bands (<see cref="RangeBetween"/>).</summary>
    internal static int BandIndex(Combatant c) => c.OnPartySide ? c.Advance : (int)c.Range;

    /// <summary>The band between the <see cref="Actor"/> (the party character acting now) and <paramref name="other"/>.</summary>
    internal CombatRange RangeOf(Combatant other) => RangeBetween(Actor, other);

    /// <summary>
    /// <paramref name="enemy"/> pushed one band away from <paramref name="from"/> (a shove, Push, a thunderous blast): beyond
    /// it on the line, farther from the party when it stood with them.
    /// </summary>
    internal static void PushAway(Combatant from, Combatant enemy)
    {
        int at = BandIndex(enemy), source = BandIndex(from);
        enemy.Range = (CombatRange)Math.Clamp(at >= source ? at + 1 : at - 1, (int)CombatRange.Melee, (int)CombatRange.Far);
    }

    public IEnumerable<Combatant> Opponents(Combatant combatant) =>
        combatant.OnPartySide ? Enemies.Where(e => !e.Dead) : PartySide.Where(p => !p.Dead);

    public int Speed(Combatant combatant)
    {
        // Freedom of Movement: a grappled creature slips free for 5 feet of its movement (BeginTurn, Escape).
        if (combatant.Conditions.Has(Condition.Restrained)
            || combatant.Conditions.Has(Condition.Grappled) && (FreedomOfMovement(combatant) is null || combatant.SwallowedBy is not null))
            return 0;
        // In the saddle, the rider moves at the mount's Speed.
        if (MountOf(combatant) is { IsDown: false } mount)
            return Speed(mount);
        // A Fly Speed (a monster's, a character's: Winged Boots, Fly, Dragon Wings): the better of the two.
        int speed = !combatant.IsPlayer ? Math.Max(FormOf(combatant)?.Speed ?? combatant.Monster!.Speed, combatant.Monster!.FlySpeed)
            : (WildShapeBeastOf(combatant) is { } beast ? Math.Max(beast.Speed, beast.FlySpeed)
                : Math.Max(StatsOf(combatant).Speed, Math.Max(StatsOf(combatant).FlySpeed, combatant.DragonWingsActive ? 60 : 0)))
                - 5 * combatant.Conditions.ExhaustionLevel;
        // Underwater: the Swim Speed, or half the Speed without one (swimming costs 1 extra foot per foot).
        if (Underwater)
            speed = SwimSpeed(combatant) is > 0 and var swim ? swim - (combatant.IsPlayer ? 5 * combatant.Conditions.ExhaustionLevel : 0) : speed / 2;
        if (combatant.SlowedBy is not null)
            speed -= 10;
        if (combatant.HamstrungBy is not null)
            speed -= 15;
        if (combatant.IsPlayer && HasEffect(combatant, "haste"))
            speed *= 2;
        if (combatant.LethargyActive)
            speed = 0;
        // Slowing Breath.
        if (combatant.Slowed)
            speed /= 2;
        // Spirit Guardians: an enemy's Speed is halved in the Emanation (the melee band).
        if (combatant.IsEnemy && InSpiritGuardians(combatant))
            speed /= 2;
        // A monster's Spirit Guardians: a party creature's Speed is halved in melee with it.
        if (combatant.OnPartySide && InMonsterSpiritGuardians(combatant))
            speed /= 2;
        return Math.Max(0, speed);
    }

    /// <summary>A party character's Spirit Guardians are up (their Emanation covers the melee band).</summary>
    public bool SpiritGuardiansUp => Party.Any(p => !p.Dead && HasEffect(p, SpiritGuardiansId));

    /// <summary>Whether <paramref name="enemy"/> stands in the Emanation of a party character's Spirit Guardians (in melee with them).</summary>
    public bool InSpiritGuardians(Combatant enemy) =>
        Party.Any(p => !p.Dead && HasEffect(p, SpiritGuardiansId) && RangeBetween(p, enemy) == CombatRange.Melee);

    private const string SpiritGuardiansId = "spirit-guardians";

    /// <summary>
    /// Movement <paramref name="mover"/> needs to go from <paramref name="from"/> to the adjacent band <paramref name="to"/>:
    /// <see cref="CombatRanges.StepCost"/>, and for an enemy stepping into melee while Spirit Guardians are up, 10 feet more
    /// (the last 10 feet are inside the 15-foot Emanation, where its Speed is halved: the game's reading on bands), and 10 feet
    /// more for an enemy on the ground stepping into an area left there (Grease's Difficult Terrain, a 10-foot square).
    /// </summary>
    public int StepCostFor(Combatant mover, CombatRange from, CombatRange to) =>
        CombatRanges.StepCost(from, to) + (mover.IsEnemy && to == CombatRange.Melee && from == CombatRange.Near && SpiritGuardiansUp ? 10 : 0)
            + (mover.IsEnemy && _lingering.Any(a => a.Band == to && a.CasterId is null) && OnTheGround(mover) ? 10 : 0);

    public int RemainingSecondWinds => Stats().SecondWind is { } feature ? Stats().RemainingUses(feature) : 0;

    /// <summary>Uses of Action Surge left (Fighter level 2), 0 without the feature.</summary>
    public int RemainingActionSurges => Stats().ActionSurge is { } feature ? Stats().RemainingUses(feature) : 0;

    /// <summary>Rogue Cunning Action: the player character may Dash or Disengage as a Bonus Action.</summary>
    public bool HasCunningAction => Stats().CunningActionSource is not null;

    /// <summary>Whether <paramref name="c"/> can Disengage as a Bonus Action (Nimble Escape, Cunning Action).</summary>
    public bool CanDisengageAsBonus(Combatant c) =>
        c.Monster?.Has<NimbleEscapeTrait>() == true || (c.IsPlayer && StatsOf(c).CunningActionSource is not null);

    // ───────────────────────────── Turn flow ─────────────────────────────

    private void BeginTurn()
    {
        var c = Current;
        _turnCounter++;
        c.ActionUsed = c.BonusActionUsed = c.ReactionUsed = c.Disengaged = c.Dodging = false;
        // Boon of the Night Spirit, Merge with Shadows: Invisible until the start of this turn (the game's rule).
        if (c.NightSpiritHiding)
        {
            c.NightSpiritHiding = false;
            c.Conditions = c.Conditions.Without(Condition.Invisible);
        }
        c.CleaveUsed = c.NickUsed = c.LightExtraAttackUsed = c.SurgeUsed = c.HasteActionUsed = false;
        c.AttacksLeft = 0;
        c.AttacksMade = [];
        c.FreeInteractionUsed = false;
        c.AttackManipulations = 0;
        c.LightAttackItemId = null;
        c.CunningStrike = null;
        c.CunningStrike2 = null;
        c.SteadyAimSpeedZero = false;
        c.PlayedPipes = false;
        c.DisplacementSuppressed = false;
        c.Reckless = false;
        c.BrutalStrike = null;
        c.BrutalStrike2 = null;
        c.TacticalMaster = null;
        c.PendingSmite = null;
        c.PendingSmiteSlot = null;
        c.StunPending = false;
        c.PendingHurl = false;
        // Devious Strikes, Daze: pending from a failed save at the end of the Rogue's turn, it applies for this one turn.
        c.Dazed = c.DazedPending;
        c.DazedPending = false;
        if (c.Readied)
            EndReady(c);
        if (c.IsPlayer)
            EndStunningStrikes(c);
        foreach (var other in _order)
        {
            if (other.SappedBy == c.Id) other.SappedBy = null;
            if (other.SlowedBy == c.Id) other.SlowedBy = null;
            if (other.HamstrungBy == c.Id) other.HamstrungBy = null;
            if (other.HelpedBy == c.Id) other.HelpedBy = null;
            // Improved Brutal Strike: Staggering Blow's bar on Opportunity Attacks and Sundering Blow's bonus expire unused at the start of the Barbarian's next turn.
            if (other.StaggeringBlowBy == c.Id) other.StaggeringBlowBy = null;
            if (other.SunderingBlowBy == c.Id) other.SunderingBlowBy = null;
        }
        CheckGrapples();
        c.MountActionUsed = false;
        CheckRiders();
        if (c.Lethargic)
        {
            c.Lethargic = false;
            c.LethargyActive = true;
            c.Conditions = c.Conditions.With(Condition.Incapacitated);
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} est en proie à la léthargie de Hâte (Neutralisé, Vitesse 0).", $"{c.Name[l]} is struck by Haste’s lethargy (Incapacitated, Speed 0).")));
        }
        // Freedom of Movement: a grappled character (restrained by the hold too) slips free at once, for 5 feet of movement.
        bool slips = !c.Incapacitated && FreedomOfMovement(c) is not null && GrapplerOf(c) is not null && c.SwallowedBy is null;
        if (slips)
        {
            c.MovementLeft = FreedomEscapeFeet;
            FreeFromGrapple(c, FreedomOfMovement(c)!);
        }
        c.MovementLeft = Math.Max(0, Speed(c) - (slips ? FreedomEscapeFeet : 0));
        RegainLegendaryActions(c);
        if (c.Dazed)
        {
            c.MovementLeft = 0;
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} est hébété (Coups vicieux) : pas de déplacement, une action ou une action Bonus mais pas les deux.",
                $"{c.Name[l]} is dazed (Devious Strikes): no movement, an action or a Bonus Action but not both.")));
        }
        HeroicWarrior(c);
        HeroicRally(c);
        BeginTurnSpells(c);
        BurnAtTurnStart(c);
        ExpireConditions(c, atEnd: false);
        Regenerate(c);
        TurnStartAuras(c);
        ConditionTurnDamage(c);
        HoldDamage(c);

        if (c.IsPlayer && c.HitPoints == 0 && !c.Dead && !c.Stable)
            DeathSave(c);
        // Persistent Rage: Incapacitated alone no longer ends it, only Unconscious.
        if (c.Raging && (StatsOf(c).PersistentRage is null ? c.Incapacitated : c.Conditions.Has(Condition.Unconscious)))
            EndRage(c, c.Conditions.Has(Condition.Unconscious) ? new("Inconscient", "Unconscious") : new("Neutralisé", "Incapacitated"));
        if (c.IsPlayer && c.WildShapeForm is not null && c.Incapacitated)
            EndWildShape(c, new("Neutralisé", "Incapacitated"));

        if (!c.Incapacitated && c.Conditions.Has(Condition.Prone) && c.MovementLeft >= Speed(c) / 2 && Speed(c) > 0)
        {
            c.MovementLeft -= Speed(c) / 2;
            c.Conditions = c.Conditions.Without(Condition.Prone);
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} se relève.", $"{c.Name[l]} stands up.")));
        }
    }

    /// <summary>Ends the current combatant's turn, then plays the monsters and companions until the player character can act or the fight ends.</summary>
    public void EndTurn()
    {
        EnsureNotOver();
        FinishTurn();
        RunUntilPlayer();
    }

    private void FinishTurn()
    {
        var c = Current;
        if (c.IsEnemy)
            Digest(c);
        // A Transparent monster that took its turn has moved or acted: the party has seen it.
        if (c.IsEnemy && !c.Incapacitated)
            c.Noticed = true;
        if (!c.IsPlayer)
            DamageAuras(c);
        EndTurnSpells(c);
        LingeringAtTurnEnd(c);
        PipesAtTurnEnd(c);
        ExpireConditions(c, atEnd: true);
        EndHindrances(c);
        SeverLimbs();
        HydraHeads(c);
        SelfRestoration(c);
        // Persistent Rage: lasts its 10 minutes without needing to be extended; only Unconscious ends it early.
        if (c.Raging && (StatsOf(c).PersistentRage is not null
                ? c.Conditions.Has(Condition.Unconscious)
                : c.RageKeptTurn != _turnCounter || c.Incapacitated))
            EndRage(c, c.Conditions.Has(Condition.Unconscious) ? new("Inconscient", "Unconscious")
                : c.Incapacitated ? new("Neutralisé", "Incapacitated") : new("ni attaque ni prolongation à ce tour", "no attack nor extension this turn"));
        if (c.LethargyActive)
        {
            c.LethargyActive = false;
            c.Conditions = c.Conditions.Without(Condition.Incapacitated);
        }
        if (c.VexTargetId is not null && --c.VexTurns <= 0)
            c.VexTargetId = null;
        if (!IsOver)
            ResolveLegendaryActions(c);
        // Studied Attacks: the Advantage it readied expires unused before the end of this (its own) next turn.
        if (c.StudiedTargetId is not null && --c.StudiedTurns <= 0)
            c.StudiedTargetId = null;

        int finishedIndex = _turnIndex;
        _turnIndex = (_turnIndex + 1) % _order.Count;
        // Thief's Reflexes: the extra round 1 turn is removed once taken, so later rounds only see the normal turn.
        if (_thiefReflexesExtraIndex == finishedIndex)
        {
            _order.RemoveAt(finishedIndex);
            if (_turnIndex > finishedIndex)
                _turnIndex--;
            _thiefReflexesExtraIndex = null;
        }
        if (_turnIndex == 0)
        {
            Round++;
            foreach (var fallen in PartySide.Where(p => p.IsPlayer && p.Dead))
                fallen.DeadRounds++;
            if (Round > MaxRounds)
                Finish(CombatOutcome.Interrupted);
            else
                Say(LocalizedText.Create(l => $"— Round {Round} —"));
        }
        if (!IsOver)
            BeginTurn();
    }

    private void RunUntilPlayer()
    {
        while (!IsOver)
        {
            var c = Current;
            // A party character who obeys a monster's Command does nothing this turn.
            if (c.IsPlayer && c.SkipTurn && !c.IsDown)
            {
                c.SkipTurn = false;
                Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} obéit à l’Injonction et ne fait rien.", $"{c.Name[l]} obeys the Command and does nothing.")));
                FinishTurn();
                continue;
            }
            // A dominated party character obeys its dominator; a confused one may do nothing (1d10 of 1 to 6).
            if (c.IsPlayer && !c.IsDown && !c.Incapacitated && c.Dominated && c.Conditions.Has(Condition.Charmed))
            {
                Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]}, dominé, obéit à {Find(c.CharmedBy ?? c.Id).Name[l]} et ne fait rien.", $"{c.Name[l]}, dominated, obeys {Find(c.CharmedBy ?? c.Id).Name[l]} and does nothing.")));
                FinishTurn();
                continue;
            }
            if (c.IsPlayer && !c.IsDown && !c.Incapacitated && c.ConfusedDc > 0 && ConfusedLosesTurn(c))
            {
                FinishTurn();
                continue;
            }
            if (c.IsHero && !c.Incapacitated)
                return;
            // A controlled mount acts on its rider's turn.
            if (c.IsAlly && !c.Dead && RiderOf(c) is not null)
            {
                FinishTurn();
                continue;
            }
            if (c.IsPlayer)
            {
                if (!c.IsDown && c.Incapacitated)
                    Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne peut pas agir.", $"{c.Name[l]} cannot act.")));
                else if (!c.IsDown)
                    CompanionTactics.PlayTurn(this, c);
            }
            else if (c.IsAlly)
            {
                if (!c.Dead && (c.Incapacitated || c.SkipTurn))
                {
                    c.SkipTurn = false;
                    Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne peut pas agir.", $"{c.Name[l]} cannot act.")));
                }
                else if (!c.Dead && !PutOutFire(c) && !EscapeGrapple(c))
                    CombatTactics.PlayAllyTurn(this, c);
            }
            else if (!c.Dead)
            {
                if (!c.Incapacitated && !c.SkipTurn && CheckMorale(c))
                    Rout(c);
                else if ((c.Incapacitated && c.TurnedUntilRound > 0) || (c.Fleeing && !c.Incapacitated))
                    Flee(c);
                else if (c.Incapacitated)
                    Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne peut pas agir.", $"{c.Name[l]} cannot act.")));
                else if (c.SkipTurn)
                {
                    c.SkipTurn = false;
                    Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} obéit à l’Injonction et ne fait rien.", $"{c.Name[l]} obeys the Command and does nothing.")));
                }
                else if (c.ConfusedDc > 0 && ConfusedLosesTurn(c))
                {
                }
                else if (c.Conditions.Has(Condition.Charmed))
                    Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]}, charmé, ne combat pas.", $"{c.Name[l]}, charmed, does not fight.")));
                else if (!PutOutFire(c) && !EscapeGrapple(c))
                    CombatTactics.PlayMonsterTurn(this, c);
            }
            if (!IsOver)
                FinishTurn();
        }
    }

    private void DeathSave(Combatant c)
    {
        var stats = StatsOf(c);
        var setup = new D20TestSetup(D20TestSpec.Save(Ability.Constitution, 10)) { RerollNaturalOnesSource = stats.RerollNaturalOnesSource };
        // Survivor, Defy Death: Advantage on Death Saving Throws.
        if (stats.SurvivorSource is { } survivor)
            setup.AddAdvantage(survivor, RollMode.Advantage);
        var result = D20TestResolver.Resolve(setup, _random);
        // Survivor, Defy Death: 18-20 gains the benefit of rolling a 20 (the displayed roll stays the real one).
        if (stats.SurvivorSource is not null && result.Natural is >= 18 and < 20)
            result = result with { Natural = 20 };
        // Periapt of Wound Closure: a roll of 9 or lower becomes a 10.
        int natural = result.Natural;
        LocalizedText raised = LocalizedText.Empty;
        if (stats.DeathSaveMinimum is { } floor && natural < floor.Minimum)
        {
            natural = floor.Minimum;
            raised = LocalizedText.Create(l => $" → {floor.Minimum} ({floor.Source[l]})");
        }
        LocalizedText outcome;
        LocalizedText? highlight = null;
        if (result.Natural == 20)
        {
            c.HitPoints = 1;
            c.DeathSaveSuccesses = c.DeathSaveFailures = 0;
            c.Conditions = c.Conditions.Without(Condition.Unconscious);
            outcome = new("20 naturel : regagne 1 point de vie et reprend connaissance !", "natural 20: regains 1 Hit Point and wakes up!");
            highlight = LocalizedText.Create(l => l.Pick(
                $"{c.Name[l]}, à terre, reprend connaissance avec 1 point de vie (20 naturel au jet de sauvegarde contre la mort).",
                $"{c.Name[l]}, down, wakes up with 1 Hit Point (natural 20 on a death saving throw)."));
        }
        else
        {
            if (natural >= 10)
                c.DeathSaveSuccesses++;
            else
                c.DeathSaveFailures += natural == 1 ? 2 : 1;

            if (c.DeathSaveFailures >= 3)
            {
                c.Dead = true;
                outcome = new("troisième échec : meurt.", "third failure: dies.");
                highlight = LocalizedText.Create(l => l.Pick($"{c.Name[l]} succombe à ses blessures.", $"{c.Name[l]} succumbs to their wounds."));
            }
            else if (c.DeathSaveSuccesses >= 3)
            {
                c.Stable = true;
                outcome = new("troisième réussite : Stabilisé.", "third success: Stable.");
                highlight = LocalizedText.Create(l => l.Pick($"{c.Name[l]} se stabilise, inconscient mais hors de danger de mort.", $"{c.Name[l]} becomes Stable, unconscious but out of mortal danger."));
            }
            else
            {
                outcome = LocalizedText.Create(l => (natural >= 10 ? l.Pick("réussite", "success") : l.Pick("échec", "failure"))
                    + l.Pick($" ({c.DeathSaveSuccesses} réussite(s), {c.DeathSaveFailures} échec(s)).", $" ({c.DeathSaveSuccesses} success(es), {c.DeathSaveFailures} failure(s))."));
            }
        }
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — jet de sauvegarde contre la mort : ", $"{c.Name[l]} — death saving throw: ")
            + Dice(result) + raised[l] + " → " + outcome[l]), highlight);
        CheckOutcome();
    }

    // ───────────────────────────── Actions ─────────────────────────────

    /// <summary>Attack action (or one more attack of a Multiattack) against a target.</summary>
    /// <param name="draw">
    /// A carried weapon taken into free hands as part of this attack (the option is one of <see cref="DrawableAttacksOf"/>);
    /// it uses the attack's own allowance to equip a weapon. An attack that draws nothing leaves that allowance as a
    /// manipulation for later (<see cref="ManipulationsLeft"/>).
    /// </param>
    public void Attack(string optionId, string targetId, string? draw = null)
    {
        EnsureCanAct();
        var c = Current;
        var saved = ActorSheet;
        AttackOption option;
        Combatant target;
        try
        {
            if (draw is not null)
            {
                if (c.AttacksLeft == 0 && c.ActionUsed && !CanUseHasteAction)
                    throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
                DrawForAttack(c, draw);
            }
            option = Option(c, optionId);
            target = Find(targetId);
            if (c.AttacksLeft == 0)
            {
                bool haste = c.ActionUsed && CanUseHasteAction;
                if (c.ActionUsed && !haste)
                    throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
                if (CheckAttack(c, option, target) is { } error)
                    throw new LocalizedException(error);
                if (haste)
                {
                    // Haste: the Attack action with one attack only.
                    c.HasteActionUsed = true;
                    c.AttacksLeft = 1;
                }
                else
                {
                    c.ActionUsed = true;
                    // Multiattack, Extra Attack (Thirsting Blade with the pact weapon).
                    c.AttacksLeft = MultiattackCount(c) ?? (c.IsPlayer ? Stats().AttacksWith(option.ItemId) : 1);
                }
            }
            // Thirsting Blade: the attacks beyond the first are the pact weapon's only.
            else if (c.IsPlayer && Stats() is { AttacksPerAction: 1, PactWeaponAttacks: > 1 } stats && !PactWeapon.IsPactWeapon(stats, option.ItemId))
            {
                throw new LocalizedException("Lame assoiffée : la seconde attaque se fait avec l’arme de pacte.", "Thirsting Blade: the second attack is made with the pact weapon.");
            }
            else if (CheckAttack(c, option, target) is { } error)
            {
                throw new LocalizedException(error);
            }
            if (AttackSpent(c, option))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{option.Name[l]} : plus d’attaque de ce genre dans les Attaques multiples de ce tour.",
                    $"{option.Name[l]}: no attack of that kind left in this turn’s Multiattack.")));
        }
        catch (LocalizedException)
        {
            ActorSheet = saved;
            throw;
        }

        if (draw is not null)
        {
            var drawn = option.ItemId is { } itemId && _catalog.Items.TryGetValue(itemId, out var weapon) ? weapon.Name : option.Name;
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} dégaine {drawn[l]} en attaquant.", $"{c.Name[l]} draws {drawn[l]} while attacking.")));
        }
        else if (c.IsPlayer)
            c.AttackManipulations++;
        c.AttacksLeft--;
        if (!c.IsPlayer)
            c.AttacksMade = [.. c.AttacksMade, option.Id];
        if (option.Light)
            c.LightAttackItemId ??= option.ItemId;
        target = RedirectAttack(c, target);
        bool hit = ResolveAttack(c, option, target, AttackKind.Normal);
        PunchAndGrab(c, option, target, hit);
        HordeBreaker(c, option, target);
        CheckOutcome();
        // A readied attack answers an enemy's attack.
        if (c.IsEnemy && !IsOver)
            TriggerReadied(c);
    }

    /// <summary>Extra attack of the Light property: Bonus Action (no action with Nick), with a different Light weapon.</summary>
    public void LightExtraAttack(string optionId, string targetId)
    {
        EnsureCanAct();
        var c = Current;
        var option = Option(c, optionId);
        var target = Find(targetId);
        if (CanLightExtraAttack(c, option) is { } reason)
            throw new LocalizedException(reason);
        if (CheckAttack(c, option, target) is { } error)
            throw new LocalizedException(error);

        bool nick = option.Mastery == WeaponMastery.Nick && !c.NickUsed;
        if (nick)
            c.NickUsed = true;
        else
            c.BonusActionUsed = true;
        c.LightExtraAttackUsed = true;
        ResolveAttack(c, option, target, AttackKind.LightExtra);
        CheckOutcome();
    }

    /// <summary>Null when the Light property's extra attack can be made with this option.</summary>
    public LocalizedText? CanLightExtraAttack(Combatant c, AttackOption option)
    {
        if (c.LightAttackItemId is not { } first)
            return new("L’attaque supplémentaire demande d’avoir attaqué avec une arme Légère (action Attaque) ce tour-ci.",
                "The extra attack requires attacking with a Light weapon (Attack action) this turn.");
        if (c.LightExtraAttackUsed)
            return new("L’attaque supplémentaire a déjà été faite ce tour-ci.", "The extra attack was already made this turn.");
        if (!option.Light)
            return new("L’attaque supplémentaire se fait avec une arme Légère.", "The extra attack is made with a Light weapon.");
        int inHand = Equipment.WeaponsInHand(c.Sheet, _catalog).Count(w => w.Id == option.ItemId);
        if (option.ItemId == first && inHand < 2)
            return new("L’attaque supplémentaire demande une autre arme Légère.", "The extra attack requires a different Light weapon.");
        if (c.BonusActionUsed && !(option.Mastery == WeaponMastery.Nick && !c.NickUsed))
            return new("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        return null;
    }

    /// <summary>
    /// Moves one band closer to <paramref name="targetId"/>. The player character leads the party: the enemy and the party
    /// close in on each other (the party moves as one). Anyone else steps on their own along the line of bands
    /// (<see cref="RangeBetween"/>): a companion or an ally toward an enemy (it stands apart from the party then) or back to a
    /// member of the party, a monster toward the party character it goes for (the player character by default). Leaving the
    /// melee of an opponent provokes its Opportunity Attack.
    /// </summary>
    public void Approach(string? targetId = null)
    {
        EnsureCanMove();
        var c = Current;
        if (!c.IsHero)
        {
            Step(c, targetId is null ? (c.IsEnemy ? Player : throw new LocalizedException("Cible manquante.", "Missing target.")) : Find(targetId));
            return;
        }
        var enemy = Find(targetId ?? throw new LocalizedException("Cible manquante.", "Missing target."));
        if (enemy.OnPartySide || enemy.Dead)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (enemy.Range == CombatRange.Melee)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{enemy.Name[l]} est déjà au contact.", $"{enemy.Name[l]} is already in melee.")));
        var to = enemy.Range - 1;
        Spend(c, StepCostFor(c, enemy.Range, to));
        enemy.Range = to;
        var mover = c;
        Say(LocalizedText.Create(l => mover.OnPartySide
            ? l.Pick($"{mover.Name[l]} s’approche de {enemy.Name[l]} ({to.Name()[l]}).", $"{mover.Name[l]} moves toward {enemy.Name[l]} ({to.Name()[l]}).")
            : l.Pick($"{mover.Name[l]} s’approche ({to.Name()[l]}).", $"{mover.Name[l]} moves closer ({to.Name()[l]}).")));
        // The Emanation of Spirit Guardians covers the melee band.
        if (to == CombatRange.Melee)
        {
            RevealTo(enemy);
            // A hidden monster the party walks up to is found when they can see it.
            if (mover.OnPartySide && enemy.HideDc > 0 && Party.Any(p => !p.Incapacitated && CanSee(p, enemy)))
                EndHiding(enemy, LocalizedText.Create(l => l.Pick($"{mover.Name[l]} au contact le voit", $"{mover.Name[l]} in melee sees it")));
            SpiritGuardians(enemy);
            if (mover.OnPartySide)
                foreach (var walker in PartySide.Where(p => !p.Dead && RangeBetween(p, enemy) == CombatRange.Melee).ToList())
                    MonsterSpiritGuardians(enemy, walker);
            // An unnoticed gelatinous cube: the party walks into it.
            if (mover.OnPartySide)
                WalkIntoCube(enemy, PartySide.Where(p => !p.Dead && RangeBetween(p, enemy) == CombatRange.Melee));
            if (mover.IsEnemy)
                TriggerReadied(enemy);
        }
    }

    /// <summary>The player character's name, or "… et ses compagnons" when standing companions move with them.</summary>
    private LocalizedText WithCompanions(Combatant c) => Companions.Any(m => !m.IsDown) && c.IsHero
        ? LocalizedText.Create(l => l.Pick($"{c.Name[l]} et ses compagnons", $"{c.Name[l]} and their companions"))
        : c.Name;

    /// <summary>Movement the player character's <see cref="Retreat"/> costs now (0 for a free move).</summary>
    public int RetreatCost => PlayerRetreatCost(Player, Enemies.Where(e => !e.Dead).ToList());

    /// <summary>Movement the player character's <see cref="Approach"/> toward this enemy costs (0 when already in melee).</summary>
    public int ApproachCost(Combatant enemy) =>
        enemy.Range == CombatRange.Melee ? 0 : CombatRanges.StepCost(enemy.Range, enemy.Range - 1);

    // A free move (Tactical Shift, Withdraw…) gets the character out of reach: no movement spent, no Opportunity Attacks.
    private bool FreeRetreat(Combatant c, List<Combatant> living) =>
        c.FreeRetreatTurn == _turnCounter && living.Any(e => e.Range == CombatRange.Melee);

    // Dragging a grappled creature costs 1 extra foot per foot (not with Fast Wrestler).
    private int PlayerRetreatCost(Combatant c, List<Combatant> living) =>
        FreeRetreat(c, living) ? 0
        : (living.All(e => e.Range == CombatRange.Far) || living.Any(e => e.Range == CombatRange.Near) ? 30 : 25) * (DragCostsDouble(c) ? 2 : 1);

    /// <summary>
    /// Moves one band away: the player character moves away from every enemy (and escapes when they all are far);
    /// a monster moves away from the player character. Leaving melee provokes Opportunity Attacks unless Disengaged.
    /// </summary>
    public void Retreat()
    {
        EnsureCanMove();
        var c = Current;
        if (c.IsCompanion)
            throw new LocalizedException("Seul le personnage mène le groupe : les compagnons restent à ses côtés.", "Only the character leads the party: companions stay at their side.");
        if (c.IsPlayer)
        {
            EnsurePartyFree();
            GatherParty();
            if (IsOver || c.IsDown)
                return;
            var living = Enemies.Where(e => !e.Dead).ToList();
            // A grappled enemy is dragged along: it stays in melee, provokes nothing, and nobody escapes with it.
            var dragged = living.Where(Dragged).ToList();
            bool escape = living.All(e => e.Range == CombatRange.Far);
            bool free = FreeRetreat(c, living);
            Spend(c, PlayerRetreatCost(c, living));
            if (free)
            {
                c.FreeRetreatTurn = -1;
                Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} se dégage sans provoquer d’attaque d’Opportunité.", $"{c.Name[l]} slips away without provoking Opportunity Attacks.")));
            }
            foreach (var enemy in living.Where(e => e.Range == CombatRange.Melee && !free && !dragged.Contains(e)))
                OpportunityAttack(enemy, c);
            if (IsOver || c.IsDown)
                return;
            if (escape)
            {
                var party = WithCompanions(c);
                Say(LocalizedText.Create(l => l.Pick($"{party[l]} prend la fuite et s’échappe.", $"{party[l]} runs away and escapes.")));
                Finish(CombatOutcome.Escaped);
                return;
            }
            foreach (var enemy in living.Except(dragged))
                enemy.Range = (CombatRange)Math.Min((int)CombatRange.Far, (int)enemy.Range + 1);
            var group = WithCompanions(c);
            var draggedNames = dragged.Select(e => e.Name).ToList();
            Say(LocalizedText.Create(l => l.Pick($"{group[l]} recule", $"{group[l]} backs away")
                + (draggedNames.Count == 0 ? "." : l.Pick($" en traînant {string.Join(", ", draggedNames.Select(n => n[l]))} (Agrippé).", $", dragging {string.Join(", ", draggedNames.Select(n => n[l]))} (Grappled)."))));
            return;
        }

        if (c.Range == CombatRange.Far)
            throw new LocalizedException("Impossible de s’éloigner davantage.", "Cannot move farther away.");
        var to = c.Range + 1;
        Spend(c, CombatRanges.StepCost(c.Range, to));
        if (c.Range == CombatRange.Melee)
            foreach (var member in Party.ToList())
            {
                if (c.IsDown)
                    break;
                OpportunityAttack(member, c);
            }
        if (c.IsDown)
            return;
        c.Range = to;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} s’éloigne ({to.Name()[l]}).", $"{c.Name[l]} moves away ({to.Name()[l]}).")));
    }

    /// <summary>
    /// Null when the player character can flee: the whole turn is spent running, so it takes the Dash action
    /// (or a Bonus Action Dash with Cunning Action) — impossible once the action is used, e.g. after attacking.
    /// </summary>
    public LocalizedText? CanFlee()
    {
        try
        {
            FleeDash();
            return null;
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
    }

    /// <summary>The Dash that fleeing takes: true = the Bonus Action one (Cunning Action). Throws when none is left.</summary>
    private bool FleeDash()
    {
        EnsureCanMove();
        var c = Current;
        if (!c.IsHero)
            throw new LocalizedException("Seul le personnage peut fuir.", "Only the character can flee.");
        if (c.SteadyAimSpeedZero)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{c.Name[l]} ne peut pas se déplacer.", $"{c.Name[l]} cannot move.")));
        EnsurePartyFree();
        if (!c.ActionUsed || CanUseHasteAction)
            return false;
        if (HasCunningAction && !c.BonusActionUsed)
            return true;
        throw new LocalizedException("Fuir demande l’action Pointe, déjà utilisée ce tour-ci (après une attaque, reculez plutôt).",
            "Fleeing takes the Dash action, already used this turn (after an attack, retreat instead).");
    }

    /// <summary>
    /// Flees: Dash, then moves away from every enemy as far as the movement allows — escaping when they all end up far
    /// and movement is left — and ends the turn. Leaving melee provokes Opportunity Attacks.
    /// </summary>
    public void Flee()
    {
        bool bonus = FleeDash();
        var c = Current;
        Dash(bonus);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} tente de prendre la fuite.", $"{c.Name[l]} tries to run away.")));
        while (!IsOver && !c.IsDown && c.MovementLeft >= RetreatCost)
            Retreat();
        if (IsOver)
            return;
        if (!c.IsDown)
            Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} n’a pas pu s’échapper ce tour-ci.", $"{c.Name[l]} could not escape this turn.")));
        EndTurn();
    }

    /// <summary>Null when the player character can use Steady Aim now (Bonus Action, not moved this turn).</summary>
    public LocalizedText? CanSteadyAim()
    {
        try
        {
            PrepareSteadyAim();
            return null;
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
    }

    private void PrepareSteadyAim()
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().SteadyAimSource is null)
            throw new LocalizedException("Aptitude Visée appliquée absente.", "No Steady Aim feature.");
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        if (c.MovementLeft < Speed(c))
            throw new LocalizedException("Visée appliquée exige de ne pas s’être déplacé à ce tour.", "Steady Aim requires not having moved this turn.");
        if (c.SteadyAimTurn == _turnCounter)
            throw new LocalizedException("Visée appliquée est déjà utilisée à ce tour.", "Steady Aim is already used this turn.");
    }

    /// <summary>Steady Aim (Bonus Action): Advantage on the next attack roll this turn; Speed 0 until the end of the turn.</summary>
    public void SteadyAim()
    {
        PrepareSteadyAim();
        var c = Current;
        c.BonusActionUsed = true;
        c.SteadyAimTurn = _turnCounter;
        c.SteadyAimSpeedZero = true;
        c.MovementLeft = 0;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — Visée appliquée : Avantage à sa prochaine attaque de ce tour, Vitesse 0.",
            $"{c.Name[l]} — Steady Aim: Advantage on their next attack this turn, Speed 0.")));
    }

    /// <summary>Dash action (or a Bonus Action with Cunning Action): extra movement equal to the Speed.</summary>
    public void Dash(bool bonusAction = false)
    {
        var c = Current;
        if (bonusAction)
        {
            EnsureCanAct();
            if (!c.IsPlayer || !HasCunningAction)
                throw new LocalizedException("Pas d’aptitude permettant la Pointe par une action Bonus.", "No feature allows dashing as a Bonus Action.");
            UseBonusAction(c);
        }
        else
        {
            UseAction(hasteAllowed: true);
        }
        c.MovementLeft += Speed(c);
        var feature = bonusAction ? Stats().CunningActionSource : null;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} entreprend l’action Pointe", $"{c.Name[l]} takes the Dash action")
            + (feature is null ? "." : $" ({feature[l]}).")));
    }

    /// <summary>Disengage action (or a Bonus Action with Nimble Escape or Cunning Action): no Opportunity Attacks this turn.</summary>
    public void Disengage(bool bonusAction = false)
    {
        var c = Current;
        if (bonusAction)
        {
            EnsureCanAct();
            if (!CanDisengageAsBonus(c))
                throw new LocalizedException("Pas d’aptitude permettant de se désengager par une action Bonus.", "No feature allows disengaging as a Bonus Action.");
            UseBonusAction(c);
        }
        else
        {
            UseAction(hasteAllowed: true);
        }
        c.Disengaged = true;
        var feature = !bonusAction ? null
            : c.IsPlayer ? Stats().CunningActionSource
            : c.Monster!.Traits.OfType<NimbleEscapeTrait>().First().Name;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} entreprend l’action Désengagement", $"{c.Name[l]} takes the Disengage action")
            + (feature is null ? "." : $" ({feature[l]}).")));
    }

    /// <summary>Dodge action: attacks against the combatant have Disadvantage and its Dexterity saves Advantage until its next turn.</summary>
    public void Dodge()
    {
        UseAction();
        var c = Current;
        c.Dodging = true;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} entreprend l’action Esquive.", $"{c.Name[l]} takes the Dodge action.")));
    }

    /// <summary>
    /// Fighter's Action Surge: once the turn's action is used, one additional action (not a Magic action). One use per Short
    /// or Long Rest.
    /// </summary>
    public void ActionSurge()
    {
        EnsureCanAct();
        var c = Current;
        var stats = Stats();
        if (!c.IsPlayer || stats.ActionSurge is not { } feature)
            throw new LocalizedException("Aptitude Fougue absente.", "No Action Surge feature.");
        if (stats.RemainingUses(feature) == 0)
            throw new LocalizedException("Fougue déjà utilisée (repos nécessaire).", "Action Surge already used (rest needed).");
        if (c.SurgeUsed)
            throw new LocalizedException("Fougue déjà utilisée ce tour-ci.", "Action Surge already used this turn.");
        if (!c.ActionUsed || c.AttacksLeft > 0)
            throw new LocalizedException("Utilisez d’abord l’action du tour : Fougue en donne une de plus.", "Use the turn’s action first: Action Surge gives one more.");

        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        c.SurgeUsed = true;
        c.ActionUsed = false;
        c.AttacksLeft = 0;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {feature.Name[l]} : une action de plus ce tour-ci.", $"{c.Name[l]} — {feature.Name[l]}: one more action this turn.")));
    }

    private static void UseBonusAction(Combatant c)
    {
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        c.BonusActionUsed = true;
    }

    /// <summary>Fighter's Second Wind: Bonus Action, regain 1d10 + Fighter level Hit Points (<see cref="Features.ActivatedAbilities"/>).</summary>
    public void SecondWind() => UseAbility(Features.ActivatedAbilities.SecondWind);

    /// <summary>
    /// A move of up to half the Speed without provoking Opportunity Attacks (Tactical Shift, Withdraw, Remarkable Athlete).
    /// Zones: enough to get out of reach — this turn, one retreat out of melee costs no movement and provokes no Opportunity
    /// Attack. Nothing with a Speed of 0 (Steady Aim).
    /// </summary>
    private void FreeMove(Combatant c, LocalizedText source)
    {
        if (Speed(c) <= 0 || c.SteadyAimSpeedZero || IsOver || c.IsDown)
            return;
        c.FreeRetreatTurn = _turnCounter;
        Say(LocalizedText.Create(l => l.Pick($"  {source[l]} : {c.Name[l]} peut reculer hors d’allonge sans dépenser de déplacement ni provoquer d’attaque d’Opportunité (moitié de sa Vitesse).",
            $"  {source[l]}: {c.Name[l]} can move out of reach without spending movement or provoking Opportunity Attacks (half their Speed).")));
    }

    // ───────────── Barbarian ─────────────

    public int RemainingRages => Stats().Rage is { } rage ? Stats().RemainingUses(rage) : 0;

    /// <summary>Null when the player character can enter a Rage now (Bonus Action, not in Heavy armor).</summary>
    public LocalizedText? CanRage() => Try(() => PrepareRage());

    private Characters.LimitedUse PrepareRage()
    {
        EnsureCanAct();
        var c = Current;
        var stats = Stats();
        if (!c.IsPlayer || stats.Rage is not { } rage)
            throw new LocalizedException("Aptitude Rage absente.", "No Rage feature.");
        if (c.Raging)
            throw new LocalizedException("La Rage est déjà active.", "The Rage is already active.");
        if (stats.RemainingUses(rage) == 0)
            throw new LocalizedException("Plus de Rage disponible (repos nécessaire).", "No Rage left (rest needed).");
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        if (stats.EquippedArmor?.Category == ArmorCategory.Heavy)
            throw new LocalizedException("Impossible d’entrer en Rage en armure lourde.", "Cannot rage in Heavy armor.");
        return rage;
    }

    /// <summary>Rage (Bonus Action): Resistance to Bludgeoning, Piercing and Slashing damage, Rage Damage on Strength attacks, Advantage on Strength saves, no spells nor Concentration.</summary>
    public void Rage()
    {
        var rage = PrepareRage();
        var c = Current;
        c.BonusActionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(rage.Id);
        if (ConcentrationSpell() is not null)
            EndConcentration(rage.Name);
        c.Raging = true;
        c.RageKeptTurn = _turnCounter;
        int bonus = Stats().RageDamage;
        OnRageEntered(c);
        Say(LocalizedText.Create(l => l.Pick(
            $"{c.Name[l]} entre en Rage : Résistance aux dégâts contondants, perforants et tranchants, +{bonus} aux dégâts des attaques basées sur la Force, Avantage aux tests et JS de Force.",
            $"{c.Name[l]} enters a Rage: Resistance to Bludgeoning, Piercing and Slashing damage, +{bonus} damage on Strength attacks, Advantage on Strength checks and saves.")));
    }

    /// <summary>Null when the Rage can be extended by a Bonus Action (no attack this turn yet).</summary>
    public LocalizedText? CanExtendRage() => Try(() =>
    {
        EnsureCanAct();
        if (!Current.Raging || Current.RageKeptTurn == _turnCounter)
            throw new LocalizedException("Aucune Rage à prolonger à ce tour.", "No Rage to extend this turn.");
        if (Current.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
    });

    public void ExtendRage()
    {
        if (CanExtendRage() is { } error)
            throw new LocalizedException(error);
        var c = Current;
        c.BonusActionUsed = true;
        c.RageKeptTurn = _turnCounter;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} prolonge sa Rage (action Bonus).", $"{c.Name[l]} extends their Rage (Bonus Action).")));
    }

    private void EndRage(Combatant c, LocalizedText why)
    {
        c.Raging = false;
        Say(LocalizedText.Create(l => l.Pick($"  La Rage de {c.Name[l]} prend fin ({why[l]}).", $"  {c.Name[l]}’s Rage ends ({why[l]}).")));
    }

    /// <summary>Null when the player character can attack recklessly (before the first attack roll of the turn).</summary>
    public LocalizedText? CanRecklessAttack() => Try(() =>
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().RecklessAttackSource is null)
            throw new LocalizedException("Aptitude Témérité absente.", "No Reckless Attack feature.");
        if (c.Reckless)
            throw new LocalizedException("Témérité est déjà utilisée à ce tour.", "Reckless Attack is already used this turn.");
        if (c.ActionUsed)
            throw new LocalizedException("Témérité se décide avant le premier jet d’attaque du tour.", "Reckless Attack is decided before the turn’s first attack roll.");
    });

    /// <summary>Reckless Attack: Advantage on Strength attack rolls until the start of the next turn; attack rolls against the character have Advantage.</summary>
    public void RecklessAttack()
    {
        if (CanRecklessAttack() is { } error)
            throw new LocalizedException(error);
        var c = Current;
        c.Reckless = true;
        var source = Stats().RecklessAttackSource!;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {source[l]} : Avantage aux attaques basées sur la Force, mais les attaques contre lui ont l’Avantage jusqu’à son prochain tour.",
            $"{c.Name[l]} — {source[l]}: Advantage on Strength attacks, but attacks against them have Advantage until their next turn.")));
    }

    private static LocalizedText? Try(Action action)
    {
        try
        {
            action();
            return null;
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
    }

    /// <summary>
    /// Cunning Strike effects: Trip (a Large or smaller target makes a Dexterity save or falls Prone), Withdraw (a free move);
    /// Devious Strikes (Rogue level 14) add Daze, Knock Out and Obscure at a higher die cost (<see cref="DeviousStrikeEffects"/>).
    /// </summary>
    public static IReadOnlyList<(string Id, LocalizedText Name, int Cost)> CunningStrikeEffects { get; } =
        [("trip", new("Croc-en-jambe", "Trip"), 1), ("withdraw", new("Repli", "Withdraw"), 1)];

    /// <summary>Devious Strikes (Rogue level 14): Daze (2d6), Obscure (3d6), Knock Out (6d6).</summary>
    public static IReadOnlyList<(string Id, LocalizedText Name, int Cost)> DeviousStrikeEffects { get; } =
        [("daze", new("Hébéter", "Daze"), 2), ("obscure", new("Aveugler", "Obscure"), 3), ("knockout", new("Assommer", "Knock Out"), 6)];

    /// <summary>Null when the player character can add <paramref name="effect"/> to this turn's Sneak Attack.</summary>
    public LocalizedText? CanCunningStrike(string effect)
    {
        try
        {
            PrepareCunningStrike(effect);
            return null;
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
    }

    private (string Id, LocalizedText Name, int Cost) PrepareCunningStrike(string effect)
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().CunningStrikeSource is null || Stats().SneakAttack is not { } sneak)
            throw new LocalizedException("Aptitude Frappe malicieuse absente.", "No Cunning Strike feature.");
        IReadOnlyList<(string Id, LocalizedText Name, int Cost)> options = Stats().DeviousStrikesSource is null ? CunningStrikeEffects : [.. CunningStrikeEffects, .. DeviousStrikeEffects];
        var chosen = options.FirstOrDefault(e => e.Id == effect);
        if (chosen.Id is null)
            throw new LocalizedException($"Effet de Frappe malicieuse inconnu : « {effect} » (croc-en-jambe, repli).", $"Unknown Cunning Strike effect: \"{effect}\" (trip, withdraw).");
        if (c.SneakAttackTurn == _turnCounter)
            throw new LocalizedException("L’Attaque sournoise de ce tour est déjà faite.", "This turn’s Sneak Attack is already dealt.");
        if (c.CunningStrike == effect || c.CunningStrike2 == effect)
            throw new LocalizedException("Cet effet est déjà prévu.", "This effect is already planned.");
        if (c.CunningStrike is not null && (Stats().ImprovedCunningStrikeSource is null || c.CunningStrike2 is not null))
            throw new LocalizedException("Un seul effet de Frappe malicieuse peut être prévu (Frappe malicieuse améliorée requise pour un second).",
                "Only one Cunning Strike effect can be planned (Improved Cunning Strike is needed for a second).");
        int planned = (c.CunningStrike is null ? 0 : options.First(e => e.Id == c.CunningStrike).Cost) + chosen.Cost;
        if (planned > sneak.Count)
            throw new LocalizedException($"Pas assez de dés d’Attaque sournoise ({sneak.Count}d6) pour ce coût.", $"Not enough Sneak Attack dice ({sneak.Count}d6) for this cost.");
        if (effect == "withdraw" && (c.SteadyAimSpeedZero || Speed(c) == 0))
            throw new LocalizedException("Repli impossible avec une Vitesse de 0.", "No Withdraw with a Speed of 0.");
        return chosen;
    }

    /// <summary>Cunning Strike: <paramref name="effect"/> will be added to this turn's Sneak Attack (its die cost removed first).</summary>
    public void CunningStrike(string effect)
    {
        var (id, name, cost) = PrepareCunningStrike(effect);
        var c = Current;
        if (c.CunningStrike is null)
            c.CunningStrike = id;
        else
            c.CunningStrike2 = id;
        var source = Stats().CunningStrikeSource!;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — {source[l]} : {name[l]} avec la prochaine Attaque sournoise de ce tour ({cost}d6 de moins).",
            $"{c.Name[l]} — {source[l]}: {name[l]} with this turn’s next Sneak Attack ({cost}d6 less).")));
    }

    private int Heal(Combatant c, int amount)
    {
        if (c.IsPlayer && c.Sheet.CannotRegainHitPoints && amount > 0)
        {
            Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} ne peut pas récupérer de points de vie ({Curses.Name(Curses.MummyRot)[l]}).",
                $"  {c.Name[l]} can’t regain Hit Points ({Curses.Name(Curses.MummyRot)[l]}).")));
            return 0;
        }
        int before = c.HitPoints;
        c.HitPoints = Math.Min(c.MaxHitPoints, c.HitPoints + amount);
        if (c.HitPoints > before)
            RegrowLimbs(c);
        if (before == 0 && c.HitPoints > 0)
        {
            c.Stable = false;
            c.DeathSaveSuccesses = c.DeathSaveFailures = 0;
            c.Conditions = c.Conditions.Without(Condition.Unconscious);
        }
        return c.HitPoints - before;
    }

    // ───────────────────────────── Validation ─────────────────────────────

    /// <summary>Null if <paramref name="attacker"/> can attack <paramref name="target"/> with <paramref name="option"/> right now (action aside).</summary>
    public LocalizedText? CheckAttack(Combatant attacker, AttackOption option, Combatant target)
    {
        // A possessed member of the party may be struck by their own side, to drop the body to 0 Hit Points.
        if (target.Dead || (target.Side == attacker.Side && !(target.PossessedBy is not null && attacker.OnPartySide && attacker != target)))
            return new("Cible invalide.", "Invalid target.");
        if (Absent(target))
            return LocalizedText.Create(l => l.Pick($"{target.Name[l]} a disparu dans le corps de {Find(target.Possessing!).Name[l]}.", $"{target.Name[l]} vanished into {Find(target.Possessing!).Name[l]}’s body."));
        if (CharmedAgainst(attacker, target))
            return LocalizedText.Create(l => l.Pick($"{attacker.Name[l]}, charmé, ne peut pas attaquer {target.Name[l]}.", $"{attacker.Name[l]}, charmed, can’t attack {target.Name[l]}."));
        var range = RangeBetween(attacker, target);
        if (!option.CanReach(range))
            return LocalizedText.Create(l => option.Melee
                ? l.Pick($"{target.Name[l]} est hors d’allonge ({range.Name()[l]}) : approchez-vous d’abord.", $"{target.Name[l]} is out of reach ({range.Name()[l]}): move closer first.")
                : l.Pick($"{target.Name[l]} est hors de portée de {option.Name[l]}.", $"{target.Name[l]} is out of range of {option.Name[l]}."));
        if (SwallowBlocks(attacker, target) is { } swallowed)
            return swallowed;
        if (!option.Melee && BehindTotalCover(target, range) is { } hidden)
            return hidden;
        return null;
    }

    private AttackOption Option(Combatant c, string optionId) =>
        AttacksOf(c).FirstOrDefault(o => o.Id == optionId)
        ?? throw new LocalizedException($"Attaque inconnue : « {optionId} ».", $"Unknown attack: \"{optionId}\".");

    private void EnsureNotOver()
    {
        if (IsOver)
            throw new LocalizedException("Le combat est terminé.", "The fight is over.");
    }

    private void EnsureCanAct()
    {
        EnsureNotOver();
        if (Current.Incapacitated)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{Current.Name[l]} ne peut pas agir.", $"{Current.Name[l]} cannot act.")));
    }

    private void EnsureCanMove()
    {
        EnsureCanAct();
        if (Speed(Current) == 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{Current.Name[l]} ne peut pas se déplacer.", $"{Current.Name[l]} cannot move.")));
    }

    /// <param name="hasteAllowed">Haste's additional action may be used once the turn's action is (Dash, Disengage).</param>
    private void UseAction(bool hasteAllowed = false)
    {
        EnsureCanAct();
        if (Current.ActionUsed && hasteAllowed && CanUseHasteAction)
        {
            Current.HasteActionUsed = true;
            Current.AttacksLeft = 0;
            return;
        }
        if (Current.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        Current.ActionUsed = true;
        Current.AttacksLeft = 0;
    }

    /// <summary>
    /// Haste: once the turn's action is used (and its attacks made), one additional action — one weapon attack, Dash or
    /// Disengage — is left this turn.
    /// </summary>
    public bool CanUseHasteAction =>
        !IsOver && Current.IsPlayer && !Current.Incapacitated && HasEffect("haste") && Current.ActionUsed && Current.AttacksLeft == 0 && !Current.HasteActionUsed;

    private static void Spend(Combatant c, int feet)
    {
        if (c.MovementLeft < feet)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Déplacement insuffisant : {RulesText.Distance(feet, l)} nécessaires, {RulesText.Distance(c.MovementLeft, l)} restants (action Pointe pour aller plus loin).",
                $"Not enough movement: {RulesText.Distance(feet, l)} needed, {RulesText.Distance(c.MovementLeft, l)} left (Dash to go farther).")));
        c.MovementLeft -= feet;
    }

    // ───────────────────────────── Attack resolution ─────────────────────────────

    private enum AttackKind
    {
        Normal,
        Opportunity,
        LightExtra,
        Cleave,
        HordeBreaker,
        BonusUnarmed,
        Flurry,
        Readied,
        /// <summary>An attack made with a monster's Bonus Action (Rampage).</summary>
        Bonus,
        Retaliation,
        /// <summary>An attack made with a monster's Legendary Action (the aboleth's Lash, the unicorn's Charging Horn).</summary>
        Legendary,
    }

    private void OpportunityAttack(Combatant attacker, Combatant target)
    {
        if (attacker.Incapacitated || attacker.ReactionUsed || target.Disengaged || IsOver || target.HideDc > 0 || SwallowBlocks(attacker, target) is not null
            || IndifferentTo(attacker, target) || attacker.StaggeringBlowBy is not null
            || target.Monster?.Has<NoOpportunityAttacksTrait>() == true)
            return;
        var option = AttacksOf(attacker).Where(o => o.Melee).MaxBy(o => ExpectedDamage(attacker, o, target, CombatRange.Melee));
        if (option is null)
            return;
        attacker.ReactionUsed = true;
        ResolveAttack(attacker, option, target, AttackKind.Opportunity);
        CheckOutcome();
    }

    /// <summary>The party character an attack between <paramref name="a"/> and <paramref name="b"/> involves (the rules read their sheet).</summary>
    private static Combatant PartyMemberOf(Combatant a, Combatant b) => a.IsPlayer ? a : b;

    /// <summary>The attack roll setup against a target: the attacker's own modifiers plus everything depending on the target and distance.</summary>
    public D20TestSetup BuildAttack(Combatant attacker, AttackOption option, Combatant target, CombatRange range) =>
        As(PartyMemberOf(attacker, target), () => BuildAttackCore(attacker, option, target, range));

    private D20TestSetup BuildAttackCore(Combatant attacker, AttackOption option, Combatant target, CombatRange range)
    {
        var setup = option.BuildTest();
        var t = target.Conditions;
        if (attacker.IsPlayer && attacker.Sheet.D20Penalty > 0)
            setup.AddModifier(new("Retour d’entre les morts", "Back from the dead"), -attacker.Sheet.D20Penalty);

        if (target.Dodging && !target.Incapacitated)
            setup.AddAdvantage(new("Esquive de la cible", "Target is Dodging"), RollMode.Disadvantage);
        foreach (var condition in new[] { Condition.Blinded, Condition.Paralyzed, Condition.Petrified, Condition.Restrained, Condition.Stunned, Condition.Unconscious })
            if (t.Has(condition))
                setup.AddAdvantage(LocalizedText.Create(l => l.Pick("cible ", "target ") + RulesText.Name(condition)[l]), RollMode.Advantage);
        if (t.Has(Condition.Prone))
            setup.AddAdvantage(LocalizedText.Create(l => l.Pick("cible ", "target ") + RulesText.Name(Condition.Prone)[l]),
                range == CombatRange.Melee ? RollMode.Advantage : RollMode.Disadvantage);
        if (t.Has(Condition.Invisible) && !SeesInvisible(attacker, target))
            setup.AddAdvantage(LocalizedText.Create(l => l.Pick("cible ", "target ") + RulesText.Name(Condition.Invisible)[l]), RollMode.Disadvantage);
        // An Invisible attacker the target sees anyway (See Invisibility, Lantern of Revealing): no Advantage from it.
        if (attacker.Conditions.Has(Condition.Invisible) && SeesInvisible(target, attacker))
            setup.AdvantageSources.RemoveAll(a => a.Mode == RollMode.Advantage && a.Source.French == RulesText.Name(Condition.Invisible).French);

        if (!option.Melee)
        {
            bool hostileAdjacent = attacker.OnPartySide
                ? Enemies.Any(e => !e.Incapacitated && (e == target ? range : RangeBetween(attacker, e)) == CombatRange.Melee)
                : PartySide.Any(p => !p.Dead && !p.Incapacitated && RangeBetween(attacker, p) == CombatRange.Melee);
            if (hostileAdjacent)
                setup.AddAdvantage(new("ennemi au contact", "enemy within 5 ft."), RollMode.Disadvantage);
            if (option.IsLongRange(range))
                setup.AddAdvantage(new("longue portée", "long range"), RollMode.Disadvantage);
        }

        // Underwater Combat: impeded weapons (spells are not weapons).
        if (Underwater && option.SpellId is null)
        {
            if (option.Melee && option.DamageType != DamageType.Piercing && SwimSpeed(attacker) == 0)
                setup.AddAdvantage(new("sous l’eau, sans Vitesse de nage", "underwater, no Swim Speed"), RollMode.Disadvantage);
            if (!option.Melee && range.Feet() > (option.RangeNormal ?? 0))
                setup.AutoFailSources.Add(new("sous l’eau, au-delà de la portée normale", "underwater, beyond normal range"));
            else if (!option.Melee)
                setup.AddAdvantage(new("sous l’eau", "underwater"), RollMode.Disadvantage);
        }

        if (attacker.Monster?.Traits.OfType<PackTacticsTrait>().FirstOrDefault() is { } pack && target.IsPlayer
            && Enemies.Any(e => e != attacker && !e.Dead && !e.Incapacitated && RangeBetween(e, target) == CombatRange.Melee))
            setup.AddAdvantage(pack.Name, RollMode.Advantage);

        if (attacker.VexTargetId == target.Id)
            setup.AddAdvantage(RulesText.Name(WeaponMastery.Vex), RollMode.Advantage);
        // Precise Hunter (Ranger level 17): Advantage against the creature marked by Hunter's Mark (not Hex).
        if (attacker.IsPlayer && target.Marked && Stats().PreciseHunterSource is { } precise)
            setup.AddAdvantage(precise, RollMode.Advantage);
        if (attacker.StudiedTargetId == target.Id)
            setup.AddAdvantage(new("Attaques avisées", "Studied Attacks"), RollMode.Advantage);
        if (target.SunderingBlowBy is not null)
        {
            setup.AddModifier(new("Coup déchirant", "Sundering Blow"), 5);
            target.SunderingBlowBy = null;
        }
        if (attacker.SteadyAimTurn == _turnCounter && attacker.IsPlayer && Stats().SteadyAimSource is { } aim)
            setup.AddAdvantage(aim, RollMode.Advantage);
        if (target.GuidedUntilTurn >= _turnCounter)
            setup.AddAdvantage(new("Rayon traçant", "Guiding Bolt"), RollMode.Advantage);
        if (attacker.SappedBy is not null)
            setup.AddAdvantage(RulesText.Name(WeaponMastery.Sap), RollMode.Disadvantage);
        if (attacker.IsPlayer && attacker.Reckless && attacker.BrutalStrike is null && option.Ability == Ability.Strength && option.SpellId is null && Stats().RecklessAttackSource is { } reckless)
            setup.AddAdvantage(reckless, RollMode.Advantage);
        if (target.IsPlayer && target.Reckless)
            setup.AddAdvantage(new("cible téméraire", "reckless target"), RollMode.Advantage);
        if (target.Shining)
            setup.AddAdvantage(new("cible illuminée", "target outlined"), RollMode.Advantage);
        if (target.IsPlayer && HasEffect("blur"))
            setup.AddAdvantage(new("Flou", "Blur"), RollMode.Disadvantage);
        // Arrow-Catching Shield: its bonus to Armor Class against ranged attacks, played as a penalty on the attack roll.
        if (target.IsPlayer && !option.Melee && Stats().RangedArmorClassBonus is { } caught)
            setup.AddModifier(caught.Source, -caught.Bonus);
        // Cloak of Displacement: Disadvantage on attacks against the wearer, suppressed until its next turn once it takes damage.
        if (target.IsPlayer && !target.DisplacementSuppressed && Stats().DisplacementSource is { } displacement)
            setup.AddAdvantage(displacement, RollMode.Disadvantage);
        // Holy Aura: Disadvantage on attack rolls against the caster (the game's rule: self only, not the whole 30-foot Emanation).
        if (target.IsPlayer && HasEffect("holy-aura"))
            setup.AddAdvantage(new("Aura sacrée", "Holy Aura"), RollMode.Disadvantage);
        if (target.IsPlayer && HasEffect("foresight"))
            setup.AddAdvantage(new("Prémonition", "Foresight"), RollMode.Disadvantage);
        if (target.Staggered)
            setup.AddAdvantage(new("Frappe étourdissante", "Stunning Strike"), RollMode.Advantage);
        if (target.IsPlayer && HasEffect("protection-from-evil-and-good") && attacker.Monster is { } evil
            && ProtectionTypes.Any(evil.IsOfType))
            setup.AddAdvantage(new("Protection contre le mal et le bien", "Protection from Evil and Good"), RollMode.Disadvantage);
        else if (target.IsPlayer && HasEffect("dispel-evil-and-good") && attacker.Monster is { } dispelled
            && DispelTypes.Any(dispelled.IsOfType))
            setup.AddAdvantage(new("Dissipation du mal et du bien", "Dispel Evil and Good"), RollMode.Disadvantage);
        // Sacred Weapon: the Charisma modifier (minimum +1) to attack rolls with melee weapons.
        if (attacker.IsPlayer && attacker.SacredWeapon && option.Melee && option.ItemId is not null)
            setup.AddModifier(new("Arme sacrée", "Sacred Weapon"), Math.Max(1, Stats().AbilityModifier(Ability.Charisma)));
        // Grappled: Disadvantage on attacks against anyone but the grappler.
        if (attacker.Conditions.Has(Condition.Grappled) && attacker.GrappledBy is { } grappler && grappler != target.Id)
            setup.AddAdvantage(new("Agrippé (cible autre que l’agrippeur)", "Grappled (target other than the grappler)"), RollMode.Disadvantage);
        if (option.AdvantageIfGrappled && target.GrappledBy == attacker.Id)
            setup.AddAdvantage(LocalizedText.Create(l => l.Pick("cible Agrippée par ", "target Grappled by ") + attacker.Name[l]), RollMode.Advantage);
        if (attacker.IsPlayer && target.GrappledBy == attacker.Id && Stats().GrapplerSource is { } grapplerFeat)
            setup.AddAdvantage(grapplerFeat, RollMode.Advantage);
        if (attacker.IsPlayer && target.HelpedBy is { } helper && helper != attacker.Id)
        {
            var helperName = _order.FirstOrDefault(p => p.Id == helper)?.Name ?? LocalizedText.Empty;
            setup.AddAdvantage(LocalizedText.Create(l => l.Pick($"Soutien de {helperName[l]}", $"Help from {helperName[l]}")), RollMode.Advantage);
        }
        // Cover: the target is behind it against attacks coming from out of melee (the scene's, Smite of Protection's or
        // Nature's Sanctuary's Half Cover).
        if (!option.Melee)
        {
            int sanctuaryCover = NaturesSanctuaryCovers(target) ? 2 : 0;
            int smiteCover = SmiteOfProtectionCovers(target) ? 2 : 0;
            int sceneCover = CoverAgainst(range);
            int cover = Math.Max(sanctuaryCover, Math.Max(smiteCover, sceneCover));
            if (cover > 0)
                setup.AddModifier(LocalizedText.Create(l => (sanctuaryCover == cover ? NaturesSanctuaryCoverName : smiteCover == cover ? SmiteOfProtectionCoverName : CoverName(Cover))[l] + l.Pick(" de la cible", " of the target")), -cover);
        }
        AddMonsterTraitModifiers(setup, attacker, option, target);
        AddLightModifiers(setup, attacker, target, range);
        // Elusive: no attack roll can have Advantage against the target unless it has the Incapacitated condition.
        if (target.IsPlayer && !target.Incapacitated && StatsOf(target).ElusiveSource is not null)
            setup.AdvantageSources.RemoveAll(a => a.Mode == RollMode.Advantage);
        return setup;
    }

    /// <summary>Hit chance × average damage, for tactics. <paramref name="range"/> may differ from the current one (planning a move).</summary>
    public double ExpectedDamage(Combatant attacker, AttackOption option, Combatant target, CombatRange range) =>
        As(PartyMemberOf(attacker, target), () => ExpectedDamageCore(attacker, option, target, range));

    private double ExpectedDamageCore(Combatant attacker, AttackOption option, Combatant target, CombatRange range)
    {
        option = AgainstTarget(attacker, option, target);
        var setup = BuildAttack(attacker, option, target, range);
        if (setup.AutoFailSources.Count > 0)
            return 0;
        double p = Math.Clamp((21 + setup.TotalModifier - target.ArmorClass) / 20.0, 0.05, 0.95);
        var mode = setup.EffectiveMode;
        p = mode switch
        {
            RollMode.Advantage => 1 - (1 - p) * (1 - p),
            RollMode.Disadvantage => p * p,
            _ => p,
        };
        double damage = option.AverageDamage;
        if (mode == RollMode.Advantage)
        {
            if (option.ExtraDamageWithAdvantage is { } extra)
                damage += AttackOption.Average(extra);
            if (attacker.IsPlayer && option.FinesseOrRanged && attacker.SneakAttackTurn != _turnCounter && Stats().SneakAttack is { } sneak)
                damage += sneak.Count * 3.5;
        }
        damage *= DefenseFactor(target, option.DamageType);
        if (option.ExtraDamage is { } other)
            damage += AttackOption.Average(other.Dice) * DefenseFactor(target, other.Type);
        // A magic weapon's extra damage against this target (Dragon Slayer, Flame Tongue): weighed like the attack's own.
        if (MagicWeaponExtra(option, target) is { } magic)
            damage += AttackOption.Average(magic.Entry.Expression) * DefenseFactor(target, magic.Type);
        // An attack that only grapples (the roper's Tentacle): the Grappled condition and the ones it brings, 5 each.
        if (option.NoDamage && option.Grapple is { } grapple && target.GrappledBy is null && Size(target) <= grapple.MaxSize
            && PartySide.Count(x => x.GrappledBy == attacker.Id) < grapple.Limit)
            damage += 5 + 5 * grapple.While.Count(c => !target.Conditions.Has(c));
        // A grapple that sets up a better attack (the mimic's Pseudopod before its Bite, the bugbear's Grab before its Light
        // Hammer): worth 5 more, the game's heuristic.
        else if (!option.NoDamage && option.Grapple is { } setUp && target.GrappledBy is null && Size(target) <= setUp.MaxSize
            && PartySide.Count(x => x.GrappledBy == attacker.Id) < setUp.Limit
            && AttacksOf(attacker).Any(o => o.AdvantageIfGrappled || o.DamageIfGrappled is not null))
            damage += 5;
        return p * damage;
    }

    /// <summary>The attack as it is made against <paramref name="target"/>: its damage against a target the monster grapples (the mimic's Bite).</summary>
    private static AttackOption AgainstTarget(Combatant attacker, AttackOption option, Combatant target) =>
        option.DamageIfGrappled is { } grappled && target.GrappledBy == attacker.Id
            ? option with { DamageDice = grappled.Dice, DamageBonus = grappled.Bonus }
            : option;

    /// <summary>Resolves one attack roll and its damage. Returns whether it hit.</summary>
    private bool ResolveAttack(Combatant attacker, AttackOption option, Combatant target, AttackKind kind)
    {
        target = RedirectAttack(attacker, target);
        return As(PartyMemberOf(attacker, target), () => ResolveAttackCore(attacker, option, target, kind));
    }

    private bool ResolveAttackCore(Combatant attacker, AttackOption option, Combatant target, AttackKind kind)
    {
        Threaten(attacker, target);
        if (target.IsPlayer && StoppedBySanctuary(attacker))
            return false;
        if (StoppedByMonsterSanctuary(attacker, target))
            return false;
        option = AgainstTarget(attacker, option, target);
        if (attacker.IsPlayer && option.SpellId is null)
            EndSanctuary(attacker);
        var range = RangeBetween(attacker, target);
        option = TacticalMasterMastery(attacker, option, kind);
        var setup = BuildAttack(attacker, option, target, range);
        var brutal = TakeBrutalStrike(attacker, option, ref setup, target, range);
        AddDefensiveTactics(setup, attacker, target, kind);
        if (attacker.IsPlayer ? HasEffect("bless") : attacker.BlessedBy is not null)
            setup.AddModifier(new("Bénédiction", "Bless"), _random.NextInt(1, 4));
        var result = D20TestResolver.Resolve(setup, _random);
        // The arrow is shot, the javelin leaves the hand: recovered after the fight (Ammunition.Recover).
        if (attacker.IsPlayer)
            attacker.Sheet = Ammunition.Spend(attacker.Sheet, _catalog, option);
        target.GuidedUntilTurn = -1;
        target.Staggered = false;
        // An attack roll against an enemy keeps the Rage going.
        if (attacker.Raging)
            attacker.RageKeptTurn = _turnCounter;
        if (attacker.IsPlayer)
        {
            EndInvisibility();
            if (target.HelpedBy is { } helped && helped != attacker.Id)
                target.HelpedBy = null;
        }
        else
            MonsterActed(attacker, new("jet d’attaque", "attack roll"));
        EndHiding(attacker, new("attaque", "attacks"));
        if (attacker.SteadyAimTurn == _turnCounter)
            attacker.SteadyAimTurn = -1;
        // Improved Critical: 19 or 20 with weapons and Unarmed Strikes.
        int criticalMinimum = attacker.IsPlayer && option.SpellId is null ? Stats().CriticalMinimum : 20;
        bool naturalCritical = result.Natural >= criticalMinimum;
        bool hit = !result.AutoFailed && (naturalCritical || (result.Natural != 1 && result.Total >= target.ArmorClass));
        // Seeking Spell: a missed spell attack roll is rolled again.
        if (!hit && _seeking && option.SpellId is not null && attacker.IsPlayer)
        {
            _seeking = false;
            Say(new LocalizedText("  Sort chercheur : nouveau jet d’attaque.", "  Seeking Spell: the attack roll is rolled again."));
            result = D20TestResolver.Resolve(setup, _random);
            naturalCritical = result.Natural >= criticalMinimum;
            hit = !result.AutoFailed && (naturalCritical || (result.Natural != 1 && result.Total >= target.ArmorClass));
        }
        // Bardic Inspiration: the die a Bard gave turns a miss into a hit when it can.
        if (!hit && attacker.IsPlayer)
        {
            var sheet = attacker.Sheet;
            if (BardicDice.BoostAttack(ref sheet, ref result, target.ArmorClass, _random) is not null)
            {
                attacker.Sheet = sheet;
                hit = result.Total >= target.ArmorClass;
            }
        }
        // Peerless Skill: the character's own Bardic Inspiration, not spent on a final failure.
        if (!hit && attacker.IsPlayer)
        {
            var sheet = attacker.Sheet;
            if (Characters.PeerlessSkill.BoostAttack(StatsOf(attacker), ref sheet, ref result, target.ArmorClass, _random) is { } peerless)
            {
                attacker.Sheet = sheet;
                hit = result.Total >= target.ArmorClass;
                Say(LocalizedText.Create(l => $"  {attacker.Name[l]}{peerless[l]}"));
            }
        }
        // Boon of Combat Prowess, Peerless Aim: once per turn, a missed attack roll becomes a hit.
        if (!hit)
            hit = PeerlessAim(attacker);
        // Stroke of Luck: once per Short or Long Rest, a missed attack roll becomes a hit.
        if (!hit && attacker.IsPlayer)
            hit = StrokeOfLuckAttack(attacker);
        if (hit && target.IsPlayer && !attacker.IsPlayer && TryShield(result.Total, naturalCritical))
            hit = result.Total >= target.ArmorClass;
        if (hit && target.IsPlayer && !attacker.IsPlayer && !naturalCritical && CuttingWords(result.Total) is { } reduced)
            hit = reduced >= target.ArmorClass;
        if (hit && Parry(target, option, result.Total, naturalCritical))
            hit = false;
        if (hit && MonsterShield(target, result.Total, naturalCritical))
            hit = false;
        bool critical = hit && (naturalCritical
            || (range == CombatRange.Melee && (target.Conditions.Has(Condition.Paralyzed) || target.Conditions.Has(Condition.Unconscious))));

        if (attacker.VexTargetId == target.Id)
            attacker.VexTargetId = null;
        attacker.SappedBy = null;
        // Studied Attacks: this attack (hit or miss) spends the readied Advantage against this target; a miss readies it anew.
        if (attacker.IsPlayer && target.IsEnemy && option.SpellId is null && Stats().StudiedAttacksSource is not null)
        {
            if (attacker.StudiedTargetId == target.Id)
                attacker.StudiedTargetId = null;
            if (!hit)
            {
                attacker.StudiedTargetId = target.Id;
                attacker.StudiedTurns = 2;
            }
        }

        var label = kind switch
        {
            AttackKind.Opportunity => new LocalizedText(" (attaque d’Opportunité)", " (Opportunity Attack)"),
            AttackKind.LightExtra => new LocalizedText(" (attaque supplémentaire, Légère)", " (extra attack, Light)"),
            AttackKind.Cleave => LocalizedText.Create(l => $" ({RulesText.Name(WeaponMastery.Cleave)[l]})"),
            AttackKind.HordeBreaker => new LocalizedText(" (Briseur de hordes)", " (Horde Breaker)"),
            AttackKind.BonusUnarmed => new LocalizedText(" (action Bonus, Arts martiaux)", " (Bonus Action, Martial Arts)"),
            AttackKind.Flurry => new LocalizedText(" (Déluge de coups)", " (Flurry of Blows)"),
            AttackKind.Readied => new LocalizedText(" (Intention, Réaction)", " (Ready, Reaction)"),
            AttackKind.Bonus => new LocalizedText(" (action Bonus)", " (Bonus Action)"),
            AttackKind.Retaliation => new LocalizedText(" (Représailles, Réaction)", " (Retaliation, Reaction)"),
            AttackKind.Legendary => new LocalizedText(" (action Légendaire)", " (Legendary Action)"),
            _ => LocalizedText.Empty,
        };
        var outcome = !hit ? new LocalizedText("raté", "miss") : critical ? new("Coup critique !", "Critical Hit!") : new("touché", "hit");
        var line = LocalizedText.Create(l =>
        {
            var sb = new StringBuilder($"{attacker.Name[l]} → {target.Name[l]}, {option.Name[l]}{label[l]}");
            if (result.Mode != RollMode.Normal)
                sb.Append($" [{result.Mode.Name()[l]}{l.Pick(" : ", ": ")}{string.Join(", ", setup.AdvantageSources.Where(s => s.Mode == result.Mode).Select(s => s.Source[l]))}]");
            else if (setup.AdvantageSources.Count > 0)
                sb.Append(l.Pick(" [Avantage et Désavantage s’annulent]", " [Advantage and Disadvantage cancel out]"));
            sb.Append(l.Pick(" : ", ": ")).Append(Dice(result));
            foreach (var modifier in setup.Modifiers)
                sb.Append($" {RulesText.Signed(modifier.Value)} {modifier.Source[l]}");
            sb.Append($" = {result.Total}").Append(l.Pick($" contre CA {target.ArmorClass}", $" vs AC {target.ArmorClass}")).Append($" → {outcome[l]}");
            if (result.AutoFailed)
                sb.Append(" (").AppendJoin(", ", setup.AutoFailSources.Select(s => s[l])).Append(')');
            return sb.ToString();
        });
        Say(line);
        if (hit)
            NoteMultiattackDefense(attacker, target);

        // An attack that deals no damage (the roper's Tentacle): only what a hit does.
        if (hit && option.NoDamage)
        {
            ApplyOnHit(attacker, option, target, 0, kind);
            return true;
        }
        if (!hit)
        {
            if (option.Mastery == WeaponMastery.Graze && option.AbilityModifier > 0 && kind != AttackKind.Cleave)
            {
                var grazeName = RulesText.Name(WeaponMastery.Graze);
                Damage(attacker, option, target, option.AbilityModifier, option.DamageType, critical: false,
                    LocalizedText.Create(l => $"{grazeName[l]}{l.Pick(" : ", ": ")}{option.AbilityModifier}"));
            }
            return false;
        }

        // Damage: dice (doubled on a Critical Hit) + flat bonus; extra dice from Sneak Attack and "with Advantage" riders.
        var parts = new List<LocalizedText>();
        int total = 0;
        if (option.DamageDice is { } dice)
        {
            bool greatWeapon = option.TwoHandedMelee && attacker.IsPlayer && Stats().GreatWeaponFightingSource is not null;
            var (value, text) = RollDamage(dice, critical, greatWeapon);
            if (attacker.IsPlayer && option.ItemId is not null && attacker.SavageAttackerTurn != _turnCounter && Stats().SavageAttackerSource is { } savage)
            {
                // Savage Attacker: the weapon's dice are rolled twice, the higher roll is kept.
                attacker.SavageAttackerTurn = _turnCounter;
                var (second, secondText) = RollDamage(dice, critical, greatWeapon);
                var kept = Math.Max(value, second);
                var first = text;
                parts.Add(LocalizedText.Create(l => $"{(kept == value ? first : secondText)} ({savage[l]}{l.Pick(" : ", ": ")}{first} / {secondText})"));
                value = kept;
            }
            else
            {
                parts.Add(LocalizedText.Invariant(text));
            }
            total += value;
        }
        int bonus = option.DamageBonus;
        if (kind is AttackKind.LightExtra or AttackKind.Cleave)
        {
            bool keepModifier = option.AbilityModifier < 0 || (kind == AttackKind.LightExtra && Stats().TwoWeaponFightingSource is not null);
            if (!keepModifier)
                bonus -= option.AbilityModifier;
        }
        if (bonus != 0)
        {
            total += bonus;
            parts.Add(LocalizedText.Invariant(RulesText.Signed(bonus)));
        }
        bool strengthAttack = attacker.IsPlayer && option.Ability == Ability.Strength && option.SpellId is null;
        if (strengthAttack && attacker.Raging && Stats().RageDamage is > 0 and var rageDamage)
        {
            total += rageDamage;
            parts.Add(LocalizedText.Create(l => $"+{rageDamage} Rage"));
        }
        // Frenzy: Reckless Attack while raging, the first Strength hit of the turn.
        if (strengthAttack && attacker.Raging && attacker.Reckless && attacker.FrenzyTurn != _turnCounter && Stats().FrenzySource is { } frenzy)
        {
            attacker.FrenzyTurn = _turnCounter;
            var (value, text) = RollDamage(DiceExpression.Parse($"{Stats().RageDamage}d6"), critical, greatWeapon: false);
            total += value;
            parts.Add(LocalizedText.Create(l => $"+ {frenzy[l]} {text}"));
        }
        if (brutal.Count > 0)
        {
            var (value, text) = RollDamage(DiceExpression.Parse($"{Stats().BrutalStrikeDice}d10"), critical, greatWeapon: false);
            total += value;
            parts.Add(LocalizedText.Create(l => $"+ {Stats().BrutalStrikeSource![l]} {text}"));
        }
        if (result.Mode == RollMode.Advantage && option.ExtraDamageWithAdvantage is { } extraDice)
        {
            var (value, text) = RollDamage(extraDice, critical, greatWeapon: false);
            total += value;
            parts.Add(LocalizedText.Invariant("+ " + text));
        }
        List<string> cunning = [];
        if (attacker.IsPlayer && option.FinesseOrRanged && result.Mode == RollMode.Advantage
            && attacker.SneakAttackTurn != _turnCounter && Stats().SneakAttack is { } sneak)
        {
            attacker.SneakAttackTurn = _turnCounter;
            // Cunning Strike (Improved Cunning Strike: up to two effects): each effect's die cost is removed before rolling.
            if (Stats().CunningStrikeSource is not null)
            {
                if (attacker.CunningStrike is { } first)
                    cunning.Add(first);
                if (attacker.CunningStrike2 is { } second)
                    cunning.Add(second);
            }
            attacker.CunningStrike = attacker.CunningStrike2 = null;
            int cost = cunning.Sum(e => CunningStrikeEffects.Concat(DeviousStrikeEffects).First(x => x.Id == e).Cost);
            int count = Math.Max(0, sneak.Count - cost);
            if (count > 0)
            {
                var (value, text) = RollDamage(DiceExpression.Parse($"{count}d6"), critical, greatWeapon: false);
                total += value;
                parts.Add(LocalizedText.Create(l => $"+ {sneak.Source[l]} {text}"));
            }
        }
        total = Weaken(attacker, Math.Max(0, total), parts);
        total = DeflectAttacks(attacker, option, target, total, parts);
        total = SnareMissile(attacker, option, target, total, parts);
        total = DeflectMissile(attacker, option, target, total, parts);
        // Damage of another type (Necrotic Bite…), resisted on its own.
        (int Amount, DamageType Type, string Detail)? other = null;
        if (option.ExtraDamage is { } extraDamage)
        {
            var (value, text) = RollDamage(extraDamage.Dice, critical, greatWeapon: false);
            other = (value, extraDamage.Type, text);
        }
        // Uncanny Dodge: the Reaction halves the damage of the first attack that hits.
        if (target.IsPlayer && !attacker.IsPlayer && total > 0 && !target.ReactionUsed && !target.Incapacitated
            && !attacker.Conditions.Has(Condition.Invisible) && Stats().UncannyDodgeSource is { } dodge)
        {
            target.ReactionUsed = true;
            total /= 2;
            parts.Add(LocalizedText.Create(l => $"÷ 2 ({dodge[l]})"));
            if (other is { } halved)
                other = halved with { Amount = halved.Amount / 2 };
        }
        var damageType = EmpoweredDamageType(attacker, option, target);
        // Boon of Irresistible Offense, Overwhelming Strike: a natural 20 deals extra damage of the attack's own type.
        total = OverwhelmingStrike(attacker, result, damageType, total, parts);
        var detail = LocalizedText.Create(l => string.Join(" ", parts.Select(p => p[l])));
        bool wasHurt = target.HitPoints < target.MaxHitPoints;
        bool wasBloodied = target.Bloodied;
        int dealt = Damage(attacker, option, target, total, damageType, critical, detail, other);
        CorrosiveContact(attacker, option, target, dealt);
        if (option.DrainsMaximum && other is { } drain && target.IsPlayer && !target.Dead)
            DrainMaximum(target, (int)(drain.Amount * DefenseFactor(target, drain.Type)), option.Name);
        if (!target.Dead)
            Adhere(attacker, option, target);
        ReactToHit(attacker, target);
        ArmRampage(attacker, wasBloodied, dealt);
        WeaponPoisonDamage(attacker, option, target, dealt, critical);
        GiantBoonOnHit(attacker, target, dealt);
        Redirect();
        MonsterRedirect();
        if (attacker.IsPlayer)
            MonkOnHit(attacker, option, target, kind);

        foreach (var cunningEffect in cunning)
            ApplyCunningStrike(attacker, target, cunningEffect);
        if (!target.Dead)
            foreach (var brutalEffect in brutal)
                ApplyBrutalStrike(attacker, target, brutalEffect);
        if (!target.Dead)
            MagicWeaponDamage(attacker, option, target, critical);
        if (attacker.IsPlayer && !target.Dead && option.SpellId is null)
            ExtraWeaponDamage(attacker, option, target, critical, wasHurt);
        if (attacker.IsPlayer && !target.Dead)
        {
            if (option.SpellId is null)
                ExtraStrikeDamage(attacker, option, target, critical);
            HuntersMarkDamage(attacker, target, critical);
            SuperiorHuntersPrey(attacker, target, critical);
            MinorElementalsDamage(attacker, target, critical);
            Lifedrinker(attacker, option, target, critical);
            if (!target.Dead)
                HurlThroughHell(attacker, option, target);
        }
        // Remarkable Athlete: a free move right after a Critical Hit.
        if (critical && attacker.IsPlayer && option.SpellId is null && Stats().RemarkableAthleteSource is { } athlete && !attacker.IsDown)
            FreeMove(attacker, athlete);
        if (target.Dead)
            return true;
        ApplyOnHit(attacker, option, target, dealt, kind);
        return true;
    }

    private void ApplyOnHit(Combatant attacker, AttackOption option, Combatant target, int dealt, AttackKind kind)
    {
        if (option.ConditionOnHit is { } condition && option.ConditionOnHitMaxSize is { } maxSize && Size(target) <= maxSize && !target.IsDown)
        {
            if (option.ConditionOnHitUntil is { } until)
                InflictUntil(target, condition, option.Name, until, attacker);
            else
                Inflict(target, condition, LocalizedText.Create(l => option.Name[l]));
        }
        MonsterGrapple(attacker, option, target);
        SaveOnHit(attacker, option, target);
        Curse(attacker, option, target);

        if (option.Mastery is not { } mastery || kind == AttackKind.Cleave)
            return;
        var name = RulesText.Name(mastery);
        switch (mastery)
        {
            case WeaponMastery.Vex when dealt > 0:
                attacker.VexTargetId = target.Id;
                attacker.VexTurns = 2;
                Say(LocalizedText.Create(l => l.Pick($"{name[l]} : Avantage à la prochaine attaque de {attacker.Name[l]} contre {target.Name[l]}.",
                    $"{name[l]}: Advantage on {attacker.Name[l]}’s next attack against {target.Name[l]}.")));
                break;
            case WeaponMastery.Sap:
                target.SappedBy = attacker.Id;
                Say(LocalizedText.Create(l => l.Pick($"{name[l]} : {target.Name[l]} a le Désavantage à sa prochaine attaque.",
                    $"{name[l]}: {target.Name[l]} has Disadvantage on its next attack.")));
                break;
            case WeaponMastery.Slow when dealt > 0:
                target.SlowedBy = attacker.Id;
                target.MovementLeft = Math.Max(0, target.MovementLeft - 10);
                Say(LocalizedText.Create(l => l.Pick($"{name[l]} : Vitesse de {target.Name[l]} réduite de {RulesText.Distance(10, l)}.",
                    $"{name[l]}: {target.Name[l]}’s Speed is reduced by {RulesText.Distance(10, l)}.")));
                break;
            case WeaponMastery.Push when target.IsEnemy && Size(target) <= Definitions.Size.Large && RangeOf(target) == CombatRange.Melee && !target.IsDown:
                PushAway(Actor, target);
                Say(LocalizedText.Create(l => l.Pick($"{name[l]} : {target.Name[l]} est repoussé ({CombatRange.Near.Name()[l]}).",
                    $"{name[l]}: {target.Name[l]} is pushed away ({CombatRange.Near.Name()[l]}).")));
                break;
            case WeaponMastery.Topple when !target.IsDown && !target.Conditions.Has(Condition.Prone):
            {
                int dc = 8 + option.AbilityModifier + option.ProficiencyBonus;
                var save = RollSave(target, Ability.Constitution, dc, Condition.Prone);
                bool failed = save.Success == false;
                Say(LocalizedText.Create(l => $"{name[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, Ability.Constitution))[l]}"));
                if (failed)
                    Inflict(target, Condition.Prone, name);
                break;
            }
            case WeaponMastery.Cleave when option.Melee && !attacker.CleaveUsed && attacker.IsPlayer:
            {
                var second = Enemies.FirstOrDefault(e => e != target && !e.Dead && RangeOf(e) == CombatRange.Melee);
                if (second is null)
                    break;
                attacker.CleaveUsed = true;
                ResolveAttack(attacker, option, second, AttackKind.Cleave);
                break;
            }
        }
    }

    private void ApplyCunningStrike(Combatant attacker, Combatant target, string effect)
    {
        var name = CunningStrikeEffects.Concat(DeviousStrikeEffects).First(e => e.Id == effect).Name;
        var source = LocalizedText.Create(l => $"{Stats().CunningStrikeSource![l]}, {name[l]}");
        if (effect == "withdraw")
        {
            FreeMove(attacker, source);
            return;
        }
        if (target.Dead || target.IsDown)
            return;
        var stats = Stats();
        int dc = 8 + stats.AbilityModifier(Ability.Dexterity) + stats.ProficiencyBonus;
        switch (effect)
        {
            case "daze":
            {
                if (target.Dazed || target.DazedPending)
                    return;
                var save = RollSave(target, Ability.Constitution, dc, null);
                Say(LocalizedText.Create(l => $"  {source[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, Ability.Constitution))[l]}"));
                if (save.Success != true)
                {
                    target.DazedPending = true;
                    Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} sera hébété à son prochain tour.", $"  {target.Name[l]} will be dazed on its next turn.")));
                }
                return;
            }
            case "obscure":
            {
                if (target.Conditions.Has(Condition.Blinded))
                    return;
                var save = RollSave(target, Ability.Dexterity, dc, Condition.Blinded);
                Say(LocalizedText.Create(l => $"  {source[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, Ability.Dexterity))[l]}"));
                if (save.Success != true)
                    InflictUntil(target, Condition.Blinded, source, ConditionEnd.TargetTurnEnd, target);
                return;
            }
            case "knockout":
            {
                if (target.Conditions.Has(Condition.Unconscious))
                    return;
                var save = RollSave(target, Ability.Constitution, dc, Condition.Unconscious);
                Say(LocalizedText.Create(l => $"  {source[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, Ability.Constitution))[l]}"));
                if (save.Success != true)
                {
                    Inflict(target, Condition.Unconscious, source);
                    Hold(target, dc, Condition.Unconscious, Ability.Constitution);
                }
                return;
            }
        }
        if (target.Conditions.Has(Condition.Prone))
            return;
        if (Size(target) > Definitions.Size.Large)
        {
            Say(LocalizedText.Create(l => l.Pick($"  {source[l]} : {target.Name[l]} est trop grand.", $"  {source[l]}: {target.Name[l]} is too big.")));
            return;
        }
        var trip = RollSave(target, Ability.Dexterity, dc, Condition.Prone);
        Say(LocalizedText.Create(l => $"  {source[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(trip, SaveLabel(target, Ability.Dexterity))[l]}"));
        if (trip.Success != true)
            Inflict(target, Condition.Prone, source);
    }

    /// <summary>Size category: a monster's, a party character's species size (their Wild Shape beast's).</summary>
    private Size Size(Combatant c) => c.Monster is { } monster ? (Size)Math.Max(0, (int)(FormOf(c)?.Size ?? monster.Size) - c.Shrink) : (c.IsPlayer ? WildShapeBeastOf(c)?.Size ?? StatsOf(c).Size : Definitions.Size.Medium);

    private void Inflict(Combatant target, Condition condition, LocalizedText source)
    {
        if (target.Monster?.ConditionImmunities.Contains(condition) == true || target.Conditions.Has(condition) || MindlessRageImmune(target, condition) || AuraImmune(target, condition)
            || (target.IsPlayer && StatsOf(target).ConditionImmunities.Contains(condition)))
            return;
        target.Conditions = target.Conditions.With(condition);
        Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} subit l’état {RulesText.Name(condition)[l]} ({source[l]}).",
            $"{target.Name[l]} has the {RulesText.Name(condition)[l]} condition ({source[l]}).")));
    }

    private (int Value, string Text) RollDamage(DiceExpression dice, bool critical, bool greatWeapon)
    {
        int total = 0;
        var terms = new List<string>();
        foreach (var term in dice.Terms)
        {
            // A flat bonus within the dice string itself (Finger of Death's "7d8+30", Regenerate's "4d8+15"): added once,
            // never doubled on a Critical Hit (unlike a monster/weapon attack's own DamageBonus, kept apart by AttackOption).
            if (term is ConstantTerm c)
            {
                total += c.Sign * c.Value;
                terms.Add(RulesText.Signed(c.Sign * c.Value));
                continue;
            }
            if (term is not DiceTerm d)
                continue;
            int count = critical ? d.Count * 2 : d.Count;
            var values = new List<string>();
            int sum = 0;
            // Overchannel (Evoker level 14): every die of the spell's damage rolls its maximum.
            var rolled = _overchannelMax ? Enumerable.Repeat(d.Sides, count).ToList()
                : Empower(Enumerable.Range(0, count).Select(_ => _random.NextInt(1, d.Sides)).ToList(), d.Sides);
            for (int i = 0; i < count; i++)
            {
                int value = rolled[i];
                if (greatWeapon && value <= 2)
                {
                    values.Add($"{value}→3");
                    value = 3;
                }
                else
                {
                    values.Add(value.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }
                sum += value;
            }
            total += d.Sign * sum;
            terms.Add($"{count}d{d.Sides} [{string.Join(", ", values)}]");
        }
        return (total, string.Join(" + ", terms));
    }

    internal double DefenseFactor(Combatant target, DamageType type) =>
        target.Monster is { } monster
            ? monster.Immunities.Contains(type) ? 0 : monster.Resistances.Contains(type) || WaterResists(type) ? (monster.Vulnerabilities.Contains(type) ? 1 : 0.5) : monster.Vulnerabilities.Contains(type) ? 2 : 1
            : PlayerResists(type) || WaterResists(type) ? 0.5 : 1;

    /// <summary>Underwater Combat: anything underwater has Resistance to Fire damage.</summary>
    private bool WaterResists(DamageType type) => Underwater && type == DamageType.Fire;

    /// <summary>A combatant's Swim Speed: a monster's, a Wild Shape beast's, or a character's (Ring of Swimming…).</summary>
    public int SwimSpeed(Combatant c) => c.IsPlayer ? WildShapeBeastOf(c)?.SwimSpeed ?? StatsOf(c).SwimSpeed : c.Monster?.SwimSpeed ?? 0;

    /// <summary>The <see cref="Actor"/>'s Resistances: the sheet's, plus Bludgeoning, Piercing and Slashing while raging, plus Nature's Sanctuary's, Superior Hunter's Defense's and the Monk's Superior Defense's (every type but Force).</summary>
    private bool PlayerResists(DamageType type) =>
        Stats().Resistances.Contains(type) || (Actor.Raging && type is DamageType.Bludgeoning or DamageType.Piercing or DamageType.Slashing)
        || NaturesSanctuaryResistanceType(Actor) == type
        || (Actor.SuperiorDefenseTurn == _turnCounter && Actor.SuperiorDefenseType == type)
        || (Actor.MonkSuperiorDefenseUntilRound > 0 && Round <= Actor.MonkSuperiorDefenseUntilRound && !Actor.Incapacitated && type != DamageType.Force);

    private (int Amount, LocalizedText? Note) AdjustForDefenses(Combatant attacker, Combatant target, int amount, DamageType type)
    {
        var name = RulesText.Name(type);
        if (target.Monster is { } monster)
        {
            if (monster.Immunities.Contains(type))
                return (0, LocalizedText.Create(l => l.Pick($"immunité ({name[l]})", $"immunity ({name[l]})")));
            // Boon of Irresistible Offense, Overcome Defenses: Bludgeoning, Piercing and Slashing damage always ignores Resistance (not Immunity, above).
            bool resists = !IgnoresPhysicalResistance(attacker, type) && (monster.Resistances.Contains(type) || WaterResists(type));
            // Resistance and Vulnerability to the same damage cancel out (underwater Fire on a creature vulnerable to it).
            if (resists && monster.Vulnerabilities.Contains(type))
                return (amount, LocalizedText.Create(l => l.Pick($"résistance sous l’eau et vulnérabilité ({name[l]})", $"underwater resistance and vulnerability ({name[l]})")));
            if (resists)
                return (amount / 2, LocalizedText.Create(l => l.Pick($"résistance ({name[l]}{(WaterResists(type) && !monster.Resistances.Contains(type) ? ", sous l’eau" : "")})",
                    $"resistance ({name[l]}{(WaterResists(type) && !monster.Resistances.Contains(type) ? ", underwater" : "")})")));
            if (monster.Vulnerabilities.Contains(type))
                return (amount * 2, LocalizedText.Create(l => l.Pick($"vulnérabilité ({name[l]})", $"vulnerability ({name[l]})")));
            return (amount, null);
        }
        return PlayerResists(type) || WaterResists(type)
            ? (amount / 2, LocalizedText.Create(l => l.Pick($"résistance ({name[l]}{(WaterResists(type) && !PlayerResists(type) ? ", sous l’eau" : "")})",
                $"resistance ({name[l]}{(WaterResists(type) && !PlayerResists(type) ? ", underwater" : "")})")))
            : (amount, null);
    }

    /// <summary>Applies damage (defenses, Temporary Hit Points, 0 HP rules) and logs it. Returns the damage actually taken.</summary>
    /// <param name="other">Damage of another type dealt by the same hit (rolled, its type, the roll's text): resisted on its own.</param>
    private int Damage(Combatant attacker, AttackOption option, Combatant target, int amount, DamageType type, bool critical, LocalizedText detail,
        (int Amount, DamageType Type, string Detail)? other = null) =>
        As(target.IsPlayer && target.PossessedBy is not null ? target : PartyMemberOf(attacker, target), () => DamageCore(attacker, option, target, amount, type, critical, detail, other));

    private int DamageCore(Combatant attacker, AttackOption option, Combatant target, int amount, DamageType type, bool critical, LocalizedText detail,
        (int Amount, DamageType Type, string Detail)? other)
    {
        Threaten(attacker, target);
        target.Noticed = true;
        // Lightning Absorption: that damage heals the monster instead.
        int absorbed = Absorbs(target, type, amount);
        int otherAbsorbed = other is { } absorbedOther ? Absorbs(target, absorbedOther.Type, absorbedOther.Amount) : 0;
        if (absorbed > 0 || otherAbsorbed > 0)
        {
            if (absorbed > 0)
                AbsorbDamage(target, type, absorbed);
            if (otherAbsorbed > 0)
                AbsorbDamage(target, other!.Value.Type, otherAbsorbed);
            if (absorbed > 0 && (other is null || otherAbsorbed > 0))
                return 0;
            if (absorbed > 0)
                return DamageCore(attacker, option, target, other!.Value.Amount, other.Value.Type, critical, LocalizedText.Invariant(other.Value.Detail), null);
            other = null;
        }
        bool wasDead = target.Dead;
        TriggerSuperiorHuntersDefense(target, type, amount);
        var (adjusted, note) = AdjustForDefenses(attacker, target, amount, type);
        CountLimbDamage(target, type, adjusted);
        CountHeadDamage(target, type, adjusted);
        LocalizedText? otherNote = null;
        if (other is { } second)
        {
            (var otherAdjusted, otherNote) = AdjustForDefenses(attacker, target, second.Amount, second.Type);
            CountLimbDamage(target, second.Type, otherAdjusted);
            CountHeadDamage(target, second.Type, otherAdjusted);
            adjusted += otherAdjusted;
        }
        if (adjusted > 0)
        {
            StopRegeneration(target, type);
            if (other is { } stopping)
                StopRegeneration(target, stopping.Type);
        }
        // Warding Bond: Resistance to all damage while its caster stands; the caster takes the same damage afterwards.
        var bondCaster = WardingBondCaster(target);
        if (bondCaster is not null && adjusted > 1 && note is null)
            adjusted /= 2;
        if (target.IsPlayer)
            adjusted = StonesEndurance(OnPlayerDamaged(adjusted));
        if (attacker.IsPlayer && adjusted > 0)
            EndInvisibility();
        int before = target.HitPoints;
        int temporary = Math.Min(target.TemporaryHitPoints, adjusted);
        target.TemporaryHitPoints -= temporary;
        int damage = adjusted - temporary;
        // Cloak of Displacement: damage suppresses it until the start of the wearer's next turn.
        if (adjusted > 0)
            target.DisplacementSuppressed = true;
        var consequences = new List<LocalizedText>();
        bool stoodUp = false;

        if (target.HitPoints == 0 && target.IsPlayer && !target.Dead && damage > 0)
        {
            // Damage at 0 HP: one death saving throw failure (two on a Critical Hit), death if it equals the HP maximum.
            target.Stable = false;
            target.DeathSaveFailures += critical ? 2 : 1;
            if (damage >= target.MaxHitPoints || target.DeathSaveFailures >= 3)
            {
                target.Dead = true;
                consequences.Add(new("meurt", "dies"));
            }
            else
            {
                consequences.Add(LocalizedText.Create(l => l.Pick($"échec de jet de sauvegarde contre la mort ({target.DeathSaveFailures}/3)",
                    $"death saving throw failure ({target.DeathSaveFailures}/3)")));
            }
        }
        else if (damage > 0)
        {
            target.HitPoints = Math.Max(0, before - damage);
            if (target.HitPoints == 0)
            {
                int excess = damage - before;
                if (target.IsPlayer)
                {
                    if (DeathWardSaves(target))
                    {
                        consequences.Add(new("Protection contre la mort : reste à 1 point de vie, le sort prend fin", "Death Ward: stays at 1 Hit Point, the spell ends"));
                    }
                    else if (option.Curse == MonsterCurse.MummyRot)
                    {
                        target.Dead = true;
                        consequences.Add(LocalizedText.Create(l => l.Pick($"{option.Name[l]} : meurt, réduit en poussière", $"{option.Name[l]}: dies and turns to dust")));
                    }
                    else if (BecomeLycanthrope(target) is { } turned)
                    {
                        consequences.Add(turned);
                    }
                    else if (excess >= target.MaxHitPoints)
                    {
                        target.Dead = true;
                        consequences.Add(new("Dégâts massifs : meurt sur le coup", "Massive damage: dies instantly"));
                    }
                    else if (RelentlessEndurance(target))
                    {
                        stoodUp = true;
                        consequences.Add(new("Acharnement : reste à 1 point de vie", "Relentless Endurance: stays at 1 Hit Point"));
                    }
                    else if (RelentlessRage(target) is { } relentless)
                    {
                        stoodUp = true;
                        int hp = relentless;
                        consequences.Add(LocalizedText.Create(l => l.Pick($"Rage implacable : réussi, points de vie ramenés à {hp}", $"Relentless Rage: succeeded, Hit Points set to {hp}")));
                    }
                    else
                    {
                        target.Conditions = target.Conditions.With(Condition.Unconscious).With(Condition.Prone);
                        target.DeathSaveSuccesses = target.DeathSaveFailures = 0;
                        consequences.Add(new("tombe Inconscient à 0 point de vie", "falls Unconscious at 0 Hit Points"));
                        if (DroppedByAttack(option, target) is { } dropped)
                            consequences.Add(dropped);
                    }
                }
                else if (KnocksOut(attacker, option, target))
                {
                    KnockOutAtZero(target);
                    consequences.Add(new("assommé : tombe Inconscient à 1 point de vie", "knocked out: falls Unconscious at 1 Hit Point"));
                }
                else if (Regenerates(target))
                {
                    var regeneration = target.Monster!.Traits.OfType<RegenerationTrait>().First();
                    consequences.Add(LocalizedText.Create(l => l.Pick($"à terre à 0 point de vie, mais vivant ({regeneration.Name[l]})", $"down at 0 Hit Points, but alive ({regeneration.Name[l]})")));
                }
                else if (target.Monster!.Traits.OfType<UndeadFortitudeTrait>().FirstOrDefault() is { } fortitude && type != DamageType.Radiant && !critical)
                {
                    var save = RollSave(target, Ability.Constitution, 5 + damage, null);
                    var saveText = D20TestText.Describe(save, SaveLabel(target, Ability.Constitution));
                    if (save.Success == true)
                    {
                        target.HitPoints = 1;
                        stoodUp = true;
                        consequences.Add(LocalizedText.Create(l => $"{fortitude.Name[l]} : {saveText[l]}, " + l.Pick("reste à 1 point de vie", "stays at 1 Hit Point")));
                    }
                    else
                    {
                        target.Dead = true;
                        consequences.Add(LocalizedText.Create(l => $"{fortitude.Name[l]} : {saveText[l]}, " + l.Pick("meurt", "dies")));
                    }
                }
                else
                {
                    target.Dead = true;
                    consequences.Add(new("meurt", "dies"));
                }
            }
        }

        Say(LocalizedText.Create(l =>
        {
            var sb = new StringBuilder(l.Pick("  Dégâts : ", "  Damage: ")).Append(detail[l]);
            sb.Append($" = {amount} {RulesText.Name(type)[l]}");
            if (other is { } second)
                sb.Append($" + {second.Detail} = {second.Amount} {RulesText.Name(second.Type)[l]}");
            var notes = new[] { note, otherNote }.OfType<LocalizedText>().Select(n => n[l]).ToList();
            if (notes.Count > 0)
                sb.Append($" ({string.Join(", ", notes)} → {adjusted})");
            if (temporary > 0)
                sb.Append(l.Pick($", {temporary} absorbés par les PV temporaires", $", {temporary} absorbed by Temporary Hit Points"));
            sb.Append($". {target.Name[l]}{l.Pick(" : ", ": ")}{before} → {target.HitPoints} {l.Pick("PV", "HP")}");
            foreach (var consequence in consequences)
                sb.Append(", ").Append(consequence[l]);
            if (!target.IsDown && target.Bloodied && before > target.MaxHitPoints / 2)
                sb.Append(l.Pick(", En péril", ", Bloodied"));
            return sb.Append('.').ToString();
        }), DamageHighlight(attacker, option, target, before, damage, critical, stoodUp));
        if (target.IsPlayer && target.HitPoints == 0 && target.WildShapeForm is not null)
            EndWildShape(target, new("0 point de vie", "0 Hit Points"));
        // Invisibility and Sanctuary of a monster end when it deals damage.
        if (!attacker.IsPlayer && attacker != target && damage > 0)
            MonsterActed(attacker, new("dégâts infligés", "deals damage"));
        if (target.IsPlayer)
        {
            OnDamaged(attacker, target, damage);
            ConcentrationCheck(damage);
            HeldSpellCheck(target, damage);
        }
        else
        {
            OnDamaged(attacker, target, damage);
            MonsterConcentrationCheck(target, damage);
            Split(target, before, type, other?.Type);
        }
        // Dark One's Blessing: reducing an enemy to 0 Hit Points.
        if (attacker.IsPlayer && target.IsEnemy && target.Killed && damage > 0 && Stats().DarkOnesBlessingSource is { } blessing && !attacker.IsDown)
        {
            int temp = Math.Max(1, Stats().AbilityModifier(Ability.Charisma) + Stats().ClassLevel("warlock"));
            if (temp > attacker.TemporaryHitPoints)
            {
                attacker.TemporaryHitPoints = temp;
                Say(LocalizedText.Create(l => l.Pick($"  {blessing[l]} : {temp} points de vie temporaires.", $"  {blessing[l]}: {temp} Temporary Hit Points.")));
            }
        }
        if (target.IsPlayer && !attacker.IsPlayer && damage > 0)
        {
            HellishRebuke(attacker);
            Retaliate(attacker, target);
            StormsThunder(attacker);
            FireShield(attacker, target, option, damage);
        }
        if (bondCaster is not null && damage > 0 && !IsOver)
        {
            Say(LocalizedText.Create(l => l.Pick($"  Lien de protection : {bondCaster.Name[l]} subit autant de dégâts.", $"  Warding Bond: {bondCaster.Name[l]} takes the same damage.")));
            DamageCore(attacker, option, bondCaster, damage, type, critical: false, LocalizedText.Invariant(damage.ToString()), null);
            DropOrphanedSpells();
        }
        // Oil: Fire damage sets it alight.
        IgniteOil(attacker, target, adjusted > 0 && (type == DamageType.Fire || other?.Type == DamageType.Fire));
        if (!wasDead && target.Killed && !target.IsPlayer && !IsOver)
            DeathBurst(target);
        CheckOutcome();
        return damage;
    }

    /// <summary>The party character whose Warding Bond protects <paramref name="target"/> (standing), or null.</summary>
    private Combatant? WardingBondCaster(Combatant target) =>
        target.IsPlayer && target.Sheet.ActiveSpells.Contains("warding-bond") && target.Sheet.ReceivedSpells.TryGetValue("warding-bond", out var by)
            && Party.FirstOrDefault(p => p != target && p.Sheet.Name == by) is { Dead: false, HitPoints: > 0 } caster
            ? caster : null;

    /// <summary>What the GM narrates of a damage roll, or null when it is not decisive.</summary>
    private static LocalizedText? DamageHighlight(Combatant attacker, AttackOption option, Combatant target, int before, int damage, bool critical, bool stoodUp)
    {
        if (damage <= 0)
            return null;
        string Crit(Language l) => critical ? l.Pick(" d’un Coup critique", " with a Critical Hit") : "";
        string With(Language l) => $"{option.Name[l]}, {damage} {l.Pick("dégâts", "damage")}";

        if (target.KnockedOut)
            return LocalizedText.Create(l => l.Pick($"{attacker.Name[l]} assomme {target.Name[l]}{Crit(l)} ({With(l)}) : Inconscient, vivant.", $"{attacker.Name[l]} knocks out {target.Name[l]}{Crit(l)} ({With(l)}): Unconscious, alive."));
        if (target.BecameMonster is not null)
            return TurnedHighlight(target);
        if (target.Dead)
            return target.IsPlayer
                ? LocalizedText.Create(l => l.Pick($"{attacker.Name[l]} tue {target.Name[l]}{Crit(l)} ({With(l)}).", $"{attacker.Name[l]} kills {target.Name[l]}{Crit(l)} ({With(l)})."))
                : LocalizedText.Create(l => l.Pick($"{attacker.Name[l]} abat {target.Name[l]}{Crit(l)} ({With(l)}).", $"{attacker.Name[l]} slays {target.Name[l]}{Crit(l)} ({With(l)})."));
        if (target.IsPlayer && before > 0 && target.HitPoints == 0)
            return LocalizedText.Create(l => l.Pick(
                $"{attacker.Name[l]} terrasse {target.Name[l]}{Crit(l)} ({With(l)}) : {target.Name[l]} tombe Inconscient à 0 point de vie.",
                $"{attacker.Name[l]} fells {target.Name[l]}{Crit(l)} ({With(l)}): {target.Name[l]} falls Unconscious at 0 Hit Points."));
        if (stoodUp)
            return LocalizedText.Create(l => l.Pick(
                $"{target.Name[l]} devrait tomber sous le coup de {attacker.Name[l]} ({With(l)}) mais se relève, mû par la Robustesse de la non-vie.",
                $"{target.Name[l]} should fall to {attacker.Name[l]}’s blow ({With(l)}) but keeps standing, driven by Undead Fortitude."));
        if (critical)
            return LocalizedText.Create(l => l.Pick(
                $"Coup critique de {attacker.Name[l]} sur {target.Name[l]} ({With(l)}, {target.HitPoints}/{target.MaxHitPoints} PV restants).",
                $"Critical Hit by {attacker.Name[l]} on {target.Name[l]} ({With(l)}, {target.HitPoints}/{target.MaxHitPoints} HP left)."));
        return null;
    }

    /// <param name="magical">A save against a spell or another magical effect (Magic Resistance).</param>
    /// <param name="modeSource">What gives <paramref name="mode"/> (shown with the roll); "fighting" by default.</param>
    private D20TestResult RollSave(Combatant c, Ability ability, int dc, Condition? against, RollMode mode = RollMode.Normal, bool magical = false, LocalizedText? modeSource = null) =>
        As(c, () => RollSaveCore(c, ability, dc, against, mode, magical, modeSource));

    private D20TestResult RollSaveCore(Combatant c, Ability ability, int dc, Condition? against, RollMode mode, bool magical, LocalizedText? modeSource)
    {
        var spec = D20TestSpec.Save(ability, dc) with { Against = against };
        var setup = c.IsPlayer
            ? Stats().BuildTest(spec)
            : MonsterTest(c, spec, RulesText.Abbreviation(ability), c.Monster!.SavingThrow(ability));
        if (c.Dodging && ability == Ability.Dexterity && !c.Incapacitated)
            setup.AddAdvantage(new("Esquive", "Dodge"), RollMode.Advantage);
        if (mode != RollMode.Normal)
            setup.AddAdvantage(modeSource ?? new("combat en cours", "fighting"), mode);
        if (c.IsPlayer && ability == Ability.Dexterity && HasEffect("haste"))
            setup.AddAdvantage(new("Hâte", "Haste"), RollMode.Advantage);
        // Holy Aura: Advantage on all saving throws for the caster (the game's rule: self only, not the whole 30-foot Emanation).
        if (c.IsPlayer && HasEffect("holy-aura"))
            setup.AddAdvantage(new("Aura sacrée", "Holy Aura"), RollMode.Advantage);
        // An item giving Advantage on saving throws against spells and other magical effects (Spellguard Shield).
        if (c.IsPlayer && magical && Stats().MagicSaveAdvantageSource is { } spellResistance)
            setup.AddAdvantage(spellResistance, RollMode.Advantage);
        if (c.Raging && ability == Ability.Strength)
            setup.AddAdvantage(new("Rage", "Rage"), RollMode.Advantage);
        AddWeakness(setup, c, ability);
        if (c.IsPlayer ? HasEffect("bless") : c.BlessedBy is not null)
            setup.AddModifier(new("Bénédiction", "Bless"), _random.NextInt(1, 4));
        if (c.IsPlayer && against == Condition.Poisoned && Consumables.HasEffect(ActorSheet, Consumables.AntitoxinEffect))
            setup.AddAdvantage(new("Antidote", "Antitoxin"), RollMode.Advantage);
        // Cover: an enemy out of melee is behind it against the party's effects.
        if (ability == Ability.Dexterity && c.IsEnemy && CoverAgainst(RangeOf(c)) is > 0 and var cover)
            setup.AddModifier(CoverName(Cover), cover);
        if (AuraOfProtectionFor(c) is { } aura)
            setup.AddModifier(aura.Source, aura.Bonus);
        AddMonsterSaveModifiers(setup, c, magical);
        if (c.StaggeringBlowDisadvantage)
        {
            setup.AddAdvantage(new("Coup stupéfiant", "Staggering Blow"), RollMode.Disadvantage);
            c.StaggeringBlowDisadvantage = false;
        }
        var result = D20TestResolver.Resolve(setup, _random);
        result = Countercharm(c, setup, against, result);
        result = DisciplinedSurvivor(c, setup, result);
        result = Indomitable(c, setup, result);
        result = BoostFate(c, result);
        result = DarkLuck(c, result);
        result = Inspire(c, setup, result);
        result = StrokeOfLuckSave(c, result);
        return LegendaryResistance(c, result);
    }

    private D20TestSetup MonsterTest(Combatant c, D20TestSpec spec, LocalizedText source, int modifier)
    {
        var setup = new D20TestSetup(spec).AddModifier(source, modifier);
        ConditionRules.ApplyToOwnTest(setup, c.Conditions);
        if (spec.Kind == D20TestKind.AbilityCheck)
            AddSunlightSensitivity(setup, c);
        return setup;
    }

    private static LocalizedText SaveLabel(Combatant c, Ability ability) => LocalizedText.Create(l => l.Pick(
        $"{c.Name[l]}, jet de sauvegarde {RulesText.OfAbility(ability)}", $"{c.Name[l]}, {RulesText.Name(ability)[l]} saving throw"));

    private static string Dice(D20TestResult result) =>
        "[" + string.Join(", ", result.Dice.Select(d => d.Kept ? $"{d.Value}" : $"({d.Value})")) + "]";

    // ───────────────────────────── Outcome and log ─────────────────────────────

    private void CheckOutcome()
    {
        if (IsOver)
            return;
        CheckGrapples();
        CheckRiders();
        CheckSwallowed();
        CheckPossessions();
        CheckMonsterConcentration();
        if (Enemies.All(e => e.Dead))
            Finish(CombatOutcome.Victory);
        // Defeat: no party character is standing and none is dying any more (dead, or Stable at the mercy of the enemies), or
        // turned to stone (Petrified). A dead hero does not end the fight while a companion stands (death is reversible: a
        // companion may bring them back with Revivify, and the fight goes on with the companions' turns).
        else if (Party.All(p => p.Dead || (p.HitPoints == 0 && p.Stable) || p.Conditions.Has(Condition.Petrified)))
            Finish(CombatOutcome.Defeat);
    }

    private void Finish(CombatOutcome outcome)
    {
        Outcome = outcome;
        Say(LocalizedText.Create(l => outcome switch
        {
            CombatOutcome.Victory => l.Pick($"Victoire ! {ExperienceEarned} PX.", $"Victory! {ExperienceEarned} XP."),
            CombatOutcome.Defeat => Companions.Count > 0 && !Player.Dead
                ? l.Pick($"Défaite : {Player.Name[l]} et ses compagnons sont hors de combat, à la merci de leurs adversaires.", $"Defeat: {Player.Name[l]} and their companions are down, at the mercy of the enemies.")
                : Player.Dead
                ? l.Pick($"Défaite : {Player.Name[l]} a succombé.", $"Defeat: {Player.Name[l]} is dead.")
                : l.Pick($"Défaite : {Player.Name[l]} est hors de combat, à la merci de ses adversaires.", $"Defeat: {Player.Name[l]} is down, at the mercy of the enemies."),
            CombatOutcome.Escaped => l.Pick("Le combat prend fin : fuite.", "The fight ends: escape."),
            _ => l.Pick("Combat interrompu (trop de rounds).", "Fight interrupted (too many rounds)."),
        }));
    }

    private void Say(LocalizedText text, LocalizedText? highlight = null) => _log.Add(new CombatLogEntry(Round, text, highlight));
}
