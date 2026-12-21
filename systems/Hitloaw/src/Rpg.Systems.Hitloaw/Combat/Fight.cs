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
    public static Fight Start(IReadOnlyList<FightMember> members, IReadOnlyList<FoeGroup> foes, IRandomSource random, Surprised? surprise = null, IReadOnlyList<Fighter>? survivors = null, bool labyrinth = false)
    {
        // Outside, a monster is always level 1.
        var state = new FightState { Labyrinth = labyrinth || foes.Any(g => g.Monster.Level > 1) };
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
                Back = members.Count > 1 && FightsFromTheBack(stats),
            });
        }
        bool Survives(FoeGroup group) => survivors?.Any(s => s.Creature == group.Monster.Id) == true;
        if (foes.Any(Survives))
        {
            state.Fighters.AddRange(survivors!);
            foes = [.. foes.Where(g => !Survives(g))];
        }
        int before = state.Fighters.Where(f => f.IsMonster).Select(f => int.Parse(f.Id[1..], System.Globalization.CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        state.Fighters.AddRange(foes.SelectMany(g => Enumerable.Range(1, g.Count).Select(_ => g)).Select((g, i) => new Fighter
        {
            Id = $"m{before + i + 1}",
            Name = Named(g, foes, i),
            Creature = g.Monster.Id,
            Npc = g.Npc,
            MaxHitPoints = g.Monster.HitPoints,
            HitPoints = g.Monster.HitPoints,
        }).ToList());
        var fight = new Fight(state, members, random);
        fight.Say(LocalizedText.Create(l => l.Pick("Combat contre : ", "Fight against: ") + string.Join(", ", fight.Monsters.Select(m => m.Name[l])) + "."));
        fight.RollInitiative(surprise);
        fight.BeginRound(surprise);
        fight.Advance();
        return fight;
    }

    /// <summary>Goes on with a saved fight.</summary>
    public static Fight Resume(FightState state, IReadOnlyList<FightMember> members, IRandomSource random) => new(state, members, random);

    public FightState State => _state;
    public List<EncounterLine> Log { get; } = [];
    public bool IsOver => _state.Outcome != FightOutcome.None;
    public FightOutcome Outcome => _state.Outcome;
    public int Round => _state.Round;

    /// <summary>The hero's turn, with a choice to make.</summary>
    public bool AwaitsHero => !IsOver && _state.Queue.Count > 0 && _state.Queue[0] == Hero.Id && _state.Started;

    public Fighter Hero => _state.Fighters[0];
    public IEnumerable<Fighter> Members => _state.Fighters.Where(f => !f.IsMonster);
    public IEnumerable<Fighter> Monsters => _state.Fighters.Where(f => f.IsMonster);
    /// <summary>The monsters still there, in the order players number them.</summary>
    public IReadOnlyList<Fighter> Enemies => [.. Monsters.Where(m => !m.Gone)];
    public bool HasBoss => Monsters.Any(m => m.Monster.Boss);

    public HitloawCharacter CharacterOf(Fighter member) => _members.First(m => m.Id == member.Member).Character;
    public CharacterStats StatsOf(Fighter member) => CharacterOf(member).Stats;

    private static bool FightsFromTheBack(CharacterStats stats) => stats.Sheet.Weapon is { Ranged: true } or { Reach: true } or { Weapon: "staff" };

    /// <summary>"Ronce marcheuse", or "Ronce marcheuse 2" when there are several; the NPC's name when it is one.</summary>
    private static LocalizedText Named(FoeGroup group, IReadOnlyList<FoeGroup> foes, int index)
    {
        if (group.Npc is { } npc)
            return LocalizedText.Invariant(npc);
        var same = foes.SelectMany(g => Enumerable.Repeat(g, g.Count)).Select((g, i) => (g, i)).Where(x => x.g.Npc is null && x.g.Monster.Species == group.Monster.Species && x.g.Monster.Boss == group.Monster.Boss).ToList();
        return same.Count == 1 ? group.Monster.Name : LocalizedText.Create(l => $"{group.Monster.Name[l]} {same.FindIndex(x => x.i == index) + 1}");
    }

    private void Say(LocalizedText text, LocalizedText? highlight = null) => Log.Add(new EncounterLine(text, highlight));

    // ───── Rounds and turns ─────

    private void RollInitiative(Surprised? surprise)
    {
        if (surprise is { } side)
        {
            _state.PartyFirst = side == Surprised.Foes;
            Say(side == Surprised.Foes ? new("Les monstres sont surpris : ils perdent leur premier tour.", "The monsters are surprised: they lose their first turn.")
                : new("Le groupe est surpris : il perd son premier tour.", "The party is surprised: it loses its first turn."));
            return;
        }
        var party = CheckRoll.Roll(_random, Members.Max(m => StatsOf(m)[Stat.Agi]));
        var monsters = CheckRoll.Roll(_random, Monsters.Max(m => m.Monster.CheckBonus));
        _state.PartyFirst = party.Total >= monsters.Total;
        Say(LocalizedText.Create(l => l.Pick(
            $"Initiative : groupe {party}, monstres {monsters}. {(_state.PartyFirst ? "Le groupe" : "L'ennemi")} agit en premier.",
            $"Initiative: party {party}, monsters {monsters}. {(_state.PartyFirst ? "The party" : "The enemy")} acts first.")));
    }

    private void BeginRound(Surprised? surprise = null)
    {
        _state.Round++;
        _state.Queue.Clear();
        var party = surprise == Surprised.Character ? [] : Members.Where(m => !m.Gone).Select(m => m.Id);
        var monsters = surprise == Surprised.Foes ? [] : Monsters.Where(m => !m.Gone).Select(m => m.Id);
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
            if (fighter.Gone)
            {
                _state.Queue.RemoveAt(0);
                _state.Started = false;
                continue;
            }
            if (!_state.Started)
            {
                _state.Started = true;
                fighter.Defending = false;
            }
            if (fighter.Down || fighter.Asleep)
            {
                if (fighter.Asleep)
                    Say(LocalizedText.Create(l => $"{fighter.Name[l]} {l.Pick("dort", "is asleep")}."));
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
            if (fighter == Hero)
                return;
            if (fighter.IsMonster)
                PlayMonster(fighter);
            else
                Tactics.Play(this, fighter, _members.First(m => m.Id == fighter.Member).Tactics);
            if (!IsOver)
                EndTurn(fighter);
        }
    }

    /// <summary>End of a turn: poison, and the VIT check of someone down (RULES.md, 6.4 and 6.5).</summary>
    private void EndTurn(Fighter fighter)
    {
        if (fighter.Poison > 0 && fighter.Stands)
        {
            int amount = 2 * fighter.Poison;
            Say(LocalizedText.Create(l => l.Pick($"Le poison ronge {fighter.Name[l]} : {amount} PV.", $"Poison eats at {fighter.Name[l]}: {amount} HP.")));
            LoseHitPoints(fighter, amount);
        }
        else if (fighter.Down && fighter.Successes < 2)
        {
            FallCheck(fighter);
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
        if (Monsters.All(m => m.Gone))
            Finish(FightOutcome.Victory);
        else if (!Members.Any(m => m.Stands))
            Finish(FightOutcome.Defeat);
    }

    // ───── Attacks and damage ─────

    /// <summary>Whether a fighter is in the front row, an empty front row being filled by the back row.</summary>
    public bool InFront(Fighter fighter) => !fighter.Back || !_state.Fighters.Any(f => f.IsMonster == fighter.IsMonster && f.Stands && !f.Back);

    /// <summary>Why a member's weapon cannot strike from where they are; null when it can.</summary>
    public LocalizedText? CannotAttack(Fighter member) => InFront(member) || StatsOf(member).Sheet.Weapon is { Ranged: true } or { Reach: true } ? null
        : new("Depuis l'arrière, seuls une lance, un arc ou la magie atteignent l'ennemi : passez à l'avant (« avant »).",
            "From the back row, only a spear, a bow or magic reaches the enemy: move to the front row (\"front\").");

    private RollBias BiasOf(Fighter attacker, Fighter target)
    {
        var bias = CheckRoll.Bias(!attacker.IsMonster && StatsOf(attacker).Despairs ? RollBias.Unfavorable : RollBias.Normal,
            target.Asleep ? RollBias.Favorable : RollBias.Normal, attacker.Helped ? RollBias.Favorable : RollBias.Normal);
        attacker.Helped = false;
        return bias;
    }

    public int EvasionOf(Fighter fighter) => (fighter.IsMonster ? fighter.Monster.Evasion : StatsOf(fighter).Evasion) + (fighter.Defending ? 3 : 0);

    /// <summary>A member's action with their weapon: one blow, or one of each hand with Double Grip.</summary>
    /// <param name="skill">Power Strike, Slash (half as many dice again) or Savage Strike (twice as many): a single blow.</param>
    internal void Strike(Fighter attacker, Fighter target, SkillDefinition? skill = null)
    {
        var stats = StatsOf(attacker);
        if (skill is not null)
            Pay(attacker, skill);
        if (skill is null && stats.OffHandWeapon(Members.Where(m => !m.Dead).Select(m => CharacterOf(m).Sheet)) is { } second)
        {
            Blow(attacker, target, stats, null, -2);
            if (target.Gone && Enemies.Count > 0)
                target = Enemies[0];
            if (!IsOver)
                Blow(attacker, target, second, null, -2);
            return;
        }
        Blow(attacker, target, stats, skill, skill?.Id == "slash" ? 1 : 0);
    }

    private void Blow(Fighter attacker, Fighter target, CharacterStats stats, SkillDefinition? skill, int accuracy)
    {
        var weapon = stats.Sheet.Weapon;
        attacker.Deeds.Add(Deeds.Fight);
        if (weapon is { Weapon: "sword" })
            attacker.Deeds.Add(Deeds.SwordFight);
        var roll = CheckRoll.Roll(_random, stats.Accuracy + accuracy, BiasOf(attacker, target));
        int evasion = EvasionOf(target);
        bool critical = roll.Natural >= stats.CriticalFrom, hit = critical || (roll.Natural > 2 && roll.Total >= evasion);
        var how = LocalizedText.Create(l => skill?.Name[l] ?? weapon?.Name[l] ?? l.Pick("à mains nues", "bare hands"));
        if (!hit)
        {
            Say(LocalizedText.Create(l => l.Pick($"{attacker.Name[l]} → {target.Name[l]} ({how[l]}) : {roll} contre {evasion}, manqué.", $"{attacker.Name[l]} → {target.Name[l]} ({how[l]}): {roll} against {evasion}, miss.")));
            return;
        }
        int dice = stats.WeaponDice(skill?.Id switch { null => 0, "savage-strike" => 2, _ => 1 }, target.Monster.Species.Kind);
        if (critical)
            dice *= target.Monster is { Boss: true, Species.Boss.CriticalTriples: true } ? 3 : 2;
        int rolled = _random.Roll(dice, stats.WeaponDie), defense = target.Monster.Defense;
        int damage = Math.Max(1, rolled + stats.DamageBonus - defense);
        Say(LocalizedText.Create(l => l.Pick(
            $"{attacker.Name[l]} → {target.Name[l]} ({how[l]}) : {roll} contre {evasion}, {(critical ? "coup critique" : "touché")} : {dice}d{stats.WeaponDie} ({rolled}) + {stats.DamageBonus} − {defense} = {damage} dégâts.",
            $"{attacker.Name[l]} → {target.Name[l]} ({how[l]}): {roll} against {evasion}, {(critical ? "critical hit" : "hit")}: {dice}d{stats.WeaponDie} ({rolled}) + {stats.DamageBonus} − {defense} = {damage} damage.")),
            critical ? LocalizedText.Create(l => l.Pick($"{attacker.Name[l]} porte un coup critique à {target.Name[l]}", $"{attacker.Name[l]} lands a critical hit on {target.Name[l]}")) : null);
        // Before the blow: the last monster's fall ends the fight, which writes the deeds down.
        if (damage >= target.HitPoints && weapon is null)
            attacker.Deeds.Add(Deeds.BarehandedKill);
        LoseHitPoints(target, damage, attacker);
    }

    /// <summary>
    /// One swing at two monsters (RULES.md, 4.5), with a hammer or a club: −4 Accuracy, one roll against the Evasion of both, damage halved.
    /// </summary>
    internal void Sweep(Fighter attacker, Fighter first, Fighter second)
    {
        var stats = StatsOf(attacker);
        attacker.Deeds.Add(Deeds.Fight);
        var roll = CheckRoll.Roll(_random, stats.Accuracy - 4, CheckRoll.Bias(BiasOf(attacker, first), first.Asleep && !second.Asleep ? RollBias.Unfavorable : RollBias.Normal));
        bool critical = roll.Natural >= stats.CriticalFrom;
        var hit = new[] { first, second }.Where(t => critical || (roll.Natural > 2 && roll.Total >= EvasionOf(t))).ToList();
        Say(LocalizedText.Create(l => l.Pick($"{attacker.Name[l]} balaie {first.Name[l]} et {second.Name[l]} : {roll} contre {EvasionOf(first)} et {EvasionOf(second)}, ", $"{attacker.Name[l]} sweeps {first.Name[l]} and {second.Name[l]}: {roll} against {EvasionOf(first)} and {EvasionOf(second)}, ")
            + (hit.Count == 2 ? l.Pick("les deux touchés", "both hit") : hit.Count == 0 ? l.Pick("manqué", "miss") : l.Pick($"{hit[0].Name[l]} touché", $"{hit[0].Name[l]} hit")) + (critical ? l.Pick(" (coup critique).", " (critical hit).") : ".")));
        if (hit.Count == 2)
            attacker.Deeds.Add(Deeds.DoubleHit);
        foreach (var target in hit)
        {
            int dice = stats.WeaponDice(0, target.Monster.Species.Kind);
            if (critical)
                dice *= target.Monster is { Boss: true, Species.Boss.CriticalTriples: true } ? 3 : 2;
            int damage = Math.Max(1, (_random.Roll(dice, stats.WeaponDie) + stats.DamageBonus - target.Monster.Defense) / 2);
            Say(LocalizedText.Create(l => $"{target.Name[l]} : {damage} {l.Pick("dégâts", "damage")}."));
            LoseHitPoints(target, damage, attacker);
        }
    }

    /// <summary>What an attack or a circle really takes from a member: Dragon Hide, then Plating, which it uses up.</summary>
    private int Endured(Fighter target, int damage)
    {
        var stats = StatsOf(target);
        int left = stats.Has("dragon-hide") ? Math.Max(1, damage - stats.Rank) : damage;
        if (target.Plated)
        {
            target.Plated = false;
            left = Math.Max(1, left / 2);
        }
        if (left != damage)
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} n'en subit que {left}.", $"{target.Name[l]} only takes {left}.")));
        return left;
    }

    /// <summary>Takes HP away: a monster at 0 turns into smoke, a member is down. Being hurt wakes, and may break a chant.</summary>
    private void LoseHitPoints(Fighter target, int amount, Fighter? source = null)
    {
        target.HitPoints = Math.Max(0, target.HitPoints - amount);
        target.Asleep = false;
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
            if (source is { IsMonster: false })
                source.Deeds.AddRange(KillDeeds(target.Monster.Species.Kind));
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} se change en fumée.", $"{target.Name[l]} turns into smoke.")),
                LocalizedText.Create(l => l.Pick($"{(source is null ? "" : $"{source.Name[l]} abat ")}{target.Name[l]}{(source is null ? " tombe" : "")} : le monstre se change en fumée", $"{(source is null ? "" : $"{source.Name[l]} brings down ")}{target.Name[l]}{(source is null ? " falls" : "")}: the monster turns into smoke")));
        }
        else
        {
            target.Down = true;
            (target.Successes, target.Failures) = (0, 0);
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est à terre !", $"{target.Name[l]} is down!")),
                LocalizedText.Create(l => l.Pick($"{target.Name[l]} s'effondre, à terre", $"{target.Name[l]} collapses, down")));
        }
        CheckOver();
    }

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

    private void Pay(Fighter member, SkillDefinition skill)
    {
        var character = CharacterOf(member);
        character.Sheet = character.Sheet with { MissingMagicPoints = character.Sheet.MissingMagicPoints + skill.CostAt(character.Stats.Rank) };
    }

    /// <summary>Declares a spell: paid now, effective at the end of the round.</summary>
    internal void Declare(Fighter caster, ChantKind kind, Fighter? target, Element? element, SkillDefinition skill)
    {
        Pay(caster, skill);
        caster.Chant = new Chant(kind, target?.Id, element);
        Say(LocalizedText.Create(l => l.Pick(
            $"{caster.Name[l]} commence à chanter : {skill.Name[l]}{(element is { } e ? $" ({Terms.Name(e)[l]})" : "")}{(target is null ? "" : $" → {target.Name[l]}")}.",
            $"{caster.Name[l]} begins to chant: {skill.Name[l]}{(element is { } f ? $" ({Terms.Name(f)[l]})" : "")}{(target is null ? "" : $" → {target.Name[l]}")}.")));
    }

    /// <summary>Resonance (RULES.md, 4.6): several spells of one side in the same round disturb each other.</summary>
    private void Resonate()
    {
        foreach (var side in _state.Fighters.Where(f => f.Chant is not null && f.Stands && !f.Asleep).GroupBy(f => f.IsMonster).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList())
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
            caster.Chant = null;
            if (!caster.Stands || caster.Asleep || IsOver)
                continue;
            if (caster.IsMonster)
            {
                var victims = Members.Where(m => m.Stands).ToList();
                if (victims.FirstOrDefault(m => m.Id == chant.Target) is not { } victim)
                    continue;
                int rank = caster.Monster.Rank, damage = _random.Roll(rank, 6) + rank;
                Say(LocalizedText.Create(l => l.Pick($"Le cercle de {caster.Name[l]} éclate sur {victim.Name[l]} : {damage} dégâts.", $"{caster.Name[l]}'s circle bursts on {victim.Name[l]}: {damage} damage.")));
                LoseHitPoints(victim, Endured(victim, damage), caster);
                continue;
            }
            var stats = StatsOf(caster);
            switch (chant.Kind)
            {
                case ChantKind.Bolt or ChantKind.Storm:
                {
                    caster.Deeds.Add(Deeds.Fight);
                    int power = _random.Roll(stats.Rank, 6) + stats[Stat.Int] + stats.StaffTier;
                    var targets = chant.Kind == ChantKind.Storm ? Enemies : [.. Enemies.Where(e => e.Id == chant.Target).Concat(Enemies).Take(1)];
                    foreach (var target in targets)
                        Burn(caster, target, chant.Kind == ChantKind.Storm ? power / 2 : power, chant.Element ?? Element.Fire);
                    break;
                }
                case ChantKind.Wall:
                {
                    var element = chant.Element ?? Element.Fire;
                    _state.Walls.Add(new StandingWall(caster.Id, element, stats.Rank, _state.Round + 1));
                    Say(LocalizedText.Create(l => l.Pick($"Un mur ({Terms.Name(element)[l]}) se dresse devant le groupe.", $"A wall ({Terms.Name(element)[l]}) rises before the party.")));
                    break;
                }
                case ChantKind.Heal or ChantKind.GroupHeal:
                {
                    int power = _random.Roll(stats.Rank, 6) + stats[Stat.Spi] + stats.StaffTier;
                    var targets = chant.Kind == ChantKind.GroupHeal ? Members.Where(m => !m.Gone) : Members.Where(m => m.Id == chant.Target && !m.Gone);
                    foreach (var target in targets.ToList())
                        Restore(target, chant.Kind == ChantKind.GroupHeal ? Math.Max(1, power / 2) : power);
                    break;
                }
            }
        }
        CheckOver();
    }

    private void Burn(Fighter caster, Fighter target, int power, Element element)
    {
        var species = target.Monster.Species;
        if (target.Monster.Boss && species.Boss is { DodgesSpells: true } && _random.NextInt(1, 10) >= 6)
        {
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} esquive le sort d'un bond.", $"{target.Name[l]} leaps out of the spell's way.")));
            return;
        }
        bool weak = species.Weaknesses.Contains(element), resists = species.Resistances.Contains(element);
        int damage = Math.Max(1, weak ? power * 3 / 2 : resists ? power / 2 : power);
        Say(LocalizedText.Create(l => l.Pick(
            $"Le sort de {caster.Name[l]} ({Terms.Name(element)[l]}) frappe {target.Name[l]} : {damage} dégâts{(weak ? " (faiblesse)" : resists ? " (résistance)" : "")}.",
            $"{caster.Name[l]}'s spell ({Terms.Name(element)[l]}) strikes {target.Name[l]}: {damage} damage{(weak ? " (weakness)" : resists ? " (resistance)" : "")}.")));
        LoseHitPoints(target, damage, caster);
    }

    /// <summary>Gives HP back; someone down stands up again.</summary>
    internal void Restore(Fighter member, int amount)
    {
        int before = member.HitPoints;
        member.HitPoints = Math.Min(member.MaxHitPoints, member.HitPoints + amount);
        bool up = member.Down;
        (member.Down, member.Successes, member.Failures) = (false, 0, 0);
        Say(LocalizedText.Create(l => l.Pick($"{member.Name[l]} récupère {member.HitPoints - before} PV{(up ? " et se relève" : "")}.", $"{member.Name[l]} recovers {member.HitPoints - before} HP{(up ? " and gets back up" : "")}.")));
    }

    // ───── Monsters ─────

    private void PlayMonster(Fighter monster)
    {
        var stats = monster.Monster;
        if (stats.Flees && monster.HitPoints * 3 < monster.MaxHitPoints)
        {
            monster.Fled = true;
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} s'enfuit avec son butin.", $"{monster.Name[l]} runs away with its loot.")));
            return;
        }
        if (stats.Skill is { } skill && _random.NextInt(1, 10) <= stats.SkillOn && Members.Where(m => m.Stands).ToList() is { Count: > 0 } all)
        {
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
                    var roll = CheckRoll.Roll(_random, StatsOf(target)[Stat.Vit], StatsOf(target).Despairs ? RollBias.Unfavorable : RollBias.Normal);
                    bool resisted = roll.Succeeds(13), poison = skill.Kind == MonsterSkillKind.Poison;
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

    private static LocalizedText CircleColor(Element? element) => element switch
    {
        Element.Fire => new("rouge", "red"),
        Element.Water => new("bleue", "blue"),
        Element.Wind => new("jaune", "yellow"),
        Element.Earth => new("verte", "green"),
        _ => new("orange", "orange"),
    };

    private void MonsterAttack(Fighter monster, bool poisons = false, bool shot = false)
    {
        var back = monster.Monster.Species.TargetsBack ? Members.Where(m => m.Stands && !InFront(m)).ToList() : [];
        var front = back.Count > 0 ? back : Members.Where(m => m.Stands && (shot || InFront(m))).ToList();
        if (front.Count == 0)
            return;
        foreach (var wall in shot ? [] : _state.Walls)
        {
            Burn(_state.Fighters.First(f => f.Id == wall.Caster), monster, _random.Roll(wall.Rank, 6), wall.Element);
            if (monster.Gone)
                return;
        }
        var target = front[_random.NextInt(0, front.Count - 1)];
        var stats = monster.Monster;
        var defender = StatsOf(target);
        if (shot)
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} tire à distance.", $"{monster.Name[l]} shoots from a distance.")));
        var roll = CheckRoll.Roll(_random, stats.Accuracy, BiasOf(monster, target));
        int evasion = EvasionOf(target);
        bool critical = roll.Natural >= 18, hit = critical || (roll.Natural > 2 && roll.Total >= evasion);
        if (!hit)
        {
            Say(LocalizedText.Create(l => l.Pick($"{monster.Name[l]} → {target.Name[l]} : {roll} contre {evasion}, manqué.", $"{monster.Name[l]} → {target.Name[l]}: {roll} against {evasion}, miss.")));
            return;
        }
        int dice = stats.Rank * (critical ? 2 : 1), rolled = _random.Roll(dice, 6);
        int damage = Math.Max(1, rolled + stats.DamageBonus - defender.Defense);
        Say(LocalizedText.Create(l => l.Pick(
            $"{monster.Name[l]} → {target.Name[l]} : {roll} contre {evasion}, {(critical ? "coup critique" : "touché")} : {dice}d6 ({rolled}) + {stats.DamageBonus} − {defender.Defense} = {damage} dégâts.",
            $"{monster.Name[l]} → {target.Name[l]}: {roll} against {evasion}, {(critical ? "critical hit" : "hit")}: {dice}d6 ({rolled}) + {stats.DamageBonus} − {defender.Defense} = {damage} damage.")));
        if (poisons || roll.Natural >= (stats.PoisonFrom ?? 99))
        {
            target.Poison = Math.Max(target.Poison, stats.Rank);
            Say(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est Empoisonné.", $"{target.Name[l]} is Poisoned.")));
        }
        LoseHitPoints(target, Endured(target, damage), monster);
    }
}
