using Rpg.Core.Dice;
using Rpg.Systems.Srd521.Features;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Deterministic heuristic tactics (no LLM): monsters, the player character in automatic mode, and companions (through
/// <see cref="CompanionTactics"/>).
/// Every decision maximizes the expected damage (hit chance × average damage) of the turn; ties keep the simplest plan
/// (no movement), then the first target or attack in order. The same situation always gives the same decisions.
/// </summary>
public static partial class CombatTactics
{
    /// <summary>A planned attack: from where it stands or after one step closer, with what, against whom.</summary>
    private sealed record Plan(AttackOption Option, Combatant Target, bool Approach, bool Disengage, double Score)
    {
        /// <summary>On a map, the square to attack from; null: from where it stands.</summary>
        public Rpg.Tactics.Cell? To { get; init; }
    }

    /// <summary>
    /// A monster's turn against the party characters still standing (downed ones are no longer a threat: monsters leave
    /// them to their death saves). Attacks are spread: each monster prefers one party character by its place among the
    /// enemies (its expected damage against them counts a quarter more), so a group does not always gang up on one.
    /// </summary>
    public static void PlayMonsterTurn(Fight fight, Combatant monster)
    {
        fight.RechargeActions(monster);
        fight.TakeTheField(monster);
        // Possession: inside a body, the monster strikes through it.
        if (fight.PossessedTurn(monster))
            return;
        // Swallow: a monster with a swallowed target can't use its attacks (it digests); one it grapples is swallowed.
        if (fight.SwallowedOf(monster) is not null)
            return;
        if (fight.SwallowPrey(monster) is { } prey)
        {
            fight.Swallow(monster, prey);
            return;
        }
        // A spell cast as a Bonus Action before attacking: Bless (Divine Aid).
        fight.MonsterOpeningSpell(monster);
        // Shape-Shift (Bonus Action): the form whose attacks do the most this turn.
        ShapeShiftForTurn(fight, monster);
        var multiattack = monster.Monster?.Traits.OfType<Definitions.MultiattackTrait>().FirstOrDefault();
        bool attacked = false, replaced = false, reeled = false, sought = false;
        // On a map, its role and its Intelligence say whom it strikes and from where.
        var tactics = MapTactics.Of(fight, monster) as MonsterTactics;
        for (int guard = 0; guard < 10 && !fight.IsOver && !monster.IsDown && !monster.Incapacitated && (!monster.ActionUsed || monster.AttacksLeft > 0); guard++)
        {
            // Reel, part of the Multiattack: those its first attacks grappled are pulled within reach of the others.
            if (!reeled && fight.Reel(monster))
                reeled = true;
            // Hidden characters can't be targeted: with nobody else in sight, the monster searches for them.
            // The party's side: its characters, then the allies standing with them.
            // Rats leave alone a piper who has not threatened them (Pipes of the Sewers).
            var standing = fight.PartySide.Where(p => !p.IsDown && !Fight.Hidden(p) && p.SwallowedBy is null && p.PossessedBy is null && !fight.IndifferentTo(monster, p)).ToList();
            if (standing.Count == 0)
            {
                if (!monster.ActionUsed && fight.Party.Any(p => !p.IsDown && Fight.Hidden(p)))
                    fight.SearchForHidden(monster);
                break;
            }
            var preferred = standing[Math.Max(0, fight.Enemies.ToList().IndexOf(monster)) % standing.Count];
            if (tactics is not null)
                preferred = tactics.Preferred(standing, preferred);
            var plan = BestPlan(fight, monster, tactics?.Targets(standing, preferred) ?? standing, preferred, tactics);
            // On a map, a breath or a spell may be worth a few steps first.
            if (tactics is not null && !sought && !monster.ActionUsed)
            {
                sought = true;
                if (SeekAction(fight, monster, tactics, standing, preferred, plan))
                    continue;
            }
            // A spell of its Spellcasting (before any attack of the turn): a limited spell that hinders on its first chance, an
            // attack spell when it does better than its attacks — at party characters only.
            var characters = standing.Where(p => p.IsPlayer).ToList();
            if (!monster.ActionUsed && characters.Count > 0
                && fight.BestMonsterSpell(monster, characters, characters.Contains(preferred) ? preferred : characters[0], plan?.Score ?? 0) is { } spell)
            {
                fight.MonsterCastSpell(monster, spell.Spell, spell.Target);
                // Invisible, it still closes in.
                if (spell.Spell.Spell == "invisibility" && !fight.IsOver && !monster.IsDown)
                    MoveCloserOrDash(fight, monster, preferred);
                break;
            }
            // An action forcing a save (Constrict) when it does better than its attacks (before any attack of the turn); one that
            // can replace an attack of the Multiattack (Life Drain, Engulf) does so below while attacks are in reach.
            if (!monster.ActionUsed && BestSaveAttack(fight, monster, a => !a.BonusAction && (plan is null || multiattack?.Replace.Contains(a.Id) != true)) is { } save
                && save.Score >= (plan?.Score ?? 0))
            {
                fight.MonsterSaveAttack(monster, save.Action, save.Target);
                break;
            }
            if (plan is null)
            {
                // Nothing left in reach of its Multiattack: Reel brings those it grapples closer, then it goes on.
                if (!reeled && fight.Reel(monster, early: true))
                {
                    reeled = true;
                    continue;
                }
                // Charge, Leap: a Bonus Action to close in, then the plan is weighed again.
                if (fight.BonusMove(monster))
                    continue;
                MoveCloserOrDash(fight, monster, tactics?.Toward(standing, preferred) ?? preferred);
                break;
            }
            Execute(fight, monster, plan);
            attacked |= monster.ActionUsed;
            // Multiattack: one attack replaced by an action that does better (the wight's Life Drain).
            if (!replaced && multiattack is { Replace.Count: > 0 } && monster.ActionUsed && monster.AttacksLeft > 0 && !fight.IsOver
                && BestSaveAttack(fight, monster, a => multiattack.Replace.Contains(a.Id)) is { } replacing && replacing.Score >= plan.Score)
            {
                replaced = true;
                monster.AttacksLeft--;
                fight.MonsterSaveAttack(monster, replacing.Action, replacing.Target, partOfAttack: true);
            }
        }
        // Multiattack: the actions used with the attacks (the mummy's Dreadful Glare, the giant constrictor snake's Constrict).
        if (attacked && multiattack is { With.Count: > 0 })
            foreach (var id in multiattack.With)
                if (!fight.IsOver && !monster.IsDown && BestSaveAttack(fight, monster, a => a.Id == id) is { } with)
                    fight.MonsterSaveAttack(monster, with.Action, with.Target, partOfAttack: true);
        // Rampage: after damaging a creature already Bloodied, half its Speed and one more attack (Bonus Action).
        fight.Rampage(monster);
        // A spell cast as a Bonus Action: healing on a Bloodied ally (Divine Aid), Spiritual Weapon.
        fight.MonsterBonusSpell(monster, [.. fight.Party.Where(p => !p.IsDown && !Fight.Hidden(p) && p.SwallowedBy is null)]);
        // A Bonus Action forcing a save (Trample on a Prone target, Quick Grapple, Petrifying Gaze).
        if (!fight.IsOver && !monster.IsDown && !monster.Incapacitated && !monster.BonusActionUsed
            && BestSaveAttack(fight, monster, a => a.BonusAction) is { } bonus)
            fight.MonsterSaveAttack(monster, bonus.Action, bonus.Target);
        tactics?.Withdraw();
        // Nimble Escape: once it has attacked, out of sight again (Bonus Action) — the party attacks it with Disadvantage,
        // and its next attack has Advantage.
        if (!fight.IsOver && fight.CanMonsterHide(monster))
            fight.MonsterHide(monster);
    }

    /// <summary>
    /// On a map, before its action: walks to where an action forcing a save (a breath) does better than from here and than its best attack
    /// (<paramref name="plan"/>) or, with nothing to do from here, to where it can cast a spell. Returns whether it moved.
    /// </summary>
    private static bool SeekAction(Fight fight, Combatant monster, MonsterTactics tactics, IReadOnlyList<Combatant> standing, Combatant preferred, Plan? plan)
    {
        var characters = standing.Where(p => p.IsPlayer).ToList();
        if (characters.Count == 0)
            return false;
        var replace = monster.Monster!.Traits.OfType<Definitions.MultiattackTrait>().FirstOrDefault()?.Replace ?? [];
        bool Usable(Definitions.MonsterSaveAttackDefinition a) => !a.BonusAction && (plan is null || !replace.Contains(a.Id));
        double Saves() => BestSaveAttack(fight, monster, Usable)?.Score ?? 0;
        double here = 0;
        if (monster.Monster!.SaveAttacks.Any(a => Usable(a) && Fight.ActionAvailable(monster, a)))
        {
            here = Saves();
            if (tactics.Seek(characters, Math.Max(here, plan?.Score ?? 0), Saves))
                return true;
        }
        if (plan is not null || here > 0 || monster.Monster.Spells.All(s => s.BonusAction))
            return false;
        var aimed = characters.Contains(preferred) ? preferred : characters[0];
        // Making itself invisible needs no step.
        double Casts() => fight.BestMonsterSpell(monster, characters, aimed, 0) is { } spell && spell.Target != monster ? 1 : 0;
        return Casts() == 0 && tactics.Seek(characters, 0, Casts);
    }

    /// <summary>
    /// Shape-Shift before attacking: each form is weighed by the best plan its attacks (and Speed) allow against the party's
    /// standing members; the monster shifts when another form does strictly better than the one it has.
    /// </summary>
    private static void ShapeShiftForTurn(Fight fight, Combatant monster)
    {
        if (monster.BonusActionUsed || monster.Incapacitated || monster.Monster?.Traits.OfType<Definitions.ShapeShiftTrait>().FirstOrDefault() is not { } shift)
            return;
        var standing = fight.PartySide.Where(p => !p.IsDown && !Fight.Hidden(p) && p.SwallowedBy is null && p.PossessedBy is null).ToList();
        if (standing.Count == 0)
            return;
        var current = monster.Form;
        int movement = monster.MovementLeft;
        double Score(Definitions.MonsterForm form)
        {
            int before = fight.Speed(monster);
            monster.Form = form.Id == shift.Forms[0].Id ? null : form.Id;
            monster.MovementLeft = Math.Max(0, movement + fight.Speed(monster) - before);
            double score = BestPlan(fight, monster, standing)?.Score ?? 0;
            monster.Form = current;
            monster.MovementLeft = movement;
            return score;
        }
        var now = Fight.FormOf(monster)!;
        double kept = Score(now);
        var best = shift.Forms.Where(f => f != now).Select(f => (Form: f, Score: Score(f))).OrderByDescending(f => f.Score).FirstOrDefault();
        if (best.Form is not null && best.Score > kept + 1e-9)
            fight.ShapeShift(monster, best.Form.Id);
    }

    /// <summary>
    /// The turn of an ally (a follower fighting with the party, <see cref="CombatSide.Ally"/>): its best attack against the
    /// enemies, stepping closer (the party's side moves toward the enemy) when none is in reach, else the Dodge action.
    /// </summary>
    public static void PlayAllyTurn(Fight fight, Combatant ally)
    {
        fight.TakeTheField(ally);
        var tactics = MapTactics.Of(fight, ally) as MonsterTactics;
        for (int guard = 0; guard < 10 && !fight.IsOver && !ally.IsDown && (!ally.ActionUsed || ally.AttacksLeft > 0); guard++)
        {
            // Swallowed: only the swallower can be struck.
            var targets = fight.Enemies.Where(e => !e.Dead && !Fight.Hidden(e) && (ally.SwallowedBy is null || e.Id == ally.SwallowedBy)).ToList();
            if (targets.Count == 0)
                targets = [.. fight.PartySide.Where(p => p != ally && !p.IsDown && p.PossessedBy is not null)];
            if (targets.Count == 0)
                break;
            var preferred = tactics?.Preferred(targets, targets.OrderBy(e => fight.Distance(ally, e)).First());
            var plan = BestPlan(fight, ally, tactics?.Targets(targets, preferred!) ?? targets, preferred, tactics);
            if (plan is null)
            {
                MoveCloserOrDash(fight, ally, tactics?.Toward(targets, preferred!) ?? targets.OrderBy(e => fight.Distance(ally, e)).ThenBy(e => e.HitPoints).First());
                break;
            }
            Execute(fight, ally, plan);
        }
        tactics?.Withdraw();
    }

    /// <summary>
    /// Automatic mode of the player character (simulations, tests): Second Wind when Bloodied, Turn Undead against several
    /// Undead, best attack (setting down a held light or putting away the weapon in hand for a better one drawn with the
    /// attack) or damaging save cantrip, Action Surge for a second one, Light extra attack.
    /// </summary>
    public static void PlayPlayerTurn(Fight fight)
    {
        // A character put to sleep or paralyzed during their own turn (a restored fight) can only end it.
        var c = fight.Current;
        if (c.IsAlly)
            PlayAllyTurn(fight, c);
        else if (c is { IsCompanion: true, Incapacitated: false })
            CompanionTactics.PlayTurn(fight, c);
        else if (!c.Incapacitated)
            PlayCharacterTurn(fight, c, CompanionTarget.Best);
        if (!fight.IsOver)
            fight.EndTurn();
    }

    /// <summary>
    /// The automatic turn of a party character (<paramref name="pc"/>, the current combatant) without ending it: what
    /// <see cref="PlayPlayerTurn"/> does, attacking <paramref name="prefer"/> when it can.
    /// </summary>
    internal static void PlayCharacterTurn(Fight fight, Combatant pc, CompanionTarget prefer)
    {
        // A member of the party put to sleep within reach is woken first: an action against a minute lost.
        if (fight.Wakeable.FirstOrDefault() is { } sleeper)
            fight.Wake(sleeper.Id);
        fight.TakeTheField(pc);
        AttackAsBestAsPossible(fight, pc, prefer);
        // Action Surge for a second action (the registry's definition says when it can).
        if (!fight.IsOver && !pc.IsDown && fight.CanUseAbility("action-surge") is null && ActivatedAbilities.Get("action-surge").Tactic!(fight, pc) is { } surge)
        {
            fight.UseAbility("action-surge", surge);
            AttackAsBestAsPossible(fight, pc, prefer);
        }
        BonusAttacks(fight, pc);
        if (!pc.IsDown)
            MapTactics.Of(fight, pc)?.Withdraw();
    }

    /// <summary>The enemy <paramref name="prefer"/> designates among <paramref name="targets"/>, or null for the best attack.</summary>
    private static Combatant? Preferred(Fight fight, Combatant pc, IReadOnlyList<Combatant> targets, CompanionTarget prefer) => prefer switch
    {
        CompanionTarget.Nearest => targets.OrderBy(e => fight.Distance(pc, e)).ThenBy(e => e.HitPoints).FirstOrDefault(),
        CompanionTarget.Weakest => targets.OrderBy(e => e.HitPoints).ThenBy(e => fight.Distance(pc, e)).FirstOrDefault(),
        CompanionTarget.Strongest => targets.OrderByDescending(e => e.HitPoints).ThenBy(e => fight.Distance(pc, e)).FirstOrDefault(),
        _ => null,
    };

    private static Definitions.ItemDefinition? HealingPotion(Fight fight, Combatant pc)
    {
        int missing = pc.MaxHitPoints - pc.HitPoints;
        var potions = fight.CarriedConsumables.Select(c => c.Item)
            .Where(i => i.Use is Definitions.HealItemUse && fight.CanUseItem(i.Id) is null)
            .Select(i => (Item: i, Average: AttackOption.Average(Rpg.Core.Dice.DiceExpression.Parse(((Definitions.HealItemUse)i.Use!).Dice))))
            .OrderBy(p => p.Average).ToList();
        return potions.LastOrDefault(p => p.Average <= missing).Item ?? potions.FirstOrDefault().Item;
    }

    /// <summary>
    /// The thrown flask with the best expected damage against one of <paramref name="targets"/>: Holy Water against the
    /// creature types it is made for, Acid and Alchemist's Fire against anyone — its average damage (halved by a Resistance…)
    /// times the chance that the Dexterity save fails, plus one turn of burning for Alchemist's Fire on a creature not
    /// already alight. Oil, which only readies a fire, is kept for the player to decide.
    /// </summary>
    private static (string Item, Combatant Target, double Score)? BestFlask(Fight fight, IReadOnlyList<Combatant> targets)
    {
        (string, Combatant, double)? best = null;
        foreach (var (item, _) in fight.CarriedConsumables)
        {
            if (item.Use is not Definitions.ThrownItemUse { Damage: { } damage, DamageType: { } type } use)
                continue;
            int dc = Characters.Consumables.ThrowDc(fight.Stats());
            foreach (var target in targets.Where(t => use.CreatureTypes.Count == 0 || use.CreatureTypes.Any(type => t.Monster?.IsOfType(type) == true)))
            {
                if (fight.CanThrowItem(item.Id, target.Id) is not null)
                    continue;
                // d20 + save bonus < DC.
                double fails = Math.Clamp((dc - 1 - fight.CreatureOf(target).SavingThrowModifier(Abilities.Ability.Dexterity)) / 20.0, 0.05, 0.95);
                double factor = fight.DefenseFactor(target, type);
                double hurt = AttackOption.Average(Rpg.Core.Dice.DiceExpression.Parse(damage)) + (use.Burning && !target.Burning ? BurningTurn : 0);
                double score = fails * factor * hurt;
                if (best is null || score > best.Value.Item3)
                    best = (item.Id, target, score);
            }
        }
        return best;
    }

    /// <summary>A monster's best action forcing a save on a party character within 5 feet (the preferred one counts a quarter more).</summary>
    private static (Definitions.MonsterSaveAttackDefinition Action, Combatant Target, double Score)? BestSaveAttack(Fight fight, Combatant monster,
        Func<Definitions.MonsterSaveAttackDefinition, bool> which)
    {
        (Definitions.MonsterSaveAttackDefinition, Combatant, double)? best = null;
        foreach (var action in (monster.Monster?.SaveAttacks ?? []).Where(which))
            foreach (var target in fight.SaveAttackTargets(monster, action))
            {
                double score = fight.ExpectedSaveAttack(monster, action, target);
                if (score > 0 && (best is null || score > best.Value.Item3))
                    best = (action, target, score);
            }
        return best;
    }

    /// <summary>Average Fire damage of one turn of burning (1d4).</summary>
    private const double BurningTurn = 2.5;

    private static void AttackAsBestAsPossible(Fight fight, Combatant pc, CompanionTarget prefer)
    {
        // On a map, what they do best says from where they attack.
        var tactics = MapTactics.Of(fight, pc) as PartyTactics;
        bool sought = false;
        // The class abilities come from the registry, phase by phase (Features.ActivatedAbilities: Tactic, TacticPhase); the
        // spells and items the automatic turn uses are interleaved here.
        fight.UseTacticalAbilities(pc, AbilityTacticPhase.Opening);
        // Ranger: Hunter's Mark on the nearest enemy (Bonus Action).
        if (!pc.BonusActionUsed && !fight.HasEffect("hunters-mark")
            && fight.Enemies.Where(e => !e.Dead).OrderBy(e => fight.Distance(pc, e)).ThenBy(e => e.HitPoints).FirstOrDefault() is { } prey
            && fight.CombatSpells().Any(s => s.Spell.Id == "hunters-mark") && fight.CanCast("hunters-mark", prey.Id) is null)
            fight.CastSpell("hunters-mark", prey.Id);
        // Rage, Reckless Attack, Second Wind, Lay On Hands.
        fight.UseTacticalAbilities(pc, AbilityTacticPhase.Buff);
        // A healing potion (Bonus Action) with a third of the Hit Points or less: the strongest one that heals no more
        // than what is missing, else the weakest.
        if (pc.HitPoints <= pc.MaxHitPoints / 3 && !pc.BonusActionUsed && HealingPotion(fight, pc) is { } potion)
            fight.UseItem(potion.Id);
        fight.UseTacticalAbilities(pc, AbilityTacticPhase.Weapon);
        // Healing Word (Bonus Action) when Bloodied, else Mass Healing Word.
        if (pc.Bloodied && !pc.BonusActionUsed
            && fight.CombatSpells().Where(s => s.Spell.Id is "healing-word" or "mass-healing-word").OrderBy(s => s.Spell.Level)
                .FirstOrDefault(s => fight.CanCast(s.Spell.Id, null) is null) is { } word)
            fight.CastSpell(word.Spell.Id);
        // The Spiritual Weapon attacks again (Bonus Action).
        fight.UseTacticalAbilities(pc, AbilityTacticPhase.Summon);
        if (fight.IsOver)
            return;
        // Channel Divinity: one of Turn Undead, Preserve Life, Divine Spark.
        fight.UseTacticalAbilities(pc, AbilityTacticPhase.Channel, exclusive: true);
        // Vampiric Touch again on an enemy in melee (Magic action).
        if (!fight.IsOver)
            fight.UseTacticalAbilities(pc, AbilityTacticPhase.Magic);

        for (int guard = 0; guard < 10 && !fight.IsOver && (!pc.ActionUsed || pc.AttacksLeft > 0); guard++)
        {
            // Swallowed: only the swallower can be struck.
            var targets = fight.Enemies.Where(e => !e.Dead && !Fight.Absent(e) && (pc.SwallowedBy is null || e.Id == pc.SwallowedBy)).OrderBy(e => fight.Distance(pc, e)).ThenBy(e => e.HitPoints).ToList();
            // Possession: with no enemy left to strike, the body a ghost hides in is beaten down to free it.
            if (targets.Count == 0)
                targets = [.. fight.PartySide.Where(p => p != pc && !p.IsDown && p.PossessedBy is not null)];
            var preferred = (prefer is CompanionTarget.Nearest ? tactics?.Threat(targets) : null) ?? Preferred(fight, pc, targets, prefer);
            if (preferred is not null && BestPlan(fight, pc, [preferred], tactics: tactics) is not null)
                targets = [preferred];
            var first = tactics?.Preferred(targets);
            Plan? Best() => BestPlan(fight, pc, targets, first, tactics);
            var plan = Best();
            // A damaging save cantrip (Sacred Flame…): what freeing a hand must beat too.
            var cantrip = !pc.ActionUsed && !pc.SurgeUsed ? BestSaveCantrip(fight, targets) : null;
            double toBeat = Math.Max(plan?.Score ?? 0, cantrip?.Score ?? 0);
            // On a map, a spell may be worth a few steps first.
            if (tactics is not null && !sought && !pc.ActionUsed && !pc.SurgeUsed)
            {
                sought = true;
                if (SeekSpell(fight, pc, tactics, targets, toBeat))
                {
                    // Struck down on the way: the turn stops there.
                    if (pc.IsDown || pc.Incapacitated)
                        break;
                    continue;
                }
            }
            // Setting down a held light source (free, it keeps lighting) when the freed hand lets a better weapon be drawn
            // with the attack (a lamp and a shield leave no hand for the mace).
            if (fight.CanDrop)
                foreach (var light in fight.HeldLights)
                {
                    var freed = fight.IfDropped(light.Id, Best);
                    if (freed is not null && freed.Score > toBeat + 1e-9)
                    {
                        fight.Drop(light.Id);
                        plan = Best();
                        break;
                    }
                }
            // Putting away a weapon in hand (a manipulation) when a weapon then drawn with the attack does better
            // (the bow against far enemies…).
            if (fight.WeaponHandlingCost == HandlingCost.Manipulation)
                foreach (var weapon in fight.WeaponsInHand)
                {
                    var freed = fight.IfStowed(weapon.Id, Best);
                    if (freed is not null && freed.Score > toBeat + 1e-9)
                    {
                        fight.Stow(weapon.Id);
                        plan = Best();
                        break;
                    }
                }
            // A flask made against what stands there (Holy Water against Undead and Fiends) in place of one attack, when it
            // does better than the weapon.
            var flask = BestFlask(fight, targets);
            // A hand must be free for the throw: the held light is set down for it (free, it keeps lighting).
            if (flask is null && fight.CanDrop && fight.HeldLights.FirstOrDefault(l => fight.IfDropped(l.Id, () => BestFlask(fight, targets)) is not null) is { } inTheWay
                && fight.IfDropped(inTheWay.Id, () => BestFlask(fight, targets)) is { } freedFlask
                && freedFlask.Score > Math.Max(plan?.Score ?? 0, cantrip?.Score ?? 0) + 1e-9)
            {
                fight.Drop(inTheWay.Id);
                flask = freedFlask;
            }
            if (flask is { } thrown && thrown.Score > Math.Max(plan?.Score ?? 0, cantrip?.Score ?? 0) + 1e-9)
            {
                fight.ThrowItem(thrown.Item, thrown.Target.Id);
                continue;
            }
            // Steady Aim before an attack made without moving (Advantage, hence Sneak Attack), unless it would take the action's place.
            if (plan is { Approach: false, Disengage: false, Option.SpellId: null } && !pc.OneActionOnly && fight.CanSteadyAim() is null)
                fight.SteadyAim();
            // A spell slot when its damage is well above what an attack or a cantrip would do: in a hard spot (Bloodied, or
            // three enemies or more) as soon as it does half as much again, otherwise only when it does several times more
            // (an area catching two enemies): slots are not spent on a lone goblin.
            // A spell cast without a slot (Natural Recovery's free cast, Magic Initiate…) costs nothing: it only has to beat the attack.
            if (!pc.ActionUsed && !pc.SurgeUsed
                && SlotSpells(fight, targets).FirstOrDefault(x => x.Score >= (x.Free ? 1 : HardPressed(pc, targets, toBeat) ? SlotSpellFactor : CalmSlotSpellFactor) * Math.Max(toBeat, 1)) is { Spell: not null } slot)
            {
                fight.CastSpell(slot.Spell, slot.Target?.Id, null, slot.Free ? null : fight.AutomaticMetamagic(slot.Spell), overchannel: !slot.Free && fight.AutomaticOverchannel(slot.Spell));
                continue;
            }
            // The cantrip when it does better than any attack.
            if (cantrip is { } spell && (plan is null || spell.Score > plan.Score + 1e-9))
            {
                fight.CastSpell(spell.Spell, spell.Target.Id);
                continue;
            }
            if (plan is null)
            {
                // Held by a monster and nothing to hit from here: break free first.
                if (fight.CanEscape() is null)
                {
                    fight.Escape();
                    break;
                }
                var nearest = targets.First();
                // Out of reach this turn, against enemies that come to fight in melee: step closer without dashing and
                // wait for them with a readied attack, rather than arriving with the action spent.
                if (targets.Any(e => e.Monster?.Attacks.Any(a => a.IsMelee) == true) && fight.CanReady() is null)
                {
                    MoveCloser(fight, pc, nearest);
                    if (!fight.IsOver && Best() is not null)
                        continue;
                    if (!fight.IsOver && fight.CanReady() is null)
                        fight.Ready();
                    break;
                }
                MoveCloserOrDash(fight, pc, nearest);
                break;
            }
            Execute(fight, pc, plan);
            // Struck down or stunned on the way: the turn stops there.
            if (pc.IsDown || pc.Incapacitated)
                break;
        }

        // Haste: one more weapon attack without moving.
        if (!fight.IsOver && fight.CanUseHasteAction)
        {
            var extra = fight.Enemies.Where(e => !e.Dead)
                .SelectMany(target => fight.AttacksOf(pc).Where(o => fight.CheckAttack(pc, o, target) is null)
                    .Select(o => (Option: o, Target: target, Score: fight.ExpectedDamage(pc, o, target, fight.Distance(pc, target)))))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();
            if (extra.Option is not null)
                fight.Attack(extra.Option.Id, extra.Target.Id);
        }
    }

    /// <summary>Attacks made with the Bonus Action (Light weapon, Martial Arts) and keeping the Rage going.</summary>
    private static void BonusAttacks(Fight fight, Combatant pc)
    {
        // What the attacks brought about (a mephit's Death Burst…) may have felled the attacker.
        if (pc.Incapacitated)
            return;
        if (!fight.IsOver && pc.LightAttackItemId is not null)
        {
            var extra = fight.Enemies.Where(e => !e.Dead)
                .SelectMany(target => fight.AttacksOf(pc)
                    .Where(o => fight.CanLightExtraAttack(pc, o) is null && fight.CheckAttack(pc, o, target) is null)
                    .Select(o => (Option: o, Target: target, Score: fight.ExpectedDamage(pc, o, target, fight.Distance(pc, target)))))
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();
            if (extra.Option is not null)
                fight.LightExtraAttack(extra.Option.Id, extra.Target.Id);
        }
        // Monk: Flurry of Blows, else the Bonus Action Unarmed Strike.
        if (!fight.IsOver)
            fight.UseTacticalAbilities(pc, AbilityTacticPhase.Bonus, exclusive: true);
        if (!fight.IsOver && fight.CanExtendRage() is null)
            fight.ExtendRage();
    }

    /// <param name="preferred">A target whose expected damage counts a quarter more (monsters spreading their attacks).</param>
    /// <param name="tactics">On a map, how whoever plays weighs its plans.</param>
    private static Plan? BestPlan(Fight fight, Combatant attacker, IReadOnlyList<Combatant> targets, Combatant? preferred = null, MapTactics? tactics = null)
    {
        if (fight.Grid is not null)
            return BestGridPlan(fight, attacker, targets, preferred, tactics);
        Plan? best = null;
        bool canStillMove = fight.Speed(attacker) > 0;
        foreach (var target in targets)
        {
            int feet = fight.Distance(attacker, target);
            var closer = fight.NextStep(attacker, target);
            foreach (var option in OptionsOf(fight, attacker))
            {
                // From the current position.
                if (option.CanReach(feet))
                    Consider(new Plan(option, target, false, false, Weight(target) * fight.ExpectedDamage(attacker, option, target, feet)));

                // One step closer first (only before attacking: a Multiattack is not split around a move).
                if (!attacker.ActionUsed && canStillMove && closer is { } step && attacker.MovementLeft >= step.Cost && option.CanReach(step.Distance))
                    Consider(new Plan(option, target, true, false, Weight(target) * fight.ExpectedDamage(attacker, option, target, step.Distance)));

                // Nimble Escape: disengage as a Bonus Action and step back to shoot without Disadvantage (not companions: they stay with the party).
                if (attacker.IsEnemy && !attacker.ActionUsed && !option.Melee && feet <= Fight.Reach && !attacker.BonusActionUsed
                    && fight.CanDisengageAsBonus(attacker) && canStillMove
                    && fight.Field.Away(attacker, targets) is { } back && back.Distance > Fight.Reach && attacker.MovementLeft >= back.Cost)
                    Consider(new Plan(option, target, false, true, Weight(target) * fight.ExpectedDamage(attacker, option, target, back.Distance)));
            }
        }
        return best;

        double Weight(Combatant target) => preferred is not null && target == preferred && targets.Count > 1 ? 1.25 : 1;

        void Consider(Plan plan)
        {
            if (plan.Score <= 0)
                return;
            // Better score wins; on a tie, fewer moves, then the earlier plan.
            if (best is null || plan.Score > best.Score + 1e-9
                || (Math.Abs(plan.Score - best.Score) <= 1e-9 && Moves(plan) < Moves(best)))
                best = plan;
        }
    }

    /// <summary>
    /// Weapon attacks (for the player character, also those drawing a weapon put away into a free hand), plus the player
    /// character's attack cantrips while the action is unused.
    /// </summary>
    /// <param name="whole">Whatever is spent already: what the character can do, not what is left of the turn.</param>
    internal static IEnumerable<AttackOption> OptionsOf(Fight fight, Combatant attacker, bool whole = false)
    {
        // A Multiattack that limits an attack ("two Bite attacks"): spent ones are left out.
        var options = fight.AttacksOf(attacker).Where(o => !Fight.AttackSpent(attacker, o)).Concat(fight.DrawableAttacksOf(attacker));
        // Not with the action of Action Surge (no Magic action).
        if (attacker.IsPlayer && (whole || !attacker.ActionUsed && !attacker.SurgeUsed))
            options = options.Concat(fight.CombatSpells()
                .Where(s => s.Spell.IsCantrip && s.Spell.Effect is Definitions.SpellAttackEffect or Definitions.SpellRaysEffect { Beams: true })
                .Select(s => fight.SpellAttackOption(s)));
        return options;
    }

    /// <summary>The player character's best damaging single-target save cantrip from where they stand, if any.</summary>
    private static (string Spell, Combatant Target, double Score)? BestSaveCantrip(Fight fight, IReadOnlyList<Combatant> targets)
    {
        var best = fight.CombatSpells()
            .Where(s => s.Spell.IsCantrip && s.Spell.Effect is Definitions.SpellSaveEffect { Damage: not null })
            .SelectMany(s => targets.Select(t => (Spell: s.Spell.Id, Target: t, Score: fight.ExpectedSaveCantripDamage(s, t))))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .FirstOrDefault();
        return best.Spell is null ? null : best;
    }

    /// <summary>
    /// On a map, before the action: walks to where a spell worth casting does better than anything from here
    /// (<paramref name="toBeat"/>: the best attack or cantrip). Returns whether they moved.
    /// </summary>
    private static bool SeekSpell(Fight fight, Combatant pc, PartyTactics tactics, IReadOnlyList<Combatant> targets, double toBeat)
    {
        if (!fight.CombatSpells().Any(s => s.Spell.Effect is Definitions.SpellSaveEffect { Damage: not null } || !s.Spell.IsCantrip))
            return false;
        // A slot counts for as much as the choice below asks of it.
        double Casts() => Math.Max(BestSaveCantrip(fight, targets)?.Score ?? 0, SlotSpells(fight, targets)
            .Where(x => x.Score >= (x.Free ? 1 : HardPressed(pc, targets, toBeat) ? SlotSpellFactor : CalmSlotSpellFactor) * Math.Max(toBeat, 1))
            .Select(x => x.Score).FirstOrDefault());
        // Not for a trifle: one place is as good as another.
        return tactics.Seek(targets, 1.2 * Math.Max(toBeat, Casts()), Casts);
    }

    /// <summary>A spell slot is spent when the spell is expected to deal this many times the damage of the best attack or cantrip.</summary>
    public const double SlotSpellFactor = 1.5;

    /// <summary>The same when the character is not hard-pressed (<see cref="HardPressed"/>).</summary>
    public const double CalmSlotSpellFactor = 4;

    /// <summary>Enemies with this many times the damage of the best attack or cantrip in Hit Points make a hard spot.</summary>
    public const double ToughEnemiesFactor = 8;

    /// <summary>
    /// A hard spot, where spell slots are worth spending: the character is Bloodied, three enemies or more stand, or the
    /// enemies have Hit Points for many turns of attacks or cantrips (a giant, a dragon; not a lone goblin).
    /// </summary>
    private static bool HardPressed(Combatant pc, IReadOnlyList<Combatant> targets, double toBeat) =>
        pc.Bloodied || targets.Count >= 3 || targets.Sum(e => e.HitPoints) >= ToughEnemiesFactor * Math.Max(toBeat, 1);

    /// <summary>The damaging spells of the turn by decreasing damage; <c>Free</c> when the cast would spend no spell slot.</summary>
    private static IEnumerable<(string Spell, Combatant? Target, double Score, bool Free)> SlotSpells(Fight fight, IReadOnlyList<Combatant> targets) =>
        fight.CombatSpells()
            .Where(s => !s.Spell.IsCantrip)
            .SelectMany(s => targets.Select(t => (Spell: s.Spell, Target: t, Score: fight.ExpectedSpellDamage(s, t),
                Free: fight.PlanCast(s.Spell.Id, Fight.NeedsTarget(s.Spell) ? t.Id : null)?.Cost is Magic.CastCost.FreeCast or Magic.CastCost.AtWill)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Spell.Level)
            .Select(x => (x.Spell.Id, Fight.NeedsTarget(x.Spell) ? x.Target : (Combatant?)null, x.Score, x.Free));

    private static int Moves(Plan plan) => (plan.Approach ? 1 : 0) + (plan.Disengage ? 1 : 0);

    private static void Execute(Fight fight, Combatant attacker, Plan plan)
    {
        if (plan.To is { } square)
        {
            if (plan.Disengage)
                fight.Disengage(bonusAction: true);
            fight.MoveTo(square);
        }
        else if (plan.Disengage)
        {
            fight.Disengage(bonusAction: true);
            fight.Retreat();
        }
        else if (plan.Approach)
        {
            fight.Approach(plan.Target.Id);
        }
        // A reaction on the way (an Opportunity Attack that Stuns…) may leave it Incapacitated: its turn ends there.
        if (fight.IsOver || attacker.IsDown || attacker.Incapacitated || plan.Target.Dead)
            return;
        if (fight.CheckAttack(attacker, plan.Option, plan.Target) is not null)
            return;
        if (plan.Option.SpellId is { } spell)
        {
            if (fight.CanCast(spell, plan.Target.Id) is null)
                fight.CastSpell(spell, plan.Target.Id);
            else
                attacker.ActionUsed = true; // cannot cast after all: the turn's action is given up rather than loop
            return;
        }
        // An option of a weapon put away: drawn with the attack.
        bool draw = attacker.IsPlayer && plan.Option.ItemId is not null && fight.AttacksOf(attacker).All(o => o.Id != plan.Option.Id);
        fight.Attack(plan.Option.Id, plan.Target.Id, draw ? plan.Option.ItemId : null);
    }

    /// <summary>Moves toward <paramref name="toward"/> with the movement left, without dashing.</summary>
    private static void MoveCloser(Fight fight, Combatant mover, Combatant toward)
    {
        while (fight.Speed(mover) > 0 && !fight.IsOver && !mover.IsDown && fight.NextStep(mover, toward) is { } step && mover.MovementLeft >= step.Cost)
            fight.Approach(toward.Id);
    }

    /// <summary>No attack possible this turn: move as close as possible, with the Dash action if needed.</summary>
    private static void MoveCloserOrDash(Fight fight, Combatant mover, Combatant toward)
    {
        if (fight.Speed(mover) == 0)
            return;
        bool dashed = false;
        while (!fight.IsOver && !mover.IsDown && fight.NextStep(mover, toward) is { } step)
        {
            if (mover.MovementLeft >= step.Cost)
            {
                fight.Approach(toward.Id);
                continue;
            }
            if (dashed)
                break;
            // Cunning Action: dash as a Bonus Action, keeping the action to attack once there.
            if (mover.IsPlayer && fight.HasCunningAction && !mover.BonusActionUsed)
                fight.Dash(bonusAction: true);
            else if (mover.ActionUsed)
                break;
            else
                fight.Dash();
            dashed = true;
        }
        if (!mover.ActionUsed && !fight.IsOver && !mover.IsDown)
        {
            // Arrived without attacking (e.g. after a Dash that was not needed): attack if possible now.
            var targets = mover.OnPartySide ? fight.Enemies.Where(e => !e.Dead && !Fight.Hidden(e)).ToList() : fight.PartySide.Where(p => !p.IsDown && !Fight.Hidden(p) && p.SwallowedBy is null).ToList();
            var plan = targets.SelectMany(t => fight.AttacksOf(mover).Where(o => fight.CheckAttack(mover, o, t) is null)
                .Select(o => new Plan(o, t, false, false, fight.ExpectedDamage(mover, o, t, fight.Distance(mover, t)))))
                .Where(p => p.Score > 0)
                .OrderByDescending(p => p.Score)
                .FirstOrDefault();
            if (plan is not null)
                fight.Attack(plan.Option.Id, plan.Target.Id);
            else if (!mover.IsPlayer)
                fight.Dodge();
        }
    }

    /// <summary>Plays automatically until the end of the fight (both sides heuristic): for simulations and tests.</summary>
    public static void AutoResolve(Fight fight)
    {
        while (!fight.IsOver)
            PlayPlayerTurn(fight);
    }

    // ───────────── Legendary Actions ─────────────

    /// <summary>A Legendary Action chosen for <see cref="Fight.TakeLegendaryAction"/>: the option and whom it targets.</summary>
    internal readonly record struct LegendaryPlan(Definitions.LegendaryAction Option, Combatant Target, double Score);

    /// <summary>
    /// A monster's most useful Legendary Action right now (expected damage of an attack or a move, the value of Consume
    /// Memories' heal, Temporary Hit Points or healing not already covered), or null when nothing is worth it: no target in
    /// reach, a save action's own target restriction unmet (Charmed or Grappled), or a heal that would add nothing.
    /// An option already taken this round (<see cref="Definitions.LegendaryAction.OncePerRound"/>) is skipped.
    /// Ties keep the first option in the stat block's order.
    /// </summary>
    internal static LegendaryPlan? BestLegendaryAction(Fight fight, Combatant monster)
    {
        LegendaryPlan? best = null;
        void Consider(Definitions.LegendaryAction option, Combatant target, double score)
        {
            if (score > 0 && (best is null || score > best.Value.Score + 1e-9))
                best = new LegendaryPlan(option, target, score);
        }

        foreach (var option in monster.Monster!.LegendaryActions!.Options)
        {
            if (option.OncePerRound && fight.LegendaryOptionSpent(monster, option))
                continue;
            switch (option)
            {
                case Definitions.AttackLegendaryAction attack when fight.AttacksOf(monster).FirstOrDefault(o => o.Id == attack.AttackId) is { } atkOption:
                    foreach (var target in fight.Opponents(monster).Where(o => !o.IsDown && !Fight.Hidden(o) && o.SwallowedBy is null))
                    {
                        int feet = fight.Distance(monster, target);
                        if (atkOption.CanReach(feet))
                            Consider(option, target, fight.ExpectedDamage(monster, atkOption, target, feet));
                    }
                    break;
                case Definitions.SaveAttackLegendaryAction save when monster.Monster.SaveAttacks.FirstOrDefault(a => a.Id == save.SaveAttackId) is { } saveAction:
                {
                    double heal = save.Heal is { } healDice ? AttackOption.Average(DiceExpression.Parse(healDice)) : 0;
                    foreach (var target in fight.SaveAttackTargets(monster, saveAction))
                        Consider(option, target, fight.ExpectedSaveAttack(monster, saveAction, target) + heal);
                    break;
                }
                // The tactic only ever targets the monster itself: picking an ally would need its own value heuristic,
                // not worth building before a monster actually uses it on one.
                case Definitions.HealLegendaryAction heal when HealScore(monster, heal) is > 0 and var score:
                    Consider(option, monster, score);
                    break;
                case Definitions.MoveLegendaryAction move when fight.AttacksOf(monster).FirstOrDefault(o => o.Id == move.AttackId) is { } atkOption:
                {
                    int feet = move.Feet ?? fight.Speed(monster) / 2;
                    foreach (var target in fight.Opponents(monster).Where(o => !o.IsDown && !Fight.Hidden(o) && o.SwallowedBy is null))
                    {
                        var range = fight.CloserWithin(monster, target, feet, atkOption);
                        if (atkOption.CanReach(range))
                            Consider(option, target, fight.ExpectedDamage(monster, atkOption, target, range));
                    }
                    break;
                }
            }
        }
        return best;
    }

    /// <summary>
    /// The value of a heal-only Legendary Action used on the monster itself: missing Hit Points regained (at most), plus
    /// Temporary Hit Points that raise what it already has (the unicorn's Shimmering Shield).
    /// </summary>
    private static double HealScore(Combatant monster, Definitions.HealLegendaryAction heal)
    {
        double score = 0;
        if (heal.Heal is { } healDice && monster.HitPoints < monster.MaxHitPoints)
            score += Math.Min(AttackOption.Average(DiceExpression.Parse(healDice)), monster.MaxHitPoints - monster.HitPoints);
        if (heal.TemporaryHitPoints is { } tempDice && AttackOption.Average(DiceExpression.Parse(tempDice)) is var tempAverage && tempAverage > monster.TemporaryHitPoints)
            score += tempAverage - monster.TemporaryHitPoints;
        return score;
    }
}
