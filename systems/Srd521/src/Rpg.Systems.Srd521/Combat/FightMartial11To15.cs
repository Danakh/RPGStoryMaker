using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Martial features of levels 11 to 15 in fights: the Barbarian's Relentless Rage, Improved Brutal Strike (Staggering and
/// Sundering Blow) and Persistent Rage, the Path of the Berserker's Intimidating Presence; the Fighter's Studied Attacks
/// (its Advantage tracking is in <c>Fight.cs</c>, next to Vex, which it mirrors); the Warrior of the Open Hand's Fleet Step,
/// the Monk's Deflect Energy (added to <c>FightMonk.cs</c>'s <c>DeflectAttacks</c>), Disciplined Survivor and Perfect Focus;
/// the Rogue's Improved Cunning Strike and Devious Strikes (Daze, Obscure, Knock Out — their effects are applied in
/// <c>Fight.cs</c>'s <c>ApplyCunningStrike</c>, next to Trip and Withdraw, which they extend).
/// </summary>
public sealed partial class Fight
{
    /// <summary>Improved Brutal Strike (Barbarian level 13): Staggering Blow and Sundering Blow join <see cref="BrutalStrikeEffects"/>.</summary>
    public static IReadOnlyList<(string Id, LocalizedText Name)> ImprovedBrutalStrikeEffects { get; } =
        [("staggering", new("Coup stupéfiant", "Staggering Blow")), ("sundering", new("Coup déchirant", "Sundering Blow"))];

    /// <summary>
    /// Relentless Rage (Barbarian level 11): a party character dropped to 0 Hit Points while Raging, not dying outright, makes
    /// a Constitution save (DC 10, +5 for each further use since the last rest); on a success their Hit Points are set to
    /// twice their Barbarian level. Returns the new Hit Points, or null when the feature doesn't apply or the save fails.
    /// </summary>
    private int? RelentlessRage(Combatant target)
    {
        if (!target.IsPlayer || !target.Raging || Stats().RelentlessRageSource is null)
            return null;
        int uses = ActorSheet.ExpendedUses.GetValueOrDefault(CharacterStats.RelentlessRageId);
        int dc = 10 + 5 * uses;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.RelentlessRageId);
        var save = RollSave(target, Ability.Constitution, dc, null);
        Say(LocalizedText.Create(l => l.Pick($"  Rage implacable (DD {dc}) : ", $"  Relentless Rage (DC {dc}): ") + D20TestText.Describe(save, SaveLabel(target, Ability.Constitution))[l]));
        if (save.Success != true)
            return null;
        int hp = 2 * Stats().ClassLevel("barbarian");
        target.HitPoints = hp;
        return hp;
    }

    /// <summary>Persistent Rage (Barbarian level 15): when the fight starts, once per Long Rest, every Rage use is regained.</summary>
    private void PersistentRageRefresh()
    {
        var stats = Stats();
        if (stats.PersistentRage is not { } feature || stats.RemainingUses(feature) == 0 || stats.Rage is not { } rage || stats.RemainingUses(rage) == rage.Maximum)
            return;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        var expended = new Dictionary<string, int>(ActorSheet.ExpendedUses);
        expended.Remove(rage.Id);
        ActorSheet = ActorSheet with { ExpendedUses = expended };
        Say(LocalizedText.Create(l => l.Pick($"{Actor.Name[l]} — {feature.Name[l]} : toutes les utilisations de Rage regagnées.", $"{Actor.Name[l]} — {feature.Name[l]}: every Rage use regained.")));
    }

    /// <summary>Fleet Step (Warrior of the Open Hand level 11): a Bonus Action other than Step of the Wind also moves the character their Speed, as Step of the Wind would.</summary>
    private void FleetStep(Combatant pc)
    {
        if (!pc.IsPlayer || Stats().FleetStepSource is not { } fleet)
            return;
        pc.MovementLeft += Speed(pc);
        Say(LocalizedText.Create(l => l.Pick($"  {fleet[l]} : {pc.Name[l]} peut aussi recourir à Porté par le vent.", $"  {fleet[l]}: {pc.Name[l]} can also use Step of the Wind.")));
    }

    /// <summary>Perfect Focus (Monk level 15): when the fight starts, without using Uncanny Metabolism, Focus Points are regained up to 4 when at 3 or fewer.</summary>
    private void PerfectFocus()
    {
        var stats = Stats();
        if (stats.PerfectFocusSource is null || stats.Focus is not { } focus)
            return;
        int remaining = stats.RemainingUses(focus);
        int target = Math.Min(4, focus.Maximum);
        if (remaining > 3 || target <= remaining)
            return;
        ActorSheet = ActorSheet.WithExpendedUse(focus.Id, remaining - target);
        Say(LocalizedText.Create(l => l.Pick($"{Actor.Name[l]} — Credo parachevé : points de Credo {remaining} → {target}.", $"{Actor.Name[l]} — Perfect Focus: Focus Points {remaining} → {target}.")));
    }

    /// <summary>Disciplined Survivor (Monk level 14): a failed saving throw is rerolled by expending 1 Focus Point (the new roll stands).</summary>
    private D20TestResult DisciplinedSurvivor(Combatant c, D20TestSetup setup, D20TestResult result)
    {
        if (!c.IsPlayer || result.Success != false || result.AutoFailed || Stats().DisciplinedSurvivorSource is not { } feature
            || Stats().Focus is not { } focus || Stats().RemainingUses(focus) == 0)
            return result;
        ActorSheet = ActorSheet.WithExpendedUse(focus.Id);
        var first = Dice(result);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} — {feature[l]} : rejoue son jet de sauvegarde raté {first} (1 point de Credo).",
            $"  {c.Name[l]} — {feature[l]}: rerolls their failed saving throw {first} (1 Focus Point).")));
        return D20TestResolver.Resolve(setup, _random);
    }

    /// <summary>Devious Strikes' Knock Out: the Unconscious condition it inflicted ends as soon as the target takes any damage.</summary>
    private void EndKnockOutOnDamage(Combatant target, int damage)
    {
        if (damage <= 0 || target.Dead || target.HoldCondition != Condition.Unconscious || !target.Conditions.Has(Condition.Unconscious))
            return;
        target.HoldDc = 0;
        target.HoldCondition = null;
        target.HoldAbility = null;
        target.Conditions = target.Conditions.Without(Condition.Unconscious);
        Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} n’est plus Inconscient (dégâts subis).", $"  {target.Name[l]} is no longer Unconscious (took damage).")));
    }

    // ───────────── Intimidating Presence ─────────────

    public static readonly LocalizedText IntimidatingPresenceName = new("Présence intimidante", "Intimidating Presence");

    private List<Combatant> IntimidatingPresenceTargets(Combatant pc) =>
        [.. Enemies.Where(e => !e.Dead && !e.Incapacitated && RangeBetween(pc, e) != CombatRange.Far
            && !e.Conditions.Has(Condition.Frightened) && e.Monster?.ConditionImmunities.Contains(Condition.Frightened) != true)];

    private (LimitedUse Feature, List<Combatant> Targets) PrepareIntimidatingPresence()
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer || Stats().IntimidatingPresence is not { } feature)
            throw new LocalizedException("Aptitude Présence intimidante absente.", "No Intimidating Presence feature.");
        if (Stats().RemainingUses(feature) == 0)
            throw new LocalizedException("Plus d’utilisation de Présence intimidante (Repos long, ou dépenser une utilisation de Rage).", "No Intimidating Presence use left (Long Rest, or spend a use of Rage).");
        if (pc.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        var targets = IntimidatingPresenceTargets(pc);
        if (targets.Count == 0)
            throw new LocalizedException("Aucun adversaire à effrayer.", "No enemy to frighten.");
        return (feature, targets);
    }

    /// <summary>Null when Intimidating Presence can be used now.</summary>
    public LocalizedText? CanIntimidatingPresence() => Try(() => PrepareIntimidatingPresence());

    /// <summary>
    /// Intimidating Presence (Path of the Berserker level 14, Bonus Action): every enemy within reach makes a Wisdom save (DC
    /// 8 + Strength modifier + Proficiency Bonus) or is Frightened for 1 minute, repeating the save at the end of its turns.
    /// </summary>
    public void IntimidatingPresence()
    {
        var (feature, targets) = PrepareIntimidatingPresence();
        var pc = Current;
        pc.BonusActionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        int dc = 8 + Stats().AbilityModifier(Ability.Strength) + Stats().ProficiencyBonus;
        Say(LocalizedText.Create(l => $"{pc.Name[l]} — {IntimidatingPresenceName[l]}."));
        foreach (var target in targets)
        {
            var save = RollSave(target, Ability.Wisdom, dc, Condition.Frightened);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(target, Ability.Wisdom))[l]));
            if (save.Success != true)
                Inflict(target, Condition.Frightened, IntimidatingPresenceName);
        }
    }

    /// <summary>The automatic turn uses Intimidating Presence when at least two enemies could be frightened.</summary>
    internal bool IntimidatingPresenceWorthwhile(Combatant pc) =>
        !pc.BonusActionUsed && CanIntimidatingPresence() is null && IntimidatingPresenceTargets(pc).Count >= 2;
}
