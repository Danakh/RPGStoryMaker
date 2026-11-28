using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Monk features in fights: the Bonus Action Unarmed Strike of Martial Arts, Focus Points (Flurry of Blows, Patient Defense,
/// Step of the Wind), Uncanny Metabolism, Deflect Attacks, Stunning Strike and the Open Hand Technique.
/// </summary>
public sealed partial class Fight
{
    /// <summary>Open Hand Technique effects: Addle (no Opportunity Attacks), Push (Strength save or pushed away), Topple (Dexterity save or Prone).</summary>
    public static IReadOnlyList<(string Id, LocalizedText Name)> OpenHandEffects { get; } =
        [("topple", new("Renversement", "Topple")), ("push", new("Bourrade", "Push")), ("addle", new("Hésitation", "Addle"))];

    /// <summary>Focus Points left, 0 without the feature.</summary>
    public int RemainingFocus => Stats().Focus is { } focus ? Stats().RemainingUses(focus) : 0;

    private int MonkDc() => 8 + Stats().AbilityModifier(Ability.Wisdom) + Stats().ProficiencyBonus;

    private AttackOption UnarmedStrike() => AttacksOf(Actor).First(o => o.Id == AttackOptions.UnarmedStrikeId);

    private (Combatant Pc, Combatant Target) PrepareBonusStrike(string? targetId, bool flurry)
    {
        EnsureCanAct();
        var pc = Current;
        var stats = Stats();
        if (!pc.IsPlayer || !stats.MartialArtsActive)
            throw new LocalizedException("Arts martiaux indisponibles (sans armure ni bouclier).", "Martial Arts unavailable (no armor nor Shield).");
        if (pc.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        if (flurry && RemainingFocus == 0)
            throw new LocalizedException("Plus de point de Credo (repos nécessaire).", "No Focus Point left (rest needed).");
        var target = targetId is null ? Enemies.Where(e => !e.Dead && RangeOf(e) == CombatRange.Melee).OrderBy(e => e.HitPoints).FirstOrDefault() : Find(targetId);
        if (target is null || target.Dead || target.IsPlayer)
            throw new LocalizedException("Aucun adversaire au contact.", "No enemy in melee.");
        if (CheckAttack(pc, UnarmedStrike(), target) is { } error)
            throw new LocalizedException(error);
        return (pc, target);
    }

    /// <summary>Null when the Bonus Action Unarmed Strike of Martial Arts can hit <paramref name="targetId"/> (or an enemy in melee) now.</summary>
    public LocalizedText? CanBonusUnarmedStrike(string? targetId = null) => Try(() => PrepareBonusStrike(targetId, flurry: false));

    /// <summary>Martial Arts: an Unarmed Strike as a Bonus Action.</summary>
    public void BonusUnarmedStrike(string? targetId = null)
    {
        var (pc, target) = PrepareBonusStrike(targetId, flurry: false);
        pc.BonusActionUsed = true;
        ResolveAttack(pc, UnarmedStrike(), target, AttackKind.BonusUnarmed);
        CheckOutcome();
    }

    /// <summary>Null when Flurry of Blows can be used now (1 Focus Point, Bonus Action).</summary>
    public LocalizedText? CanFlurryOfBlows(string? targetId = null) => Try(() => PrepareBonusStrike(targetId, flurry: true));

    /// <summary>Flurry of Blows (1 Focus Point, Bonus Action): two Unarmed Strikes; with the Open Hand Technique, <paramref name="effect"/> on each hit.</summary>
    public void FlurryOfBlows(string? targetId = null, string? effect = null)
    {
        var (pc, target) = PrepareBonusStrike(targetId, flurry: true);
        if (effect is not null && OpenHandEffects.All(e => e.Id != effect))
            throw new LocalizedException($"Effet inconnu : « {effect} » (renversement, bourrade, hésitation).", $"Unknown effect: \"{effect}\" (topple, push, addle).");
        pc.BonusActionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.FocusId);
        Say(LocalizedText.Create(l => l.Pick($"{pc.Name[l]} — Déluge de coups (1 point de Credo).", $"{pc.Name[l]} — Flurry of Blows (1 Focus Point).")));
        pc.OpenHandEffect = effect ?? "topple";
        int strikes = Stats().HeightenedFocusSource is null ? 2 : 3;
        for (int i = 0; i < strikes && !IsOver && !pc.IsDown; i++)
        {
            if (target.Dead && Enemies.Where(e => !e.Dead && RangeOf(e) == CombatRange.Melee).OrderBy(e => e.HitPoints).FirstOrDefault() is not { } next)
                break;
            else if (target.Dead)
                target = Enemies.Where(e => !e.Dead && RangeOf(e) == CombatRange.Melee).OrderBy(e => e.HitPoints).First();
            ResolveAttack(pc, UnarmedStrike(), target, AttackKind.Flurry);
        }
        pc.OpenHandEffect = null;
        FleetStep(pc);
        CheckOutcome();
    }

    /// <summary>Null when Patient Defense (or Step of the Wind) can be used now; with <paramref name="focus"/>, 1 Focus Point is needed.</summary>
    public LocalizedText? CanMonkMove(bool focus) => Try(() =>
    {
        EnsureCanAct();
        if (!Current.IsPlayer || Stats().Focus is null)
            throw new LocalizedException("Aptitude Credo du Moine absente.", "No Monk’s Focus feature.");
        if (Current.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        if (focus && RemainingFocus == 0)
            throw new LocalizedException("Plus de point de Credo (repos nécessaire).", "No Focus Point left (rest needed).");
    });

    /// <summary>Patient Defense: Disengage as a Bonus Action; with 1 Focus Point, Disengage and Dodge.</summary>
    public void PatientDefense(bool focus)
    {
        if (CanMonkMove(focus) is { } error)
            throw new LocalizedException(error);
        var c = Current;
        c.BonusActionUsed = true;
        c.Disengaged = true;
        if (focus)
        {
            ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.FocusId);
            c.Dodging = true;
            // Heightened Focus: Temporary Hit Points equal to two rolls of the Martial Arts die.
            if (Stats().HeightenedFocusSource is { } heightened)
            {
                var die = Stats().MartialArtsDie ?? "1d6";
                var (temp, text) = RollDamage(Rpg.Core.Dice.DiceExpression.Parse($"{die}+{die}"), critical: false, greatWeapon: false);
                if (temp > c.TemporaryHitPoints)
                    c.TemporaryHitPoints = temp;
                Say(LocalizedText.Create(l => l.Pick($"  {heightened[l]} : {temp} points de vie temporaires ({text}).", $"  {heightened[l]}: {temp} Temporary Hit Points ({text}).")));
            }
        }
        Say(LocalizedText.Create(l => focus
            ? l.Pick($"{c.Name[l]} — Patience défensive (1 point de Credo) : Désengagement et Esquive.", $"{c.Name[l]} — Patient Defense (1 Focus Point): Disengage and Dodge.")
            : l.Pick($"{c.Name[l]} — Patience défensive : Désengagement.", $"{c.Name[l]} — Patient Defense: Disengage.")));
        FleetStep(c);
    }

    /// <summary>Step of the Wind: Dash as a Bonus Action; with 1 Focus Point, Disengage and Dash.</summary>
    public void StepOfTheWind(bool focus)
    {
        if (CanMonkMove(focus) is { } error)
            throw new LocalizedException(error);
        var c = Current;
        c.BonusActionUsed = true;
        c.MovementLeft += Speed(c);
        if (focus)
        {
            ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.FocusId);
            c.Disengaged = true;
        }
        Say(LocalizedText.Create(l => focus
            ? l.Pick($"{c.Name[l]} — Porté par le vent (1 point de Credo) : Désengagement et Pointe.", $"{c.Name[l]} — Step of the Wind (1 Focus Point): Disengage and Dash.")
            : l.Pick($"{c.Name[l]} — Porté par le vent : Pointe.", $"{c.Name[l]} — Step of the Wind: Dash.")));
    }

    /// <summary>Uncanny Metabolism: when the fight starts, if Focus Points are spent or Hit Points missing. Returns whether it fired (Perfect Focus only acts when it didn't).</summary>
    private bool UncannyMetabolism()
    {
        var stats = Stats();
        if (stats.UncannyMetabolism is not { } feature || stats.RemainingUses(feature) == 0 || stats.Focus is not { } focus)
            return false;
        if (stats.RemainingUses(focus) == focus.Maximum && Actor.HitPoints >= Actor.MaxHitPoints)
            return false;
        var expended = new Dictionary<string, int>(ActorSheet.ExpendedUses);
        expended.Remove(focus.Id);
        ActorSheet = (ActorSheet with { ExpendedUses = expended }).WithExpendedUse(feature.Id);
        var (roll, text) = RollDamage(DiceExpression.Parse(stats.MartialArtsDie ?? "1d6"), critical: false, greatWeapon: false);
        int monk = Stats().ClassLevel("monk");
        int healed = Heal(Actor, roll + monk);
        Say(LocalizedText.Create(l => l.Pick($"{Actor.Name[l]} — {feature.Name[l]} : tous les points de Credo regagnés, {text} + {monk} → +{healed} PV ({Actor.HitPoints}/{Actor.MaxHitPoints}).",
            $"{Actor.Name[l]} — {feature.Name[l]}: every Focus Point regained, {text} + {monk} → +{healed} HP ({Actor.HitPoints}/{Actor.MaxHitPoints}).")));
        return true;
    }

    /// <summary>
    /// Deflect Attacks (Reaction): the damage of a hit dealing Bludgeoning, Piercing or Slashing damage is reduced; at 0, 1
    /// Focus Point redirects it. Deflect Energy (level 13) lets it work against any damage type.
    /// </summary>
    private int DeflectAttacks(Combatant attacker, AttackOption option, Combatant target, int total, List<LocalizedText> parts)
    {
        if (!target.IsPlayer || attacker.IsPlayer || total <= 0 || target.ReactionUsed || target.Incapacitated
            || (Stats().DeflectEnergySource is null
                && option.DamageType is not (Definitions.DamageType.Bludgeoning or Definitions.DamageType.Piercing or Definitions.DamageType.Slashing))
            || Stats().DeflectAttacksSource is not { } deflect)
            return total;
        target.ReactionUsed = true;
        int roll = _random.NextInt(1, 10);
        int monkLevel = Stats().ClassLevel("monk");
        int reduction = roll + Stats().AbilityModifier(Ability.Dexterity) + monkLevel;
        parts.Add(LocalizedText.Create(l => $"− {deflect[l]} 1d10 [{roll}] + {Stats().AbilityModifier(Ability.Dexterity)} + {monkLevel}"));
        total = Math.Max(0, total - reduction);
        if (total == 0 && RemainingFocus > 0 && !attacker.Dead)
            _pendingRedirect = (attacker, option.DamageType);
        return total;
    }

    /// <summary>
    /// Gloves of Missile Snaring (Reaction, a free hand): the damage of a hit by a Ranged or Thrown weapon is reduced by 1d10 +
    /// the Dexterity modifier.
    /// </summary>
    private int SnareMissile(Combatant attacker, AttackOption option, Combatant target, int total, List<LocalizedText> parts)
    {
        if (!target.IsPlayer || attacker.OnPartySide || total <= 0 || target.ReactionUsed || target.Incapacitated || option.Melee || option.SpellId is not null
            || StatsOf(target) is not { MissileSnaringSource: { } gloves } stats || Equipment.FreeHands(target.Sheet, _catalog) == 0)
            return total;
        target.ReactionUsed = true;
        int roll = _random.NextInt(1, 10);
        int dex = stats.AbilityModifier(Ability.Dexterity);
        parts.Add(LocalizedText.Create(l => $"− {gloves[l]} 1d10 [{roll}] {RulesText.Signed(dex)}"));
        return Math.Max(0, total - Math.Max(0, roll + dex));
    }

    private (Combatant Attacker, Definitions.DamageType Type)? _pendingRedirect;

    /// <summary>Deflect Attacks reduced the damage to 0: 1 Focus Point redirects the force to the attacker (Dexterity save).</summary>
    private void Redirect()
    {
        if (_pendingRedirect is not var (attacker, type) || attacker.Dead || IsOver)
        {
            _pendingRedirect = null;
            return;
        }
        _pendingRedirect = null;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.FocusId);
        var save = RollSave(attacker, Ability.Dexterity, MonkDc(), null);
        Say(LocalizedText.Create(l => l.Pick("  Déviation d’assaut (1 point de Credo) : ", "  Deflect Attacks (1 Focus Point): ") + D20TestText.Describe(save, SaveLabel(attacker, Ability.Dexterity))[l]));
        if (save.Success == true)
            return;
        var die = Stats().MartialArtsDie ?? "1d6";
        var (value, text) = RollDamage(DiceExpression.Parse($"{die}+{die}"), critical: false, greatWeapon: false);
        int dex = Stats().AbilityModifier(Ability.Dexterity);
        Damage(Actor, UnarmedStrike() with { DamageType = type }, attacker, Math.Max(0, value + dex), type, critical: false,
            LocalizedText.Create(l => $"{text} {RulesText.Signed(dex)}"));
    }

    /// <summary>Null when Stunning Strike can be readied for the next Monk hit of this turn.</summary>
    public LocalizedText? CanStunningStrike() => Try(() =>
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().StunningStrikeSource is null)
            throw new LocalizedException("Aptitude Frappe étourdissante absente.", "No Stunning Strike feature.");
        if (c.StunPending || c.StunTurn == _turnCounter)
            throw new LocalizedException("Frappe étourdissante est déjà prête ou utilisée à ce tour.", "Stunning Strike is already readied or used this turn.");
        if (RemainingFocus == 0)
            throw new LocalizedException("Plus de point de Credo (repos nécessaire).", "No Focus Point left (rest needed).");
    });

    /// <summary>Stunning Strike: readied for the next hit with a Monk weapon or an Unarmed Strike this turn (1 Focus Point when it hits).</summary>
    public void StunningStrike()
    {
        if (CanStunningStrike() is { } error)
            throw new LocalizedException(error);
        var c = Current;
        c.StunPending = true;
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} prépare une Frappe étourdissante (au prochain coup qui touche, 1 point de Credo).",
            $"{c.Name[l]} readies a Stunning Strike (on the next hit, 1 Focus Point).")));
    }

    /// <summary>After a hit of the player character: Stunning Strike (Monk weapon or Unarmed Strike), Open Hand Technique (Flurry of Blows).</summary>
    private void MonkOnHit(Combatant pc, AttackOption option, Combatant target, AttackKind kind)
    {
        bool monkHit = option.MonkWeapon || (option.Id == AttackOptions.UnarmedStrikeId && Stats().MartialArtsActive);
        if (pc.StunPending && monkHit && !target.Dead && RemainingFocus > 0 && pc.StunTurn != _turnCounter)
        {
            pc.StunPending = false;
            pc.StunTurn = _turnCounter;
            ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.FocusId);
            var save = RollSave(target, Ability.Constitution, MonkDc(), Condition.Stunned);
            Say(LocalizedText.Create(l => l.Pick("  Frappe étourdissante (1 point de Credo) : ", "  Stunning Strike (1 Focus Point): ") + D20TestText.Describe(save, SaveLabel(target, Ability.Constitution))[l]));
            if (save.Success != true)
            {
                Inflict(target, Condition.Stunned, new("Frappe étourdissante", "Stunning Strike"));
                target.StunnedBy = pc.Id;
            }
            else
            {
                target.Staggered = true;
                Say(LocalizedText.Create(l => l.Pick($"  La prochaine attaque contre {target.Name[l]} a l’Avantage.", $"  The next attack against {target.Name[l]} has Advantage.")));
            }
        }
        if (kind == AttackKind.Flurry && pc.OpenHandEffect is { } effect && !target.Dead && Stats().OpenHandSource is { } openHand)
            OpenHand(target, effect, openHand);
        // Quivering Palm (Warrior of the Open Hand level 17): spends its 4 Focus Points on the next Unarmed Strike hit.
        if (pc.QuiveringPalmPending && option.Id == AttackOptions.UnarmedStrikeId && !target.Dead && RemainingFocus >= 4 && Stats().QuiveringPalmSource is { } palm)
        {
            pc.QuiveringPalmPending = false;
            ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.FocusId, 4);
            pc.QuiveringPalmTargetId = target.Id;
            Say(LocalizedText.Create(l => l.Pick($"  {palm[l]} (4 points de Credo) : des vibrations imperceptibles s’installent dans le corps de {target.Name[l]}.",
                $"  {palm[l]} (4 Focus Points): imperceptible vibrations settle into {target.Name[l]}’s body.")));
        }
    }

    private void OpenHand(Combatant target, string effect, LocalizedText source)
    {
        var name = OpenHandEffects.First(e => e.Id == effect).Name;
        var label = LocalizedText.Create(l => $"{source[l]}, {name[l]}");
        switch (effect)
        {
            case "addle":
                target.ReactionUsed = true;
                Say(LocalizedText.Create(l => l.Pick($"  {label[l]} : {target.Name[l]} ne peut pas faire d’attaque d’Opportunité avant son prochain tour.",
                    $"  {label[l]}: {target.Name[l]} can’t make Opportunity Attacks until its next turn.")));
                break;
            case "push" when RangeOf(target) == CombatRange.Melee:
            {
                var save = RollSave(target, Ability.Strength, MonkDc(), null);
                Say(LocalizedText.Create(l => $"  {label[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, Ability.Strength))[l]}"));
                if (save.Success != true)
                {
                    PushAway(Actor, target);
                    Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} est repoussé ({CombatRange.Near.Name()[l]}).", $"  {target.Name[l]} is pushed away ({CombatRange.Near.Name()[l]}).")));
                }
                break;
            }
            case "topple" when !target.Conditions.Has(Condition.Prone):
            {
                var save = RollSave(target, Ability.Dexterity, MonkDc(), Condition.Prone);
                Say(LocalizedText.Create(l => $"  {label[l]}{l.Pick(" : ", ": ")}{D20TestText.Describe(save, SaveLabel(target, Ability.Dexterity))[l]}"));
                if (save.Success != true)
                    Inflict(target, Condition.Prone, label);
                break;
            }
        }
    }

    /// <summary>Start of a party character's turn: the effects of their Stunning Strike end.</summary>
    private void EndStunningStrikes(Combatant c)
    {
        foreach (var enemy in Enemies)
        {
            if (enemy.StunnedBy == c.Id)
            {
                enemy.StunnedBy = null;
                enemy.Conditions = enemy.Conditions.Without(Condition.Stunned);
            }
            enemy.Staggered = false;
        }
    }
}
