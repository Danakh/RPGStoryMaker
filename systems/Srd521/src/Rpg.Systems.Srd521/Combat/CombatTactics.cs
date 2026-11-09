namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Deterministic heuristic tactics (no LLM): monsters, and the player character in automatic mode.
/// Every decision maximizes the expected damage (hit chance × average damage) of the turn; ties keep the simplest plan
/// (no movement), then the first target or attack in order. The same situation always gives the same decisions.
/// </summary>
public static class CombatTactics
{
    /// <summary>A planned attack: from where (current band, or after one step closer), with what, against whom.</summary>
    private sealed record Plan(AttackOption Option, Combatant Target, bool Approach, bool Disengage, double Score);

    public static void PlayMonsterTurn(Fight fight, Combatant monster)
    {
        var player = fight.Player;
        // A downed player character is no longer a threat: monsters stop attacking (solo play), the death saves decide.
        if (player.IsDown)
            return;

        for (int guard = 0; guard < 10 && !fight.IsOver && !monster.IsDown && !player.IsDown && (!monster.ActionUsed || monster.AttacksLeft > 0); guard++)
        {
            var plan = BestPlan(fight, monster, [player]);
            if (plan is null)
            {
                MoveCloserOrDash(fight, monster, player);
                return;
            }
            Execute(fight, monster, plan);
        }
    }

    /// <summary>
    /// Automatic mode of the player character (simulations, tests): Second Wind when Bloodied, Turn Undead against several
    /// Undead, best attack (setting down a held light or putting away the weapon in hand for a better one drawn with the
    /// attack) or damaging save cantrip, Action Surge for a second one, Light extra attack.
    /// </summary>
    public static void PlayPlayerTurn(Fight fight)
    {
        AttackAsBestAsPossible(fight);
        if (!fight.IsOver && !fight.Player.IsDown && fight.RemainingActionSurges > 0 && fight.Player.ActionUsed && fight.Player.AttacksLeft == 0
            && fight.Enemies.Any(e => !e.Dead))
        {
            fight.ActionSurge();
            AttackAsBestAsPossible(fight);
        }
        LightExtraAttackAndEnd(fight);
    }

    private static Definitions.GearDefinition? HealingPotion(Fight fight)
    {
        int missing = fight.Player.MaxHitPoints - fight.Player.HitPoints;
        var potions = fight.CarriedConsumables.Select(c => c.Item)
            .Where(i => i.Use is Definitions.HealItemUse && fight.CanUseItem(i.Id) is null)
            .Select(i => (Item: i, Average: AttackOption.Average(Rpg.Core.Dice.DiceExpression.Parse(((Definitions.HealItemUse)i.Use!).Dice))))
            .OrderBy(p => p.Average).ToList();
        return potions.LastOrDefault(p => p.Average <= missing).Item ?? potions.FirstOrDefault().Item;
    }

    private static void AttackAsBestAsPossible(Fight fight)
    {
        var pc = fight.Player;
        // Monk: Stunning Strike while Focus Points remain for Flurry of Blows too.
        if (fight.RemainingFocus > 1 && fight.CanStunningStrike() is null && fight.Enemies.Any(e => !e.Dead && e.Range == CombatRange.Melee))
            fight.StunningStrike();
        // Ranger: Hunter's Mark on the nearest enemy (Bonus Action).
        if (!pc.BonusActionUsed && !fight.HasEffect("hunters-mark")
            && fight.Enemies.Where(e => !e.Dead).OrderBy(e => e.Range).ThenBy(e => e.HitPoints).FirstOrDefault() is { } prey
            && fight.CombatSpells().Any(s => s.Spell.Id == "hunters-mark") && fight.CanCast("hunters-mark", prey.Id) is null)
            fight.CastSpell("hunters-mark", prey.Id);
        // Barbarian: Rage first, then Reckless Attack while not Bloodied.
        if (fight.CanRage() is null)
            fight.Rage();
        if (!pc.Bloodied && fight.CanRecklessAttack() is null && fight.Enemies.Any(e => !e.Dead && e.Range != CombatRange.Far))
            fight.RecklessAttack();
        if (pc.Bloodied && !pc.BonusActionUsed && fight.RemainingSecondWinds > 0)
            fight.SecondWind();
        if (pc.Bloodied && fight.CanLayOnHands() is null)
            fight.LayOnHands();
        // A healing potion (Bonus Action) with a third of the Hit Points or less: the strongest one that heals no more
        // than what is missing, else the weakest.
        if (pc.HitPoints <= pc.MaxHitPoints / 3 && !pc.BonusActionUsed && HealingPotion(fight) is { } potion)
            fight.UseItem(potion.Id);
        if (fight.CanSacredWeapon() is null && fight.Enemies.Any(e => !e.Dead && e.Range == CombatRange.Melee))
            fight.SacredWeapon();
        // Healing Word (Bonus Action) when Bloodied, else Mass Healing Word.
        if (pc.Bloodied && !pc.BonusActionUsed
            && fight.CombatSpells().Where(s => s.Spell.Id is "healing-word" or "mass-healing-word").OrderBy(s => s.Spell.Level)
                .FirstOrDefault(s => fight.CanCast(s.Spell.Id, null) is null) is { } word)
            fight.CastSpell(word.Spell.Id);
        // The Spiritual Weapon attacks again (Bonus Action).
        if (fight.CanSpiritualWeapon(null) is null)
            fight.SpiritualWeapon();
        if (fight.IsOver)
            return;
        // Channel Divinity: turn the Undead nearby when Bloodied or facing several of them; when Bloodied, else Preserve Life
        // when it heals more than Divine Spark would.
        bool undeadPack = fight.Enemies.Count(e => !e.Dead && e.TurnedUntilRound == 0 && e.Range != CombatRange.Far
            && e.Monster?.IsOfType("Undead") == true) >= 2;
        if ((pc.Bloodied || undeadPack) && fight.CanTurnUndead() is null)
            fight.TurnUndead();
        else if (pc.Bloodied && fight.CanPreserveLife() is null && pc.MaxHitPoints / 2 - pc.HitPoints > 5 + fight.Stats().AbilityModifier(Abilities.Ability.Wisdom))
            fight.PreserveLife();
        else if (pc.Bloodied && fight.CanDivineSpark(null) is null)
            fight.DivineSpark(null);
        // Vampiric Touch again on an enemy in melee (Magic action).
        if (!fight.IsOver && fight.CanVampiricTouch(null) is null)
            fight.VampiricTouch();

        for (int guard = 0; guard < 10 && !fight.IsOver && (!pc.ActionUsed || pc.AttacksLeft > 0); guard++)
        {
            var targets = fight.Enemies.Where(e => !e.Dead).OrderBy(e => e.Range).ThenBy(e => e.HitPoints).ToList();
            var plan = BestPlan(fight, pc, targets);
            // A damaging save cantrip (Sacred Flame…): what freeing a hand must beat too.
            var cantrip = !pc.ActionUsed && !pc.SurgeUsed ? BestSaveCantrip(fight, targets) : null;
            double toBeat = Math.Max(plan?.Score ?? 0, cantrip?.Score ?? 0);
            // Setting down a held light source (free, it keeps lighting) when the freed hand lets a better weapon be drawn
            // with the attack (a lamp and a shield leave no hand for the mace).
            if (fight.CanDrop)
                foreach (var light in fight.HeldLights)
                {
                    var freed = fight.IfDropped(light.Id, () => BestPlan(fight, pc, targets));
                    if (freed is not null && freed.Score > toBeat + 1e-9)
                    {
                        fight.Drop(light.Id);
                        plan = BestPlan(fight, pc, targets);
                        break;
                    }
                }
            // Putting away a weapon in hand (a manipulation) when a weapon then drawn with the attack does better
            // (the bow against far enemies…).
            if (fight.WeaponHandlingCost == HandlingCost.Manipulation)
                foreach (var weapon in fight.WeaponsInHand)
                {
                    var freed = fight.IfStowed(weapon.Id, () => BestPlan(fight, pc, targets));
                    if (freed is not null && freed.Score > toBeat + 1e-9)
                    {
                        fight.Stow(weapon.Id);
                        plan = BestPlan(fight, pc, targets);
                        break;
                    }
                }
            // Steady Aim before an attack made without moving (Advantage, hence Sneak Attack).
            if (plan is { Approach: false, Disengage: false, Option.SpellId: null } && fight.CanSteadyAim() is null)
                fight.SteadyAim();
            // The cantrip when it does better than any attack.
            if (cantrip is { } spell && (plan is null || spell.Score > plan.Score + 1e-9))
            {
                fight.CastSpell(spell.Spell, spell.Target.Id);
                continue;
            }
            if (plan is null)
            {
                var nearest = targets.First();
                MoveCloserOrDash(fight, pc, nearest);
                break;
            }
            Execute(fight, pc, plan);
        }

        // Haste: one more weapon attack without moving.
        if (!fight.IsOver && fight.CanUseHasteAction)
        {
            var extra = fight.Enemies.Where(e => !e.Dead)
                .SelectMany(target => fight.AttacksOf(pc).Where(o => fight.CheckAttack(pc, o, target) is null)
                    .Select(o => (Option: o, Target: target, Score: fight.ExpectedDamage(pc, o, target, Fight.RangeBetween(pc, target)))))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();
            if (extra.Option is not null)
                fight.Attack(extra.Option.Id, extra.Target.Id);
        }
    }

    private static void LightExtraAttackAndEnd(Fight fight)
    {
        var pc = fight.Player;
        if (!fight.IsOver && pc.LightAttackItemId is not null)
        {
            var extra = fight.Enemies.Where(e => !e.Dead)
                .SelectMany(target => fight.AttacksOf(pc)
                    .Where(o => fight.CanLightExtraAttack(pc, o) is null && fight.CheckAttack(pc, o, target) is null)
                    .Select(o => (Option: o, Target: target, Score: fight.ExpectedDamage(pc, o, target, Fight.RangeBetween(pc, target)))))
                .OrderByDescending(x => x.Score)
                .FirstOrDefault();
            if (extra.Option is not null)
                fight.LightExtraAttack(extra.Option.Id, extra.Target.Id);
        }
        // Monk: Flurry of Blows, else the Bonus Action Unarmed Strike.
        if (!fight.IsOver && fight.CanFlurryOfBlows() is null)
            fight.FlurryOfBlows();
        else if (!fight.IsOver && fight.CanBonusUnarmedStrike() is null)
            fight.BonusUnarmedStrike();
        if (!fight.IsOver && fight.CanExtendRage() is null)
            fight.ExtendRage();
        if (!fight.IsOver)
            fight.EndTurn();
    }

    private static Plan? BestPlan(Fight fight, Combatant attacker, IReadOnlyList<Combatant> targets)
    {
        Plan? best = null;
        bool canStillMove = fight.Speed(attacker) > 0;
        foreach (var target in targets)
        {
            var range = Fight.RangeBetween(attacker, target);
            foreach (var option in OptionsOf(fight, attacker))
            {
                // From the current position.
                if (option.CanReach(range))
                    Consider(new Plan(option, target, false, false, fight.ExpectedDamage(attacker, option, target, range)));

                // One step closer first (only before attacking: a Multiattack is not split around a move).
                if (!attacker.ActionUsed && canStillMove && range != CombatRange.Melee
                    && attacker.MovementLeft >= CombatRanges.StepCost(range, range - 1) && option.CanReach(range - 1))
                    Consider(new Plan(option, target, true, false, fight.ExpectedDamage(attacker, option, target, range - 1)));

                // Nimble Escape: disengage as a Bonus Action and step back to shoot without Disadvantage.
                if (!attacker.ActionUsed && !option.Melee && range == CombatRange.Melee && !attacker.BonusActionUsed
                    && fight.CanDisengageAsBonus(attacker) && canStillMove
                    && attacker.MovementLeft >= CombatRanges.StepCost(CombatRange.Melee, CombatRange.Near))
                    Consider(new Plan(option, target, false, true, fight.ExpectedDamage(attacker, option, target, CombatRange.Near)));
            }
        }
        return best;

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
    private static IEnumerable<AttackOption> OptionsOf(Fight fight, Combatant attacker)
    {
        var options = fight.AttacksOf(attacker).Concat(fight.DrawableAttacksOf(attacker));
        // Not with the action of Action Surge (no Magic action).
        if (attacker.IsPlayer && !attacker.ActionUsed && !attacker.SurgeUsed)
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

    private static int Moves(Plan plan) => (plan.Approach ? 1 : 0) + (plan.Disengage ? 1 : 0);

    private static void Execute(Fight fight, Combatant attacker, Plan plan)
    {
        if (plan.Disengage)
        {
            fight.Disengage(bonusAction: true);
            fight.Retreat();
        }
        else if (plan.Approach)
        {
            fight.Approach(attacker.IsPlayer ? plan.Target.Id : null);
        }
        if (fight.IsOver || attacker.IsDown || plan.Target.Dead)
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

    /// <summary>No attack possible this turn: move as close as possible, with the Dash action if needed.</summary>
    private static void MoveCloserOrDash(Fight fight, Combatant mover, Combatant toward)
    {
        if (fight.Speed(mover) == 0)
            return;
        bool dashed = false;
        while (Fight.RangeBetween(mover, toward) != CombatRange.Melee && !fight.IsOver && !mover.IsDown)
        {
            var range = Fight.RangeBetween(mover, toward);
            if (mover.MovementLeft >= CombatRanges.StepCost(range, range - 1))
            {
                fight.Approach(mover.IsPlayer ? toward.Id : null);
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
            var targets = mover.IsPlayer ? fight.Enemies.Where(e => !e.Dead).ToList() : [fight.Player];
            var plan = targets.SelectMany(t => fight.AttacksOf(mover).Where(o => fight.CheckAttack(mover, o, t) is null)
                .Select(o => new Plan(o, t, false, false, fight.ExpectedDamage(mover, o, t, Fight.RangeBetween(mover, t)))))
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
}
