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

    /// <summary>Martial Arts: an Unarmed Strike as a Bonus Action, at <paramref name="targetId"/> or the weakest enemy in melee (<see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanBonusUnarmedStrike(string? targetId = null) => CanUseAbility("martial-arts-strike", new Features.AbilityUse { EnemyId = targetId });

    public void BonusUnarmedStrike(string? targetId = null) => UseAbility("martial-arts-strike", new Features.AbilityUse { EnemyId = targetId });

    /// <summary>Flurry of Blows (1 Focus Point, Bonus Action): two Unarmed Strikes; with the Open Hand Technique, <paramref name="effect"/> on each hit (<see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanFlurryOfBlows(string? targetId = null) => CanUseAbility("flurry-of-blows", new Features.AbilityUse { EnemyId = targetId });

    public void FlurryOfBlows(string? targetId = null, string? effect = null) => UseAbility("flurry-of-blows", new Features.AbilityUse(Option: effect) { EnemyId = targetId });

    /// <summary>Patient Defense: Disengage as a Bonus Action; with 1 Focus Point, Disengage and Dodge (<see cref="Features.FightAbilities"/>).</summary>
    public void PatientDefense(bool focus) => UseAbility("patient-defense", new Features.AbilityUse(Option: focus ? "focus" : ""));

    /// <summary>Step of the Wind: Dash as a Bonus Action; with 1 Focus Point, Disengage and Dash (<see cref="Features.FightAbilities"/>).</summary>
    public void StepOfTheWind(bool focus) => UseAbility("step-of-the-wind", new Features.AbilityUse(Option: focus ? "focus" : ""));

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

    /// <summary>Stunning Strike: readied for the next hit with a Monk weapon or an Unarmed Strike this turn (<see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanStunningStrike() => CanUseAbility("stunning-strike");

    public void StunningStrike() => UseAbility("stunning-strike");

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
