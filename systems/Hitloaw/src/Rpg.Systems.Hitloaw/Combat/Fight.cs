using Rpg.Core.Dice;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;
using Rpg.Systems.Hitloaw.Definitions;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Combat;

/// <summary>
/// A fight of RULES.md, 6: side initiative, rows, attacks, skills and chants resolved at the end of the round. It runs by itself
/// until the hero has something to decide (<see cref="AwaitsHero"/>) or it is over; companions play their tactics
/// (<see cref="Tactics"/>), monsters attack someone of the front row at random.
/// </summary>
public sealed partial class Fight
{
    private readonly FightState _state;
    private readonly IRandomSource _random;
    private readonly IReadOnlyList<FightMember> _members;

    private Fight(FightState state, IReadOnlyList<FightMember> members, IRandomSource random)
    {
        _state = state;
        _members = members;
        _random = random;
    }

    /// <summary>Starts a fight and plays it up to the hero's first turn. The hero is the first of <paramref name="members"/>.</summary>
    /// <param name="survivors">
    /// Monsters left by a fight the party lost: when one of <paramref name="foes"/> is such a monster, it is the same fight going
    /// on — they come back with their wounds instead of the groups of their kind, the other groups join them. Else they are elsewhere.
    /// </param>
    /// <param name="formation">Fought in formation (RULES.md, 6.7).</param>
    /// <param name="domain">In the labyrinth of a member (docs/SECRETS.md, Domain): its monsters give nothing.</param>
    /// <param name="call">The monster this member may call there today; null: none.</param>
    public static Fight Start(IReadOnlyList<FightMember> members, IReadOnlyList<FoeGroup> foes, IRandomSource random, Surprised? surprise = null, IReadOnlyList<Fighter>? survivors = null, bool labyrinth = false, FightCause? cause = null, string? area = null,
        IReadOnlyList<FightAlly>? allies = null, bool formation = false, BondedBeast? beast = null, bool domain = false, DomainCall? call = null)
    {
        // Outside, a monster is always level 1.
        var state = new FightState
        {
            Formation = formation,
            Domain = domain,
            Call = call,
            Area = labyrinth ? area : null,
            Labyrinth = labyrinth || foes.Any(g => g.Person is null && g.Foe.Level > 1),
            Cause = foes.Any(g => g.Person is not null) ? cause ?? DefaultCause(foes) : null,
        };
        foreach (var member in members.Where(m => !m.Character.IsDead))
        {
            var stats = member.Character.Stats;
            state.Fighters.Add(new Fighter
            {
                Id = member.Id,
                Name = LocalizedText.Invariant(member.Character.Name),
                Member = member.Id,
                MaxHitPoints = stats.MaxHitPoints,
                HitPoints = stats.HitPoints,
                Poison = member.Character.Sheet.Poison,
                Back = members.Count + (allies?.Count ?? 0) > 1 && FightsFromTheBack(stats),
            });
        }
        // Those going along come whole to each fight: nothing keeps their wounds.
        state.Fighters.AddRange((allies ?? []).Select((ally, i) =>
        {
            var sheet = CharacterBuilder.Person(ally.Name, ally.Person);
            var stats = new CharacterStats(sheet);
            return new Fighter
            {
                Id = $"a{i + 1}",
                Name = LocalizedText.Invariant(ally.Name),
                Npc = ally.Name,
                Person = sheet,
                MaxHitPoints = stats.MaxHitPoints,
                HitPoints = stats.MaxHitPoints,
                Back = FightsFromTheBack(stats),
            };
        }).ToList());
        if (beast is not null)
            state.Fighters.Add(Tamed(beast.Species, beast.LevelNow));
        bool Survives(FoeGroup group) => survivors?.Any(s => s.Creature == group.Foe.Id) == true;
        if (foes.Any(Survives))
        {
            // The lost fight may have been in formation, this one not: monsters then keep no rows.
            foreach (var survivor in survivors!)
                (survivor.Reserve, survivor.Back) = (false, survivor.Back && !survivor.IsMonster);
            state.Fighters.AddRange(survivors!);
            foes = [.. foes.Where(g => !Survives(g))];
        }
        int before = state.Fighters.Where(f => f.IsFoe).Select(f => int.Parse(f.Id[1..], System.Globalization.CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        int many = foes.Sum(g => g.Count);
        state.Fighters.AddRange(foes.SelectMany(g => Enumerable.Range(1, g.Count).Select(_ => g)).Select((g, i) =>
        {
            var name = Named(g, foes, i);
            var sheet = g.Person is { } person ? CharacterBuilder.Person(name.English, person) : null;
            var stats = sheet is null ? null : new CharacterStats(sheet);
            int health = stats?.MaxHitPoints ?? ((MonsterStats)g.Foe).HitPoints;
            return new Fighter
            {
                Id = $"m{before + i + 1}",
                Name = name,
                Creature = g.Foe.Id,
                Person = sheet,
                Npc = g.Npc,
                MaxHitPoints = health,
                HitPoints = health,
                Back = many > 1 && stats is not null && FightsFromTheBack(stats),
            };
        }).ToList());
        var fight = new Fight(state, members, random);
        fight.Say(LocalizedText.Create(l => l.Pick("Combat contre : ", "Fight against: ") + string.Join(", ", fight.Foes.Select(m => m.Name[l])) + "."));
        if (formation)
            fight.Deploy();
        fight.RollInitiative(surprise);
        fight.BeginRound(surprise);
        fight.Advance();
        return fight;
    }

    /// <summary>A tamed monster on the party's side: an ordinary monster of its level, whole unless it was just bonded.</summary>
    private static Fighter Tamed(string species, int level, int? hitPoints = null, int number = 1, bool called = false)
    {
        var stats = new MonsterStats(Catalog.Instance.Monsters.First(m => m.Id == species), level, false);
        return new Fighter { Id = $"b{number}", Name = stats.Name, Beast = species, BeastLevel = level, Called = called, MaxHitPoints = stats.HitPoints, HitPoints = hitPoints ?? stats.HitPoints };
    }

    private static FightCause DefaultCause(IReadOnlyList<FoeGroup> foes) => foes.Any(g => g.Person?.Job.Id == "outlaw") ? FightCause.Outlaws : FightCause.SelfDefense;

    /// <summary>Goes on with a saved fight.</summary>
    public static Fight Resume(FightState state, IReadOnlyList<FightMember> members, IRandomSource random) => new(state, members, random);

    public FightState State => _state;
    public List<EncounterLine> Log { get; } = [];
    public bool IsOver => _state.Outcome != FightOutcome.None;
    public FightOutcome Outcome => _state.Outcome;
    public int Round => _state.Round;

    /// <summary>The turn of someone the player commands (<see cref="Actor"/>), with a choice to make.</summary>
    public bool AwaitsHero => !IsOver && _state.Started && _state.Queue.Count > 0 && Commanded(_state.Fighters.First(f => f.Id == _state.Queue[0]));

    public Fighter Hero => _state.Fighters[0];
    public IEnumerable<Fighter> Members => _state.Fighters.Where(f => !f.IsFoe);
    public IEnumerable<Fighter> Foes => _state.Fighters.Where(f => f.IsFoe);
    /// <summary>The foes still fighting, in the order players number them.</summary>
    public IReadOnlyList<Fighter> Enemies => [.. Foes.Where(m => m.Stands)];
    public bool HasBoss => Foes.Any(m => m is { IsMonster: true, Monster.Boss: true });
    /// <summary>Only people on the other side: one can yield to them.</summary>
    public bool AgainstPeople => Foes.All(f => !f.IsMonster);

    /// <summary>Those of the same side in play, the fighter included; those against them who still fight.</summary>
    internal IEnumerable<Fighter> SideOf(Fighter fighter) => _state.Fighters.Where(f => f.IsFoe == fighter.IsFoe && !f.Reserve);
    internal IReadOnlyList<Fighter> OpponentsOf(Fighter fighter) => [.. _state.Fighters.Where(f => f.IsFoe != fighter.IsFoe && f.Stands)];

    /// <summary>The sheet of a member or of a person who is a foe.</summary>
    public HitloawCharacter CharacterOf(Fighter fighter) => fighter.Character ?? _members.First(m => m.Id == fighter.Member).Character;
    public CharacterStats StatsOf(Fighter member) => CharacterOf(member).Stats;

    private static bool FightsFromTheBack(CharacterStats stats) => stats.Sheet.Weapon is { Ranged: true } or { Reach: true } or { Weapon: "staff" };

    /// <summary>"Ronce marcheuse", or "Ronce marcheuse 2" when there are several; the NPC's name when it is one.</summary>
    private static LocalizedText Named(FoeGroup group, IReadOnlyList<FoeGroup> foes, int index)
    {
        if (group.Npc is { } npc)
            return LocalizedText.Invariant(npc);
        var same = foes.SelectMany(g => Enumerable.Repeat(g, g.Count)).Select((g, i) => (g, i)).Where(x => x.g.Npc is null && x.g.Foe.Name.French == group.Foe.Name.French).ToList();
        return same.Count == 1 ? group.Foe.Name : LocalizedText.Create(l => $"{group.Foe.Name[l]} {same.FindIndex(x => x.i == index) + 1}");
    }

    private void Say(LocalizedText text, LocalizedText? highlight = null) => Log.Add(new EncounterLine(text, highlight));

    // ───── Rounds and turns ─────

    private int SwiftnessOf(Fighter fighter) => fighter.IsMonster ? fighter.Monster.CheckBonus : StatsOf(fighter).Swiftness;

    private void RollInitiative(Surprised? surprise)
    {
        if (Formation)
            RollOrder();
        if (surprise is { } side)
        {
            _state.PartyFirst = side == Surprised.Foes;
            Say(side == Surprised.Foes ? AgainstPeople ? new("Les adversaires sont surpris : ils perdent leur premier tour.", "The opponents are surprised: they lose their first turn.")
                : new("Les monstres sont surpris : ils perdent leur premier tour.", "The monsters are surprised: they lose their first turn.")
                : new("Le groupe est surpris : il perd son premier tour.", "The party is surprised: it loses its first turn."));
            return;
        }
        if (Formation)
            return;
        var party = CheckRoll.Roll(_random, Members.Max(SwiftnessOf));
        var monsters = CheckRoll.Roll(_random, Foes.Max(SwiftnessOf));
        _state.PartyFirst = party.Total >= monsters.Total;
        Say(LocalizedText.Create(l => l.Pick(
            $"Initiative : groupe {party}, {(AgainstPeople ? "adversaires" : "monstres")} {monsters}. {(_state.PartyFirst ? "Le groupe" : "L'ennemi")} agit en premier.",
            $"Initiative: party {party}, {(AgainstPeople ? "opponents" : "monsters")} {monsters}. {(_state.PartyFirst ? "The party" : "The enemy")} acts first.")));
    }

    private void BeginRound(Surprised? surprise = null)
    {
        _state.Round++;
        _state.Queue.Clear();
        var party = surprise == Surprised.Character ? [] : Members.Where(m => m is { Gone: false, Reserve: false }).Select(m => m.Id);
        var monsters = surprise == Surprised.Foes ? [] : Foes.Where(m => m is { Gone: false, Reserve: false }).Select(m => m.Id);
        if (Formation)
            _state.Queue.AddRange(InOrder(_state.Fighters.Where(f => party.Concat(monsters).Contains(f.Id))).Select(f => f.Id));
        else
            _state.Queue.AddRange(_state.PartyFirst ? [.. party, .. monsters] : [.. monsters, .. party]);
        _state.Started = false;
    }

    /// <summary>Plays everyone who needs no decision of the player.</summary>
    private void Advance()
    {
        while (!IsOver)
        {
            if (_state.Queue.Count == 0)
            {
                ResolveChants();
                if (!IsOver)
                    BeginRound();
                continue;
            }
            var fighter = _state.Fighters.First(f => f.Id == _state.Queue[0]);
            if (fighter.Gone || fighter.Reserve)
            {
                _state.Queue.RemoveAt(0);
                _state.Started = false;
                continue;
            }
            if (!_state.Started)
            {
                _state.Started = true;
                fighter.Defending = false;
                StartTurn(fighter);
            }
            if (fighter.Down || fighter.Helpless)
            {
                if (fighter.Helpless)
                    Say(LocalizedText.Create(l => $"{fighter.Name[l]} {(fighter.Petrified > 0 ? l.Pick("est de pierre", "is stone") : fighter.Asleep ? l.Pick("dort", "is asleep") : l.Pick("ne peut pas bouger", "cannot move"))}."));
                EndTurn(fighter);
                continue;
            }
            if (fighter.Webbed)
            {
                fighter.Webbed = false;
                Say(LocalizedText.Create(l => l.Pick($"{fighter.Name[l]} se dégage des fils et perd son action.", $"{fighter.Name[l]} breaks out of the threads and loses their action.")));
                EndTurn(fighter);
                continue;
            }
            if (Commanded(fighter))
                return;
            // Its circle or chant was put off: it holds it instead of acting.
            if (fighter.Chant is not null && (fighter.IsFoe || fighter.IsMonster))
            {
                EndTurn(fighter);
                continue;
            }
            if (fighter.IsMonster)
                PlayMonster(fighter);
            else
                Tactics.Play(this, fighter, TacticsOf(fighter));
            if (!IsOver)
                EndTurn(fighter);
        }
    }

    /// <summary>Slow World's nausea and Overdrive's second turn.</summary>
    private void StartTurn(Fighter fighter)
    {
        (fighter.Moved, fighter.SecondMove) = (false, !fighter.IsMonster && StatsOf(fighter).MovesTwice);
        (fighter.Spells, fighter.Double) = (0, DoubleChant.None);
        if (fighter.Nausea > 0)
            fighter.Nausea--;
        if (fighter.Overdrive > 0)
            fighter.Overdrive--;
        (fighter.Spare, fighter.Quickened) = fighter.Overdrive > 0 ? (1, true) : (0, false);
    }

    /// <summary>End of a turn: poison, and the VIT check of someone down (RULES.md, 6.4 and 6.5).</summary>
    private void EndTurn(Fighter fighter)
    {
        // Mana Flow: MP at the end of each of the hero's turns.
        if (fighter is { IsFoe: false, IsMonster: false, Stands: true } && CharacterOf(fighter) is var self && Isekai.FlowEachTurn(self.Sheet) is > 0 and var flow)
            self.Sheet = self.Sheet with { MissingMagicPoints = Math.Max(0, self.Sheet.MissingMagicPoints - flow) };
        if (fighter.Poison > 0 && fighter.Stands)
        {
            int amount = 2 * fighter.Poison;
            Say(LocalizedText.Create(l => l.Pick($"Le poison ronge {fighter.Name[l]} : {amount} PV.", $"Poison eats at {fighter.Name[l]}: {amount} HP.")));
            var poisoner = _state.Fighters.FirstOrDefault(f => f.Id == fighter.PoisonedBy && !f.IsFoe);
            // Write the deed before the blow that may end the fight.
            if (poisoner is not null && fighter.IsMonster && amount >= fighter.HitPoints)
                poisoner.Deeds.Add(Deeds.PoisonKill);
            LoseHitPoints(fighter, amount, poisoner);
        }
        else if (fighter.Down && fighter.Successes < 2)
        {
            FallCheck(fighter);
        }
        if (fighter.Petrified > 0)
            fighter.Petrified--;
        else if (fighter.Paralyzed && fighter.Stands)
        {
            var roll = fighter.IsMonster ? CheckRoll.Roll(_random, fighter.Monster.CheckBonus, fighter.Monster.Boss ? RollBias.Favorable : RollBias.Normal)
                : CheckRoll.Roll(_random, StatsOf(fighter)[Stat.Vit], Hardened(fighter) ? RollBias.Favorable : RollBias.Normal);
            fighter.Paralyzed = !roll.Succeeds(13);
            Say(LocalizedText.Create(l => l.Pick($"{fighter.Name[l]}, Paralysé : Vitalité {roll} contre 13, {(fighter.Paralyzed ? "toujours figé" : "se libère")}.", $"{fighter.Name[l]}, Paralyzed: Vitality {roll} against 13, {(fighter.Paralyzed ? "still frozen" : "breaks free")}.")));
        }
        if (_state.Queue.Count > 0 && _state.Queue[0] == fighter.Id)
            _state.Queue.RemoveAt(0);
        _state.Started = false;
        CheckOver();
    }

    private void FallCheck(Fighter fighter)
    {
        var roll = CheckRoll.Roll(_random, StatsOf(fighter)[Stat.Vit]);
        bool success = roll.Succeeds(13);
        if (success)
            fighter.Successes++;
        else
            fighter.Failures++;
        var outcome = fighter.Successes >= 2 ? new LocalizedText("stabilisé", "stable") : fighter.Failures >= 3 ? new("mort", "dead")
            : LocalizedText.Create(l => l.Pick($"{fighter.Successes} réussite(s), {fighter.Failures} échec(s)", $"{fighter.Successes} success(es), {fighter.Failures} failure(s)"));
        fighter.Dead = fighter.Failures >= 3;
        Say(LocalizedText.Create(l => l.Pick($"{fighter.Name[l]}, à terre : Vitalité {roll} contre 13 — {outcome[l]}.", $"{fighter.Name[l]}, down: Vitality {roll} against 13 — {outcome[l]}.")),
            fighter.Dead ? LocalizedText.Create(l => l.Pick($"{fighter.Name[l]} meurt de ses blessures", $"{fighter.Name[l]} dies of their wounds")) : null);
    }

    private void CheckOver()
    {
        if (IsOver)
            return;
        if (Formation)
            CallReserve();
        if (!Foes.Any(m => m.Stands))
            Finish(FightOutcome.Victory);
        else if (!Members.Any(m => m.Stands))
            Finish(FightOutcome.Defeat);
    }

    // ───── Attacks and damage ─────

    /// <summary>Whether a fighter is in the front row, an empty front row being filled by the back row.</summary>
    public bool InFront(Fighter fighter) => !fighter.Back || !SideOf(fighter).Any(f => f.Stands && !f.Back);

    /// <summary>Why a weapon cannot strike this opponent, who stands behind others; null when it can. Monsters keep no rows.</summary>
    public LocalizedText? CannotReach(Fighter attacker, Fighter target) => CannotAttack(attacker) ?? (InFront(target) || StatsOf(attacker).Sheet.Weapon is { Ranged: true } ? null
        : LocalizedText.Create(l => l.Pick($"{target.Name[l]} est à l'arrière : seuls un arc ou la magie l'atteignent tant que d'autres le couvrent.", $"{target.Name[l]} is in the back row: only a bow or magic reaches them while others cover them.")));

    /// <summary>Why a member's weapon cannot strike from where they are; null when it can.</summary>
    public LocalizedText? CannotAttack(Fighter member) => InFront(member) || StatsOf(member).Sheet.Weapon is { Ranged: true } or { Reach: true } ? null
        : new("Depuis l'arrière, seuls une lance, un arc ou la magie atteignent l'ennemi : passez à l'avant (« avant »).",
            "From the back row, only a spear, a bow or magic reaches the enemy: move to the front row (\"front\").");

    private RollBias BiasOf(Fighter attacker, Fighter target)
    {
        var bias = CheckRoll.Bias(!attacker.IsMonster && (StatsOf(attacker).Despairs || attacker.Nausea == 1) ? RollBias.Unfavorable : RollBias.Normal,
            attacker is { IsFoe: false, IsMonster: false } && StatsOf(attacker).Has("last-stand") && attacker.HitPoints * 4 < attacker.MaxHitPoints ? RollBias.Favorable : RollBias.Normal,
            target.Helpless ? RollBias.Favorable : RollBias.Normal, attacker.Helped ? RollBias.Favorable : RollBias.Normal,
            target is { IsMonster: true, Monster.Flies: true } && !attacker.IsMonster && StatsOf(attacker).Sheet.Weapon is not { Ranged: true } ? RollBias.Unfavorable : RollBias.Normal);
        attacker.Helped = false;
        return bias;
    }

    private int RankOf(Fighter fighter) => fighter.IsMonster ? fighter.Monster.Rank : StatsOf(fighter).CombatRank;

    /// <summary>Each hit of a bonus weapon of level 5 or 6: HP back (and MP at 6), the target's chant broken.</summary>
    private void Mend(Fighter attacker, CharacterStats stats, int mighty, Fighter target)
    {
        attacker.HitPoints = Math.Min(attacker.MaxHitPoints, attacker.HitPoints + stats.Rank);
        if (mighty >= 6)
        {
            var character = CharacterOf(attacker);
            character.Sheet = character.Sheet with { MissingMagicPoints = Math.Max(0, character.Sheet.MissingMagicPoints - stats.Rank) };
        }
        if (target.Chant is not null)
        {
            target.Chant = null;
            Say(LocalizedText.Create(l => l.Pick($"Le coup brise le chant de {target.Name[l]}.", $"The blow breaks {target.Name[l]}'s chant.")));
        }
    }

    private int AccuracyOf(Fighter fighter) => fighter.IsMonster ? fighter.Monster.Accuracy : StatsOf(fighter).Accuracy;
    private int DefenseOf(Fighter fighter) => fighter.IsMonster ? fighter.Monster.Defense : StatsOf(fighter).Defense + RampartOf(fighter);

    /// <summary>What a Bulwark standing over this one's side adds to Defense.</summary>
    private int RampartOf(Fighter fighter) => _state.Ramparts.Where(r => r.Foes == fighter.IsFoe && r.Until >= _state.Round).Select(r => r.Rank).DefaultIfEmpty(0).Max();

    /// <summary>What a Sacred Bulwark standing over this one's side leaves of a spell or a circle.</summary>
    private int Warded(Fighter fighter, int damage) =>
        Math.Max(1, damage - _state.Ramparts.Where(r => r.Sacred && r.Foes == fighter.IsFoe && r.Until >= _state.Round).Select(r => r.Rank).DefaultIfEmpty(0).Max());

    /// <summary>
    /// Interposition (RULES.md, 4.6): who really takes a blow that hits. Once a round, someone with the skill and more HP left takes
    /// it when it would leave an ally below half their HP.
    /// </summary>
    /// <param name="harm">What the blow would do to its target.</param>
    private Fighter Interposed(Fighter target, int harm)
    {
        if ((target.HitPoints - harm) * 2 >= target.MaxHitPoints || target.Petrified > 0)
            return target;
        var shield = SideOf(target).Where(f => f != target && f is { IsMonster: false, Stands: true, Helpless: false } && f.Interposed < _state.Round && f.HitPoints > target.HitPoints && StatsOf(f).Has("interposition"))
            .MaxBy(f => f.HitPoints);
        if (shield is null)
            return target;
        shield.Interposed = _state.Round;
        Say(LocalizedText.Create(l => l.Pick($"{shield.Name[l]} s'interpose et prend le coup destiné à {target.Name[l]}.", $"{shield.Name[l]} steps in and takes the blow meant for {target.Name[l]}.")),
            LocalizedText.Create(l => l.Pick($"{shield.Name[l]} prend un coup à la place de {target.Name[l]}", $"{shield.Name[l]} takes a blow in {target.Name[l]}'s place")));
        return shield;
    }

    /// <summary>Hardened (RULES.md, 4.6).</summary>
    private bool Hardened(Fighter fighter) => !fighter.IsMonster && StatsOf(fighter).Has("hardened");

    /// <summary>The Normal VIT check a Hardened person makes against a condition that allows none; true: they shake it off.</summary>
    private bool ShakesOff(Fighter target, LocalizedText condition)
    {
        if (!Hardened(target))
            return false;
        var roll = CheckRoll.Roll(_random, StatsOf(target)[Stat.Vit]);
        bool resists = roll.Succeeds(13);
        Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]}, endurci contre {condition[l]} : Vitalité {roll} contre 13, {(resists ? "résiste" : "cède")}.", $"{target.Name[l]}, hardened against {condition[l]}: Vitality {roll} against 13, {(resists ? "resists" : "gives in")}.")));
        return resists;
    }
    private static MonsterKind? KindOf(Fighter fighter) => fighter.IsMonster ? fighter.Monster.Species.Kind : null;
    private static int CriticalDice(Fighter target) => target is { IsMonster: true, Monster.Traits.CriticalTriples: true } ? 3 : 2;

    /// <summary>What a weapon really does to a monster: half to a soft body.</summary>
    private static int OnFlesh(Fighter target, int damage) => target is { IsMonster: true, Monster.Species.SoftBody: true } ? Math.Max(1, damage / 2) : damage;
    /// <summary>Ice finds a weakness to Water or Earth; no known monster is weak to Thunder.</summary>
    private static bool IsWeak(Fighter target, Element element) => target.IsMonster && target.Monster.Species.Weaknesses is var weak
        && (weak.Contains(element) || (element == Element.Ice && (weak.Contains(Element.Water) || weak.Contains(Element.Earth))));

    /// <summary>No known monster resists Thunder; only one that resists both Water and Earth resists Ice.</summary>
    private static bool Resists(Fighter target, Element element) => target.IsMonster && target.Monster.Species.Resistances is var resists && element switch
    {
        Element.Thunder => false,
        Element.Ice => resists.Contains(Element.Ice) || (resists.Contains(Element.Water) && resists.Contains(Element.Earth)),
        _ => resists.Contains(element),
    };

    public int EvasionOf(Fighter fighter) => (fighter.IsMonster ? fighter.Monster.Evasion : StatsOf(fighter).Evasion) + (fighter.Defending ? 3 : 0) + (fighter.Quickened ? 4 : 0);

    /// <summary>Kinship: in a labyrinth, monsters strike the others first.</summary>
    private List<Fighter> KinLast(List<Fighter> targets) => _state.Labyrinth && targets.Where(t => t.IsMonster || !StatsOf(t).Has("kinship")).ToList() is { Count: > 0 } others && others.Count < targets.Count ? others : targets;

    /// <summary>A member's action with their weapon: one blow, or one of each hand with Double Grip.</summary>
    /// <param name="skill">Power Strike, Slash (half as many dice again), Savage Strike (twice as many) or Royal Strike (three times): a single blow.</param>
    internal void Strike(Fighter attacker, Fighter target, SkillDefinition? skill = null)
    {
        var stats = StatsOf(attacker);
        if (skill is not null)
            Pay(attacker, skill);
        if (!CrossesWalls(attacker, stats))
            return;
        if (skill is null && stats.OffHandWeapon(attacker.IsFoe ? null : Members.Where(m => !m.Dead).Select(m => CharacterOf(m).Sheet)) is { } second)
        {
            Blow(attacker, target, stats, null, -2);
            if (!target.Stands && OpponentsOf(attacker).FirstOrDefault(o => CannotReach(attacker, o) is null) is { } next)
                target = next;
            if (!IsOver)
                Blow(attacker, target, second, null, -2);
            return;
        }
        Blow(attacker, target, stats, skill, skill?.Id == "slash" ? 1 : 0);
    }

    /// <summary>MP of the attack an elemental card gives.</summary>
    public const int ElementCost = 2;

    /// <summary>An attack of the element of the weapon's card: + Rank to damage, twice that with a Kobold card, and the target's weakness.</summary>
    internal void StrikeWithElement(Fighter attacker, Fighter target)
    {
        var stats = StatsOf(attacker);
        var character = CharacterOf(attacker);
        character.Sheet = character.Sheet with { MissingMagicPoints = character.Sheet.MissingMagicPoints + ElementCost };
        if (!CrossesWalls(attacker, stats))
            return;
        Blow(attacker, target, stats, null, 0, stats.WeaponElement);
    }

    /// <summary>The Walls of the other side burn whoever attacks it in melee; false when the attacker falls there.</summary>
    private bool CrossesWalls(Fighter attacker, CharacterStats? stats)
    {
        if (stats?.Sheet.Weapon is { Ranged: true })
            return true;
        foreach (var wall in _state.Walls.ToList())
        {
            var caster = _state.Fighters.First(f => f.Id == wall.Caster);
            if (caster.IsFoe == attacker.IsFoe)
                continue;
            Burn(caster, attacker, _random.Roll(wall.Rank, 6), wall.Element);
            if (!attacker.Stands || IsOver)
                return false;
        }
        return true;
    }

    private void Blow(Fighter attacker, Fighter target, CharacterStats stats, SkillDefinition? skill, int accuracy, (Element Element, int Power)? imbued = null)
    {
        var weapon = stats.Sheet.Weapon;
        attacker.Deeds.Add(Deeds.Fight);
        if (weapon is { Weapon: "sword" })
            attacker.Deeds.Add(Deeds.SwordFight);
        var roll = CheckRoll.Roll(_random, stats.Accuracy + accuracy, BiasOf(attacker, target));
        // Pent-up Strike: the days of abstinence are spent, hit or miss.
        int pentUp = 0;
        if (skill?.Id == "pent-up-strike" && CharacterOf(attacker) is var self)
        {
            pentUp = self.Sheet.Abstinence * stats.Rank;
            self.Sheet = self.Sheet with { Abstinence = 0, PleasureDay = null };
        }
        // A bonus weapon of level 5 or 6 counts every Evasion at Rank 1 and ignores Defense.
        int mighty = Isekai.MightyWeapon(stats.Sheet);
        int evasion = EvasionOf(target) - (mighty > 0 ? RankOf(target) - 1 : 0);
        bool stone = target.Petrified > 0, critical = stone || roll.Natural >= stats.CriticalFrom, hit = critical || (roll.Natural > 2 && roll.Total >= evasion);
        var how = LocalizedText.Create(l => skill?.Name[l] ?? weapon?.Name[l] ?? l.Pick("à mains nues", "bare hands"));
        if (!hit)
        {
            attacker.Streak = 0;
            Say(LocalizedText.Create(l => l.Pick($"{attacker.Name[l]} → {target.Name[l]} ({how[l]}) : {roll} contre {evasion}, manqué.", $"{attacker.Name[l]} → {target.Name[l]} ({how[l]}): {roll} against {evasion}, miss.")));
            return;
        }
        int dice = stats.WeaponDice(skill?.Id switch { null or "pent-up-strike" => 0, "savage-strike" => 2, "royal-strike" => 4, _ => 1 } + (attacker.Overdrive > 0 ? 1 : 0), KindOf(target));
        if (mighty > 0)
            dice *= mighty == 5 ? 5 : 9;
        if (critical)
            dice *= CriticalDice(target);
        int rolled = _random.Roll(dice, stats.WeaponDie);
        target = Interposed(target, OnFlesh(target, Math.Max(1, rolled + stats.DamageBonus - (mighty > 0 ? 0 : DefenseOf(target)))));
        int defense = mighty > 0 ? 0 : DefenseOf(target);
        if (mighty > 0)
            Mend(attacker, stats, mighty, target);
        CountHit(attacker, target);
        int bonus = stats.DamageBonus + StreakBonus(attacker, target, stats.Power("needle-bee", weapon: true), stats.Rank) + (imbued?.Power ?? 0) * stats.Rank + pentUp;
        int damage = OnFlesh(target, Math.Max(1, rolled + bonus - defense));
        LocalizedText nature = target is { IsMonster: true, Monster.Species.SoftBody: true } ? new(" (corps mou)", " (soft body)") : LocalizedText.Empty;
        if (imbued is { } charge)
        {
            bool weak = IsWeak(target, charge.Element), resists = Resists(target, charge.Element);
            damage = Math.Max(1, weak ? damage * 3 / 2 : resists ? damage / 2 : damage);
            var body = nature;
            nature = LocalizedText.Create(l => $"{body[l]} ({Terms.Name(charge.Element)[l]}{(weak ? l.Pick(", faiblesse", ", weakness") : resists ? l.Pick(", résistance", ", resistance") : "")})");
        }
        Say(LocalizedText.Create(l => l.Pick(
            $"{attacker.Name[l]} → {target.Name[l]} ({how[l]}) : {roll} contre {evasion}, {(critical ? "coup critique" : "touché")} : {dice}d{stats.WeaponDie} ({rolled}) + {bonus} − {defense}{nature[l]} = {damage} dégâts.",
            $"{attacker.Name[l]} → {target.Name[l]} ({how[l]}): {roll} against {evasion}, {(critical ? "critical hit" : "hit")}: {dice}d{stats.WeaponDie} ({rolled}) + {bonus} − {defense}{nature[l]} = {damage} damage.")),
            critical ? LocalizedText.Create(l => l.Pick($"{attacker.Name[l]} porte un coup critique à {target.Name[l]}", $"{attacker.Name[l]} lands a critical hit on {target.Name[l]}")) : null);
        damage = Endured(target, damage, attacker, imbued?.Element, blow: true);
        // Before the blow: the last monster's fall ends the fight, which writes the deeds down.
        if (target.IsMonster && damage >= target.HitPoints && weapon is null)
            attacker.Deeds.Add(Deeds.BarehandedKill);
        Drain(attacker, stats);
        Disturb(target, stats.Power("horned-rabbit", weapon: true));
        LoseHitPoints(target, damage, attacker);
        if (target.Stands && !IsOver)
            Afflict(attacker, target, stats);
    }

    /// <summary>Bee card: +1 per hit in a row on the same target, up to the Rank; steps of 2 up to twice the Rank with a Kobold card.</summary>
    private static int StreakBonus(Fighter attacker, Fighter target, int power, int rank) => attacker.StreakOn == target.Id ? power * Math.Clamp(attacker.Streak - 1, 0, rank) : 0;

    /// <summary>One more hit in a row on this target.</summary>
    private static void CountHit(Fighter attacker, Fighter target) => (attacker.Streak, attacker.StreakOn) = (attacker.StreakOn == target.Id ? attacker.Streak + 1 : 1, target.Id);

    /// <summary>Pitcher Plant and Snaptrap cards: HP and MP a hit gives back.</summary>
    private void Drain(Fighter attacker, CharacterStats stats)
    {
        int hp = Math.Min(stats.Drained("pitcher-plant", 2), attacker.MaxHitPoints - attacker.HitPoints);
        int mp = Math.Min(stats.Drained("snaptrap", 1), stats.MaxMagicPoints - stats.MagicPoints);
        if (hp <= 0 && mp <= 0)
            return;
        attacker.HitPoints += Math.Max(0, hp);
        var character = CharacterOf(attacker);
        character.Sheet = character.Sheet with { MissingMagicPoints = Math.Max(0, character.Sheet.MissingMagicPoints - Math.Max(0, mp)) };
        Say(LocalizedText.Create(l => $"{attacker.Name[l]} {l.Pick("absorbe", "absorbs")} {string.Join(", ", new[] { hp > 0 ? $"{hp} {l.Pick("PV", "HP")}" : null, mp > 0 ? $"{mp} {l.Pick("PM", "MP")}" : null }.OfType<string>())}."));
    }

    /// <summary>Rabbit card: puts a circle off by a round, or ends it with a Kobold card.</summary>
    private void Disturb(Fighter target, int power)
    {
        if (power == 0 || target.Chant is not { } chant || (power == 1 && chant.Delayed))
            return;
        target.Chant = power == 2 ? null : chant with { Delay = 1, Delayed = true };
        Say(LocalizedText.Create(l => power == 2 ? l.Pick($"Le {Magic(l)} de {target.Name[l]} est interrompu.", $"{target.Name[l]}'s {Magic(l)} is interrupted.")
            : l.Pick($"Le {Magic(l)} de {target.Name[l]} est retardé d'un round.", $"{target.Name[l]}'s {Magic(l)} is delayed by a round.")));
        string Magic(Language l) => target.IsMonster ? l.Pick("cercle", "circle") : l.Pick("chant", "chant");
    }

    /// <summary>Ant, Sheep, Shrub and Coral cards: a condition on 10 of a d10, on 9 with a Kobold card.</summary>
    private void Afflict(Fighter attacker, Fighter target, CharacterStats stats)
    {
        foreach (var (card, name) in new (string, LocalizedText)[] { ("venom-ant", new("Empoisonné", "Poisoned")), ("cave-ram", new("Endormi", "Asleep")), ("creeping-shrub", new("Paralysé", "Paralyzed")), ("hopping-coral", new("Pétrifié", "Petrified")) })
        {
            int power = stats.Power(card, weapon: true);
            // An armor card fused with a Kobold's makes a person immune; Baneful Hand widens the die by two.
            if (!target.Stands || power == 0 || (!target.IsMonster && StatsOf(target).Power(card, weapon: false) == 2)
                || _random.NextInt(1, 10) <= 10 - power - (stats.Has("baneful-hand") ? 2 : 0) - (target.Jinxed ? 2 : 0) || ShakesOff(target, name))
                continue;
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est {name[l]} !", $"{target.Name[l]} is {name[l]}!")));
            if (card != "venom-ant")
                target.Chant = null;
            switch (card)
            {
                case "venom-ant":
                    target.Poison = Math.Max(target.Poison, stats.Rank);
                    if (!attacker.IsFoe)
                        target.PoisonedBy = attacker.Id;
                    break;
                case "cave-ram":
                    target.Asleep = true;
                    break;
                case "creeping-shrub":
                    target.Paralyzed = true;
                    break;
                default:
                    if (!target.IsMonster)
                    {
                        // Out of play, but alive: an elixir or Purification brings them back.
                        (target.Down, target.Stone, target.Successes, target.FelledBy) = (true, true, 2, attacker.Id);
                        CheckOver();
                    }
                    else if (target.Monster.Boss)
                        target.Petrified = 3;
                    else
                        LoseHitPoints(target, target.HitPoints, attacker);
                    break;
            }
        }
    }

    /// <summary>
    /// One swing at two monsters (RULES.md, 4.5), with a hammer or a club: −4 Accuracy, one roll against the Evasion of both, damage halved.
    /// </summary>
    internal void Sweep(Fighter attacker, Fighter first, Fighter second)
    {
        var stats = StatsOf(attacker);
        attacker.Deeds.Add(Deeds.Fight);
        if (!CrossesWalls(attacker, stats))
            return;
        var roll = CheckRoll.Roll(_random, stats.Accuracy - 4, CheckRoll.Bias(BiasOf(attacker, first), first.Asleep && !second.Asleep ? RollBias.Unfavorable : RollBias.Normal));
        bool critical = roll.Natural >= stats.CriticalFrom;
        var hit = new[] { first, second }.Where(t => critical || (roll.Natural > 2 && roll.Total >= EvasionOf(t))).ToList();
        Say(LocalizedText.Create(l => l.Pick($"{attacker.Name[l]} balaie {first.Name[l]} et {second.Name[l]} : {roll} contre {EvasionOf(first)} et {EvasionOf(second)}, ", $"{attacker.Name[l]} sweeps {first.Name[l]} and {second.Name[l]}: {roll} against {EvasionOf(first)} and {EvasionOf(second)}, ")
            + (hit.Count == 2 ? l.Pick("les deux touchés", "both hit") : hit.Count == 0 ? l.Pick("manqué", "miss") : l.Pick($"{hit[0].Name[l]} touché", $"{hit[0].Name[l]} hit")) + (critical ? l.Pick(" (coup critique).", " (critical hit).") : ".")));
        if (hit.Count == 2)
            attacker.Deeds.Add(Deeds.DoubleHit);
        foreach (var target in hit)
        {
            int dice = stats.WeaponDice(attacker.Overdrive > 0 ? 1 : 0, KindOf(target));
            if (critical)
                dice *= CriticalDice(target);
            int damage = OnFlesh(target, Math.Max(1, (_random.Roll(dice, stats.WeaponDie) + stats.DamageBonus - DefenseOf(target)) / 2));
            Say(LocalizedText.Create(l => $"{target.Name[l]} : {damage} {l.Pick("dégâts", "damage")}."));
            LoseHitPoints(target, target.IsMonster ? damage : Endured(target, damage, attacker, blow: true), attacker);
        }
    }

    /// <summary>
    /// What an attack or a circle really takes from a member: cards of the armor, Dragon Hide, then Plating, which it uses up. A
    /// blow that would bring them down breaks their sacrifice charm instead.
    /// </summary>
    /// <param name="blow">An ordinary attack, not magic.</param>
    private int Endured(Fighter target, int damage, Fighter source, Element? element = null, bool blow = false)
    {
        if (!blow && Warded(target, damage) is var warded && warded != damage)
        {
            damage = warded;
            Say(LocalizedText.Create(l => l.Pick($"Le rempart sacré en retient une part : {warded}.", $"The sacred bulwark holds back a part of it: {warded}.")));
        }
        // A monster has no cards nor skills of a person: only a coat halves the blow.
        if (target.IsMonster)
        {
            bool coated = target.Plated;
            target.Plated = false;
            return coated ? Math.Max(1, damage / 2) : damage;
        }
        var stats = StatsOf(target);
        int left = damage - (stats.Has("dragon-hide") ? stats.Rank : 0) - (element is { } e ? stats.Shelter(e) : 0)
            - (element is null ? StreakBonus(source, target, stats.Power("needle-bee", weapon: false), stats.Rank) : 0) - (blow ? stats.Cushion : 0);
        left = Math.Max(1, left);
        if (target.Plated)
        {
            target.Plated = false;
            left = Math.Max(1, left / 2);
        }
        if (left != damage)
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} n'en subit que {left}.", $"{target.Name[l]} only takes {left}.")));
        return left >= target.HitPoints && BreakCharm(target) ? 0 : left;
    }

    /// <summary>The sacrifice charm breaks in its wearer's place; false when they have none.</summary>
    private bool BreakCharm(Fighter target)
    {
        var character = CharacterOf(target);
        if (character.Stats.SacrificeCharm is not { } charm)
            return false;
        character.Sheet = character.Sheet.Remove(charm.Id, 1);
        Say(LocalizedText.Create(l => l.Pick($"{charm.Name[l]} : le bijou se brise à la place de {target.Name[l]}, qui n'a rien.", $"{charm.Name[l]}: it breaks in place of {target.Name[l]}, who is unharmed.")),
            LocalizedText.Create(l => l.Pick($"L'amulette de {target.Name[l]} se brise à sa place", $"{target.Name[l]}'s charm breaks in their place")));
        return true;
    }

    /// <summary>Takes HP away: a monster at 0 turns into smoke, a member is down. Being hurt wakes, and may break a chant.</summary>
    private void LoseHitPoints(Fighter target, int amount, Fighter? source = null)
    {
        if (amount <= 0)
            return;
        target.HitPoints = Math.Max(0, target.HitPoints - amount);
        target.Asleep = false;
        if (target is { HitPoints: 0, IsFoe: false, IsMonster: false, Refused: false } && StatsOf(target).Has("refusal"))
        {
            (target.HitPoints, target.Refused) = (1, true);
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} refuse de tomber : 1 PV.", $"{target.Name[l]} refuses to fall: 1 HP.")));
        }
        if (target.HitPoints > 0)
        {
            if (target.Chant is not null && source is not null)
                KeepChanting(target, source);
            return;
        }
        target.Chant = null;
        if (target.IsMonster)
        {
            target.Dead = true;
            if (source is { IsFoe: false })
            {
                source.Deeds.AddRange(KillDeeds(target.Monster.Species.Kind));
                source.Deeds.Add(KillPrefix + target.Monster.Species.Id);
                source.Charges += target.Monster.Charges;
                if (target.Monster.Guardian && Members.Count() == 1)
                    source.Deeds.Add(Deeds.GuardianAlone);
            }
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} se change en fumée.", $"{target.Name[l]} turns into smoke.")),
                LocalizedText.Create(l => l.Pick($"{(source is null ? "" : $"{source.Name[l]} abat ")}{target.Name[l]}{(source is null ? " tombe" : "")} : le monstre se change en fumée", $"{(source is null ? "" : $"{source.Name[l]} brings down ")}{target.Name[l]}{(source is null ? " falls" : "")}: the monster turns into smoke")));
        }
        else
        {
            (target.Down, target.FelledBy) = (true, source?.Id);
            (target.Successes, target.Failures) = (0, 0);
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est à terre !", $"{target.Name[l]} is down!")),
                LocalizedText.Create(l => l.Pick($"{target.Name[l]} s'effondre, à terre", $"{target.Name[l]} collapses, down")));
        }
        CheckOver();
    }

    /// <summary>A kill counted by species in the fighter's deeds, moved to <see cref="CharacterSheet.Kills"/> when the fight ends.</summary>
    internal const string KillPrefix = "kill:";

    /// <summary>What killing a monster of this kind counts for.</summary>
    private IEnumerable<string> KillDeeds(MonsterKind kind)
    {
        if (_state.Labyrinth)
            yield return Deeds.LabyrinthKill;
        if (Members.Count() == 1)
            yield return Deeds.LoneKill;
        if (kind is MonsterKind.Plant or MonsterKind.Insect)
            yield return Deeds.ForestKill;
        if (kind == MonsterKind.Aquatic)
            yield return Deeds.AquaticKill;
    }

    /// <summary>The SPI check that holds a chant or a circle.</summary>
    private CheckRoll Concentrate(Fighter caster) => caster.IsMonster
        ? CheckRoll.Roll(_random, caster.Monster.CheckBonus, caster.Monster.Boss ? RollBias.Favorable : RollBias.Normal)
        : CheckRoll.Roll(_random, StatsOf(caster)[Stat.Spi] + Math.Max(StatsOf(caster).Aptitude("magic"), StatsOf(caster).Aptitude("care")), StatsOf(caster).Despairs ? RollBias.Unfavorable : RollBias.Normal);

    private void KeepChanting(Fighter caster, Fighter source)
    {
        int difficulty = 12 + (source.IsMonster ? source.Monster.Rank : StatsOf(source).Rank);
        var roll = Concentrate(caster);
        bool kept = roll.Succeeds(difficulty);
        if (!kept)
            caster.Chant = null;
        Say(LocalizedText.Create(l => l.Pick(
            $"{caster.Name[l]}, blessé pendant {(caster.IsMonster ? "son cercle" : "son chant")} : {roll} contre {difficulty}, {(kept ? "tient bon" : "le sort est perdu")}.",
            $"{caster.Name[l]}, hurt during their {(caster.IsMonster ? "circle" : "chant")}: {roll} against {difficulty}, {(kept ? "holds on" : "the spell is lost")}.")));
    }

    // ───── Spells ─────

    /// <summary>What a spell costs: one and a half times as much, rounded up, when it is Greater.</summary>
    internal static int SpellCost(SkillDefinition skill, int rank, bool greater) => greater ? (skill.CostAt(rank) * 3 + 1) / 2 : skill.CostAt(rank);

    private void Pay(Fighter member, SkillDefinition skill)
    {
        var character = CharacterOf(member);
        character.Sheet = character.Sheet with { MissingMagicPoints = character.Sheet.MissingMagicPoints + skill.CostAt(character.Stats.Rank) };
    }

    /// <summary>A spell joins those already declared this turn, or takes the place of what was left of an earlier one.</summary>
    private static void Begin(Fighter caster, Chant chant)
    {
        if (caster.Spells++ > 0 && caster.Chant is not null)
            caster.Also = [.. caster.Also, chant];
        else
            (caster.Chant, caster.Also) = (chant, []);
    }

    /// <summary>Declares a spell: paid now, effective at the end of the round.</summary>
    internal void Declare(Fighter caster, ChantKind kind, Fighter? target, Element? element, SkillDefinition skill, bool greater = false, bool raw = false)
    {
        var character = CharacterOf(caster);
        character.Sheet = character.Sheet with { MissingMagicPoints = character.Sheet.MissingMagicPoints + SpellCost(skill, character.Stats.Rank, greater) };
        Begin(caster, new Chant(kind, target?.Id, element, Greater: greater, Raw: raw));
        var said = greater ? LocalizedText.Create(l => $"{skill.Name[l]} {l.Pick("supérieur", "(greater)")}") : skill.Name;
        if (ShortChant(caster, said, element, target))
            return;
        Say(LocalizedText.Create(l => l.Pick(
            $"{caster.Name[l]} commence à chanter : {said[l]}{(element is { } e ? $" ({Terms.Name(e)[l]})" : "")}{(target is null ? "" : $" → {target.Name[l]}")}.",
            $"{caster.Name[l]} begins to chant: {said[l]}{(element is { } f ? $" ({Terms.Name(f)[l]})" : "")}{(target is null ? "" : $" → {target.Name[l]}")}.")));
    }

    /// <summary>Resonance (RULES.md, 4.6): several spells of one side in the same round disturb each other.</summary>
    private void Resonate()
    {
        foreach (var side in _state.Fighters.Where(f => f.Chant is { Delay: 0 } && f.Stands && !f.Helpless).GroupBy(f => f.IsFoe).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList())
            foreach (var caster in side)
            {
                var roll = Concentrate(caster);
                bool kept = roll.Succeeds(13);
                if (!kept)
                    caster.Chant = null;
                Say(LocalizedText.Create(l => l.Pick($"Résonance — {caster.Name[l]} : {roll} contre 13, {(kept ? "tient bon" : "le sort est perdu")}.", $"Resonance — {caster.Name[l]}: {roll} against 13, {(kept ? "holds on" : "the spell is lost")}.")));
            }
    }

    private void ResolveChants()
    {
        _state.Walls.RemoveAll(w => w.Until <= _state.Round);
        Resonate();
        foreach (var caster in _state.Fighters.Where(f => f.Chant is not null).ToList())
        {
            // A spell resolved before this one may have broken it.
            if (caster.Chant is not { } chant)
                continue;
            if (chant.Delay > 0)
            {
                caster.Chant = chant with { Delay = chant.Delay - 1 };
                continue;
            }
            var also = caster.Also;
            caster.Chant = null;
            if (!caster.Stands || caster.Helpless || IsOver)
                continue;
            if (caster.IsMonster)
            {
                var victims = OpponentsOf(caster).ToList();
                int rank = caster.Monster.Rank;
                if (chant.Kind == ChantKind.Storm)
                {
                    int half = Math.Max(1, (_random.Roll(rank, 6) + rank) / 2);
                    // A Wall does not stop an area attack.
                    Say(LocalizedText.Create(l => l.Pick($"Le grand cercle de {caster.Name[l]} éclate sur {(caster.IsFoe ? "tout le groupe" : "tous les ennemis")} : {half} dégâts.", $"{caster.Name[l]}'s wide circle bursts over {(caster.IsFoe ? "the whole party" : "every enemy")}: {half} damage.")));
                    foreach (var struck in victims.TakeWhile(_ => !IsOver))
                        Hit(struck, half);
                    continue;
                }
                if (victims.FirstOrDefault(m => m.Id == chant.Target) is not { } victim)
                    continue;
                int damage = _random.Roll(rank, 6) + rank;
                Say(LocalizedText.Create(l => l.Pick($"Le cercle de {caster.Name[l]} éclate sur {victim.Name[l]} : {damage} dégâts.", $"{caster.Name[l]}'s circle bursts on {victim.Name[l]}: {damage} damage.")));
                Hit(victim, damage);
                continue;

                // A tamed monster's circle finds the weaknesses of its kind, as a spell does.
                void Hit(Fighter struck, int power)
                {
                    if (struck.IsMonster && chant.Element is { } element)
                        Burn(caster, struck, power, element);
                    else
                        LoseHitPoints(struck, Endured(struck, power, caster, chant.Element), caster);
                }
            }
            foreach (var spell in also.Prepend(chant))
                if (caster.Stands && !IsOver)
                    Unleash(caster, spell);
        }
        CheckOver();
    }

    /// <summary>Short Chant (isekai): the spell's name is enough, it takes effect on the caster's turn.</summary>
    internal bool ShortChant(Fighter caster, LocalizedText said, Element? element, Fighter? target)
    {
        if (caster.IsFoe || caster.Chant is not { } chant || CharacterOf(caster).Sheet.Level(Isekai.ShortChant) == 0)
            return false;
        bool silent = CharacterOf(caster).Sheet.Level(Isekai.SilentCasting) > 0;
        Say(LocalizedText.Create(l => l.Pick(
            $"{caster.Name[l]} {(silent ? "pense" : "nomme")} : {said[l]}{(element is { } e ? $" ({Terms.Name(e)[l]})" : "")}{(target is null ? "" : $" → {target.Name[l]}")}.",
            $"{caster.Name[l]} {(silent ? "thinks" : "names")}: {said[l]}{(element is { } f ? $" ({Terms.Name(f)[l]})" : "")}{(target is null ? "" : $" → {target.Name[l]}")}.")));
        caster.Chant = null;
        Unleash(caster, chant);
        CheckOver();
        return true;
    }

    /// <summary>The bonus spells of a hero from our world (RULES.md, 13.3).</summary>
    private void UnleashBonus(Fighter caster, Chant chant, CharacterStats stats)
    {
        int rank = stats.Rank;
        var enemies = OpponentsOf(caster).Where(e => e.Stands).ToList();
        switch (chant.Kind)
        {
            case ChantKind.Starfall:
            {
                int power = _random.Roll(3 * rank + 3, 6);
                // Fire and Earth: the more favorable of the two counts.
                foreach (var target in enemies.TakeWhile(_ => !IsOver))
                    Burn(caster, target, power, IsWeak(target, Element.Earth) && !IsWeak(target, Element.Fire) || Resists(target, Element.Fire) && !Resists(target, Element.Earth) ? Element.Earth : Element.Fire);
                break;
            }
            case ChantKind.StellarBurst:
            {
                int power = _random.Roll(5 * rank + 5, 6);
                Say(LocalizedText.Create(l => l.Pick($"Un éclat aveuglant part de {caster.Name[l]} : {power} dégâts sans élément à chaque ennemi.", $"A blinding flash bursts from {caster.Name[l]}: {power} damage without element to every enemy.")));
                foreach (var target in enemies.TakeWhile(_ => !IsOver))
                    LoseHitPoints(target, target.IsMonster ? Warded(target, power) : Endured(target, power, caster, null), caster);
                break;
            }
            case ChantKind.TotalRelease when (enemies.FirstOrDefault(e => e.Id == chant.Target) ?? enemies.FirstOrDefault()) is { } target:
            {
                int spent = chant.Spent, damage = 2 * spent;
                Say(LocalizedText.Create(l => l.Pick($"{caster.Name[l]} libère tout son mana sur {target.Name[l]} : {damage} dégâts.", $"{caster.Name[l]} releases all their mana on {target.Name[l]}: {damage} damage.")));
                LoseHitPoints(target, damage, caster);
                if (target.Stands && caster.Stands && !IsOver)
                {
                    // No way to stop: one for one until one of them falls.
                    int lost = Math.Min(target.HitPoints, caster.HitPoints);
                    Say(LocalizedText.Create(l => l.Pick($"Le lien ne se rompt pas : {caster.Name[l]} et {target.Name[l]} perdent {lost} PV chacun.", $"The link does not break: {caster.Name[l]} and {target.Name[l]} each lose {lost} HP.")));
                    bool casterFirst = caster.HitPoints <= target.HitPoints;
                    if (casterFirst)
                    {
                        LoseHitPoints(target, lost, caster);
                        if (!IsOver)
                            LoseHitPoints(caster, lost, target);
                    }
                    else
                    {
                        LoseHitPoints(caster, lost, target);
                        if (!IsOver)
                            LoseHitPoints(target, lost, caster);
                    }
                }
                break;
            }
            case ChantKind.LawOf99 when enemies.FirstOrDefault(e => e.Id == chant.Target) is { } target:
            {
                bool falls = !target.IsMonster && StatsOf(target).Sheet.Level == 99;
                Say(LocalizedText.Create(l => l.Pick($"La Loi des 99 frappe {target.Name[l]} : {(falls ? "elle s'accomplit" : "rien")}.", $"The Law of 99 strikes {target.Name[l]}: {(falls ? "it is fulfilled" : "nothing")}.")));
                if (falls)
                    LoseHitPoints(target, Endured(target, target.HitPoints, caster, null), caster);
                break;
            }
        }
    }

    /// <summary>A member's spell takes effect: at the end of the round, or at once with Short Chant.</summary>
    private void Unleash(Fighter caster, Chant chant)
    {
        var stats = StatsOf(caster);
        switch (chant.Kind)
        {
            case ChantKind.Starfall or ChantKind.StellarBurst or ChantKind.TotalRelease or ChantKind.LawOf99:
                caster.Deeds.Add(Deeds.Fight);
                UnleashBonus(caster, chant, stats);
                break;
            case ChantKind.Bolt or ChantKind.Storm:
            {
                caster.Deeds.Add(Deeds.Fight);
                int power = _random.Roll(SpellDice(stats.Rank, chant), 6) + stats[Stat.Int] + stats.StaffTier;
                var against = OpponentsOf(caster);
                // A Storm only works on monsters.
                IReadOnlyList<Fighter> targets = chant.Kind == ChantKind.Storm ? [.. against.Where(e => e.IsMonster)] : [.. against.Where(e => e.Id == chant.Target).Concat(against).Take(1)];
                foreach (var target in targets)
                {
                    int dealt = chant.Kind == ChantKind.Storm ? power / 2 : power;
                    if (chant.Raw)
                    {
                        Say(LocalizedText.Create(l => l.Pick($"Le sort brut de {caster.Name[l]} frappe {target.Name[l]} : {dealt} dégâts.", $"{caster.Name[l]}'s raw spell strikes {target.Name[l]}: {dealt} damage.")));
                        LoseHitPoints(target, target.IsMonster ? Warded(target, dealt) : Endured(target, dealt, caster, null), caster);
                    }
                    else
                        Burn(caster, target, dealt, chant.Element ?? Element.Fire);
                }
                break;
            }
            case ChantKind.Wall:
            {
                var element = chant.Element ?? Element.Fire;
                _state.Walls.Add(new StandingWall(caster.Id, element, SpellDice(stats.Rank, chant), _state.Round + 1));
                Say(LocalizedText.Create(l => l.Pick($"Un mur ({Terms.Name(element)[l]}) se dresse devant {(caster.IsFoe ? "l'ennemi" : "le groupe")}.", $"A wall ({Terms.Name(element)[l]}) rises before the {(caster.IsFoe ? "enemy" : "party")}.")));
                break;
            }
            case ChantKind.Heal or ChantKind.GroupHeal:
            {
                int power = _random.Roll(SpellDice(stats.Rank, chant), 6) + stats[Stat.Spi] + stats.StaffTier;
                var targets = SideOf(caster).Where(m => m is { Gone: false, Stone: false } && (chant.Kind == ChantKind.GroupHeal || m.Id == chant.Target));
                foreach (var target in targets.ToList())
                    Restore(target, chant.Kind == ChantKind.GroupHeal ? Math.Max(1, power / 2) : power);
                break;
            }
            case ChantKind.Purification when SideOf(caster).FirstOrDefault(m => !m.Gone && m.Id == chant.Target) is { } patient:
                Cleanse(patient);
                Say(LocalizedText.Create(l => l.Pick($"{patient.Name[l]} est purifié : plus aucune altération.", $"{patient.Name[l]} is purified: no condition left.")));
                break;
        }
    }

    private void Burn(Fighter caster, Fighter target, int power, Element element)
    {
        if (target is { IsMonster: true, Monster.Traits.DodgesSpells: true } && _random.NextInt(1, 10) >= 6)
        {
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} esquive le sort d'un bond.", $"{target.Name[l]} leaps out of the spell's way.")));
            return;
        }
        bool weak = IsWeak(target, element), resists = Resists(target, element);
        int damage = Math.Max(1, weak ? power * 3 / 2 : resists ? power / 2 : power);
        Say(LocalizedText.Create(l => l.Pick(
            $"Le sort de {caster.Name[l]} ({Terms.Name(element)[l]}) frappe {target.Name[l]} : {damage} dégâts{(weak ? " (faiblesse)" : resists ? " (résistance)" : "")}.",
            $"{caster.Name[l]}'s spell ({Terms.Name(element)[l]}) strikes {target.Name[l]}: {damage} damage{(weak ? " (weakness)" : resists ? " (resistance)" : "")}.")));
        // Thunder paralyzes on a 10.
        if (element == Element.Thunder && target.Stands && damage < target.HitPoints && _random.NextInt(1, 10) == 10 && !ShakesOff(target, new("Paralysé", "Paralyzed")))
        {
            (target.Paralyzed, target.Chant) = (true, null);
            Say(LocalizedText.Create(l => l.Pick($"La foudre fige {target.Name[l]} : Paralysé.", $"The thunder freezes {target.Name[l]}: Paralyzed.")));
        }
        LoseHitPoints(target, target.IsMonster ? Warded(target, damage) : Endured(target, damage, caster, element), caster);
    }

    /// <summary>Whether a Purification would do something for this one.</summary>
    internal static bool Afflicted(Fighter fighter) => fighter.Poison > 0 || fighter.Helpless || fighter.Webbed || fighter.Stone || fighter.Jinxed || fighter.Nausea > 0;

    /// <summary>Ends every condition; a person of stone gets back on their feet with the HP they had.</summary>
    private void Cleanse(Fighter fighter)
    {
        (fighter.Poison, fighter.PoisonedBy, fighter.Asleep, fighter.Paralyzed, fighter.Petrified) = (0, null, false, false, 0);
        (fighter.Webbed, fighter.Jinxed, fighter.Nausea) = (false, false, 0);
        if (fighter.Stone)
            Soften(fighter);
    }

    /// <summary>A person of stone is flesh again, on their feet.</summary>
    private void Soften(Fighter fighter)
    {
        fighter.Stone = false;
        Restore(fighter, 0);
    }

    /// <summary>Gives HP back; someone down stands up again.</summary>
    internal void Restore(Fighter member, int amount)
    {
        if (member.Stone)
        {
            Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} est de pierre : rien n'y fait.", $"{member.Name[l]} is stone: it does nothing.")));
            return;
        }
        int before = member.HitPoints;
        member.HitPoints = Math.Min(member.MaxHitPoints, member.HitPoints + amount);
        bool up = member.Down;
        (member.Down, member.Successes, member.Failures) = (false, 0, 0);
        // Their place may have been taken while they lay there.
        if (Formation && up)
            Place(member, member.Back);
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} récupère {member.HitPoints - before} PV{(up ? " et se relève" : "")}.", $"{member.Name[l]} recovers {member.HitPoints - before} HP{(up ? " and gets back up" : "")}.")));
    }

    // ───── Monsters ─────

    private void PlayMonster(Fighter monster)
    {
        var stats = monster.Monster;
        if (stats.Flees && monster.IsFoe && monster.HitPoints * 3 < monster.MaxHitPoints)
        {
            monster.Fled = true;
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} s'enfuit avec son butin.", $"{monster.Name[l]} runs away with its loot.")));
            return;
        }
        // Rolled only by those who have something to use.
        int roll10 = stats.Skill is not null || stats.Level >= MonsterStats.AreaFloor ? _random.NextInt(1, 10) : 10;
        var used = stats.Skill is { } own && roll10 <= stats.SkillOn ? own : stats.Level >= MonsterStats.AreaFloor && roll10 == 5 ? new MonsterSkill(MonsterSkillKind.Area) : null;
        if (!ActsFromBehind(monster, ref used))
            return;
        if (used is { } skill && OpponentsOf(monster).ToList() is { Count: > 0 } all)
        {
            if (skill.Kind == MonsterSkillKind.Area)
            {
                monster.Chant = new Chant(ChantKind.Storm, null, skill.Element);
                Say(LocalizedText.Create(l => l.Pick($"Un grand cercle de lumière {CircleColor(skill.Element)[l]} s'étend sous {monster.Name[l]} : il vise {(monster.IsFoe ? "tout le groupe" : "tous les ennemis")}.", $"A wide {CircleColor(skill.Element)[l]} circle of light spreads under {monster.Name[l]}: it is aimed at {(monster.IsFoe ? "the whole party" : "every enemy")}.")));
                return;
            }
            all = KinLast(all);
            var target = all[_random.NextInt(0, all.Count - 1)];
            switch (skill.Kind)
            {
                case MonsterSkillKind.Bolt:
                    monster.Chant = new Chant(ChantKind.Bolt, target.Id, skill.Element);
                    Say(LocalizedText.Create(l => l.Pick($"Un cercle de lumière {CircleColor(skill.Element)[l]} apparaît devant {monster.Name[l]}, tourné vers {target.Name[l]}.", $"A {CircleColor(skill.Element)[l]} circle of light appears before {monster.Name[l]}, turned toward {target.Name[l]}.")));
                    return;
                case MonsterSkillKind.Web:
                    target.Webbed = true;
                    Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} crache ses fils sur {target.Name[l]}, qui perd sa prochaine action.", $"{monster.Name[l]} spits its threads at {target.Name[l]}, who loses their next action.")));
                    return;
                case MonsterSkillKind.Shot:
                    MonsterAttack(monster, shot: true);
                    return;
                case MonsterSkillKind.PoisonStrike:
                    MonsterAttack(monster, poisons: true);
                    return;
                default:
                {
                    bool poison = skill.Kind == MonsterSkillKind.Poison;
                    int guarded = target.IsMonster ? 0 : StatsOf(target).Power(poison ? "venom-ant" : "cave-ram", weapon: false);
                    var roll = target.IsMonster ? CheckRoll.Roll(_random, target.Monster.CheckBonus, target.Monster.Boss ? RollBias.Favorable : RollBias.Normal) : CheckRoll.Roll(_random, StatsOf(target)[Stat.Vit], CheckRoll.Bias(StatsOf(target).Despairs ? RollBias.Unfavorable : RollBias.Normal, guarded > 0 || Hardened(target) ? RollBias.Favorable : RollBias.Normal));
                    bool resisted = guarded == 2 || roll.Succeeds(13);
                    if (!resisted && poison)
                        target.Poison = Math.Max(target.Poison, stats.Rank);
                    else if (!resisted)
                        (target.Asleep, target.Chant) = (true, null);
                    var condition = poison ? new LocalizedText("Empoisonné", "Poisoned") : new LocalizedText("Endormi", "Asleep");
                    Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} vise {target.Name[l]} : Vitalité {roll} contre 13, {(resisted ? "résiste" : condition[l])}.", $"{monster.Name[l]} aims at {target.Name[l]}: Vitality {roll} against 13, {(resisted ? "resists" : condition[l])}.")));
                    return;
                }
            }
        }
        for (int i = 0; i < stats.Attacks && !monster.Gone && !IsOver; i++)
            MonsterAttack(monster);
    }

    /// <summary>Dice of a spell: the Rank, half as many again for a Greater one.</summary>
    private static int SpellDice(int rank, Chant chant) => chant.Greater ? (rank * 3 + 1) / 2 : rank;

    private static LocalizedText CircleColor(Element? element) => element switch
    {
        Element.Thunder => new("violette", "purple"),
        Element.Ice => new("blanche", "white"),
        Element.Fire => new("rouge", "red"),
        Element.Water => new("bleue", "blue"),
        Element.Wind => new("jaune", "yellow"),
        Element.Earth => new("verte", "green"),
        _ => new("orange", "orange"),
    };

    private void MonsterAttack(Fighter monster, bool poisons = false, bool shot = false)
    {
        var back = monster.Monster.Species.TargetsBack ? OpponentsOf(monster).Where(m => !InFront(m)).ToList() : [];
        var front = back.Count > 0 ? back : OpponentsOf(monster).Where(m => shot || InFront(m)).ToList();
        if (front.Count == 0)
            return;
        if (!shot && !CrossesWalls(monster, null))
            return;
        front = KinLast(front);
        var target = front[_random.NextInt(0, front.Count - 1)];
        var stats = monster.Monster;
        if (shot)
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} tire à distance.", $"{monster.Name[l]} shoots from a distance.")));
        var roll = CheckRoll.Roll(_random, stats.Accuracy, BiasOf(monster, target));
        int evasion = EvasionOf(target);
        bool critical = roll.Natural >= 18, hit = critical || (roll.Natural > 2 && roll.Total >= evasion);
        if (!hit)
        {
            monster.Streak = 0;
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} → {target.Name[l]} : {roll} contre {evasion}, manqué.", $"{monster.Name[l]} → {target.Name[l]}: {roll} against {evasion}, miss.")));
            return;
        }
        int dice = stats.Dice * (critical ? 2 : 1), rolled = _random.Roll(dice, 6);
        target = Interposed(target, Math.Max(1, rolled + stats.DamageBonus - DefenseOf(target)));
        int defense = DefenseOf(target), damage = Math.Max(1, rolled + stats.DamageBonus - defense);
        Say(LocalizedText.Create(l => l.Pick(
            $"{monster.Name[l]} → {target.Name[l]} : {roll} contre {evasion}, {(critical ? "coup critique" : "touché")} : {dice}d6 ({rolled}) + {stats.DamageBonus} − {defense} = {damage} dégâts.",
            $"{monster.Name[l]} → {target.Name[l]}: {roll} against {evasion}, {(critical ? "critical hit" : "hit")}: {dice}d6 ({rolled}) + {stats.DamageBonus} − {defense} = {damage} damage.")));
        if ((poisons || roll.Natural >= (stats.PoisonFrom ?? 99)) && (target.IsMonster || StatsOf(target).Power("venom-ant", weapon: false) < 2) && !ShakesOff(target, new("Empoisonné", "Poisoned")))
        {
            target.Poison = Math.Max(target.Poison, stats.Rank);
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est Empoisonné.", $"{target.Name[l]} is Poisoned.")));
        }
        if (critical && stats.Guardian && !target.IsMonster)
            BreakItem(monster, target);
        CountHit(monster, target);
        LoseHitPoints(target, Endured(target, damage, monster, blow: true), monster);
    }

    /// <summary>A heart guardian's critical hit destroys something its target wears.</summary>
    private void BreakItem(Fighter monster, Fighter target)
    {
        var character = CharacterOf(target);
        var worn = character.Sheet.Equipped.Values.Distinct().ToList();
        if (worn.Count == 0)
            return;
        var item = Catalog.Instance.Item(worn[_random.NextInt(0, worn.Count - 1)]);
        character.Sheet = character.Sheet.Remove(item.Id, 1);
        Say(LocalizedText.Create(l => l.Pick($"Le coup de {monster.Name[l]} brise l'objet porté par {target.Name[l]} : {item.Name[l]}.", $"{monster.Name[l]}'s blow destroys an item {target.Name[l]} wears: {item.Name[l]}.")),
            LocalizedText.Create(l => l.Pick($"{item.Name[l]} de {target.Name[l]} vole en éclats", $"{target.Name[l]}'s {item.Name[l]} shatters")));
    }
}
