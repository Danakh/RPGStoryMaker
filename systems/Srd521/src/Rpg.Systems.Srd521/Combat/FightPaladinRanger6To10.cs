using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Paladin and Ranger features of levels 6 to 10 in fights. The Paladin's auras (game's rule on the bands: the aura reaches the
/// members of the party's side standing in the Paladin's own band, that is the 10-foot Emanation; it is inactive while the
/// Paladin is Incapacitated) and Abjure Foes; the Hunter's Defensive Tactics (Escape the Horde, Multiattack Defense).
/// </summary>
public sealed partial class Fight
{
    // ───────────── Auras ─────────────

    /// <summary>
    /// Whether <paramref name="c"/> stands within <paramref name="paladin"/>'s Aura of Protection band: the Paladin's own
    /// band (10-foot Emanation), or also the next one after Aura Expansion (level 18, 30-foot Emanation).
    /// </summary>
    private bool InAuraOf(Combatant paladin, Combatant c) =>
        RangeBetween(paladin, c) <= (StatsOf(paladin).AuraExpanded ? CombatRange.Near : CombatRange.Melee);

    /// <summary>The Paladins whose Aura of Protection covers <paramref name="c"/> (itself included): conscious, in the band.</summary>
    private IEnumerable<Combatant> AuraBearers(Combatant c) =>
        !c.OnPartySide ? [] : PartySide.Where(p => p.IsPlayer && !p.Incapacitated && StatsOf(p).AuraOfProtectionSource is not null && InAuraOf(p, c));

    /// <summary>The bonus to saving throws of the best aura covering <paramref name="c"/> (a creature benefits from one aura at a time).</summary>
    private (int Bonus, LocalizedText Source)? AuraOfProtectionFor(Combatant c)
    {
        (int Bonus, LocalizedText Source)? best = null;
        foreach (var paladin in AuraBearers(c))
        {
            var stats = StatsOf(paladin);
            if (best is null || stats.AuraOfProtectionBonus > best.Value.Bonus)
                best = (stats.AuraOfProtectionBonus, stats.AuraOfProtectionSource!);
        }
        return best;
    }

    /// <summary>Whether an aura covering <paramref name="target"/> gives Immunity to <paramref name="condition"/>.</summary>
    private bool AuraImmune(Combatant target, Condition condition) =>
        AuraBearers(target).Any(p => StatsOf(p).AuraImmunities.ContainsKey(condition));

    private LocalizedText? AuraImmunityName(Combatant target, Condition condition) =>
        AuraBearers(target).Select(p => StatsOf(p).AuraImmunities.GetValueOrDefault(condition)).FirstOrDefault(n => n is not null);

    // ───────────── Turn start ─────────────

    private void PaladinRangerTurnStart(Combatant c)
    {
        if (c.AbjuredUntilRound > 0 && Round > c.AbjuredUntilRound)
            EndAbjured(c, new("1 minute écoulée", "1 minute elapsed"));
        EndNaturesVeilIfDue(c);
        HolyNimbusDamage(c);
        // Aura of Devotion / Courage: a Charmed or Frightened ally in the aura is freed (the game's rule: the condition ends
        // instead of being suppressed while it stands there).
        if (c.IsPlayer && !c.IsDown)
            foreach (var condition in new[] { Condition.Charmed, Condition.Frightened })
                if (c.Conditions.Has(condition) && AuraImmunityName(c, condition) is { } name)
                {
                    c.Conditions = c.Conditions.Without(condition);
                    if (condition == Condition.Charmed)
                        c.CharmedBy = null;
                    Say(LocalizedText.Create(l => l.Pick($"  {name[l]} : l’état {RulesText.Name(condition)[l]} prend fin sur {c.Name[l]}.",
                        $"  {name[l]}: the {RulesText.Name(condition)[l]} condition ends on {c.Name[l]}.")));
                }
        // Abjure Foes: Frightened, it can only move or act (an enemy within reach acts, one out of reach moves).
        if (c.IsEnemy && c.AbjuredUntilRound > 0 && !c.Incapacitated)
        {
            if (c.Range == CombatRange.Melee || AttacksOf(c).Any(o => !o.Melee))
                c.MovementLeft = 0;
            else
                c.ActionUsed = c.BonusActionUsed = true;
        }
    }

    /// <summary>A creature abjured takes damage: it is no longer Frightened by it.</summary>
    private void AbjureDamaged(Combatant target, int damage)
    {
        if (damage > 0 && target.AbjuredUntilRound > 0 && !target.Dead)
            EndAbjured(target, new("dégâts", "damage"));
    }

    private void EndAbjured(Combatant c, LocalizedText reason)
    {
        c.AbjuredUntilRound = 0;
        c.Conditions = c.Conditions.Without(Condition.Frightened);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} n’est plus Effrayé ({reason[l]}).", $"  {c.Name[l]} is no longer Frightened ({reason[l]}).")));
    }

    // ───────────── Abjure Foes ─────────────

    public static readonly LocalizedText AbjureFoesName = new("Abjuration d’ennemis", "Abjure Foes");

    /// <summary>Abjure Foes (Channel Divinity, Magic action): enemies make a Wisdom save or are Frightened (<see cref="Features.ActivatedAbilities"/>).</summary>
    public LocalizedText? CanAbjureFoes() => CanUseAbility("abjure-foes");

    public void AbjureFoes() => UseAbility("abjure-foes");

    // ───────────── Hunter's Defensive Tactics ─────────────

    /// <summary>Escape the Horde (Disadvantage on Opportunity Attacks against the character) and Multiattack Defense (Disadvantage after a hit this turn).</summary>
    private void AddDefensiveTactics(D20TestSetup setup, Combatant attacker, Combatant target, AttackKind kind)
    {
        if (!target.IsPlayer)
            return;
        if (kind == AttackKind.Opportunity && StatsOf(target).EscapeTheHordeSource is { } horde)
            setup.AddAdvantage(horde, RollMode.Disadvantage);
        if (target.DefenseMarks.Contains(DefenseKey(attacker)) && StatsOf(target).MultiattackDefenseSource is { } defense)
            setup.AddAdvantage(defense, RollMode.Disadvantage);
    }

    private string DefenseKey(Combatant attacker) => $"{attacker.Id}:{_turnCounter}";

    /// <summary>Multiattack Defense: the creature that just hit <paramref name="target"/> has Disadvantage on its other attacks against them this turn.</summary>
    private void NoteMultiattackDefense(Combatant attacker, Combatant target)
    {
        if (!target.IsPlayer || StatsOf(target).MultiattackDefenseSource is not { } defense)
            return;
        var key = DefenseKey(attacker);
        if (target.DefenseMarks.Contains(key))
            return;
        target.DefenseMarks = [.. target.DefenseMarks.Where(m => m.EndsWith(":" + _turnCounter, StringComparison.Ordinal)), key];
        Say(LocalizedText.Create(l => l.Pick($"  {defense[l]} : {attacker.Name[l]} a le Désavantage à ses autres jets d’attaque contre {target.Name[l]} ce tour-ci.",
            $"  {defense[l]}: {attacker.Name[l]} has Disadvantage on its other attack rolls against {target.Name[l]} this turn.")));
    }

    /// <summary>Tireless: Temporary Hit Points of the combatant (kept if higher).</summary>
    internal void GiveTemporaryHitPoints(Combatant c, int amount) => c.TemporaryHitPoints = Math.Max(c.TemporaryHitPoints, amount);
}
