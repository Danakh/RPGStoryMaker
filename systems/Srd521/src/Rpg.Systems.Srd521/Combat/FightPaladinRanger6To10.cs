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

    private List<Combatant> AbjureTargets(Combatant pc)
    {
        int count = Math.Max(1, StatsOf(pc).AbilityModifier(Ability.Charisma));
        return [.. Enemies.Where(e => !e.Dead && !e.Incapacitated && e.AbjuredUntilRound == 0 && !e.Conditions.Has(Condition.Frightened)
            && e.Monster?.ConditionImmunities.Contains(Condition.Frightened) != true)
            .OrderByDescending(ExperienceOf).Take(count)];
    }

    private (Characters.LimitedUse Feature, List<Combatant> Targets) PrepareAbjure()
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer || !Stats().ChannelDivinityEffects.Contains("abjureFoes") || Stats().ChannelDivinity is not { } feature)
            throw new LocalizedException("Aptitude Abjuration d’ennemis absente.", "No Abjure Foes feature.");
        if (Stats().RemainingUses(feature) == 0)
            throw new LocalizedException("Plus d’utilisation de Conduit divin (repos nécessaire).", "No Channel Divinity use left (rest needed).");
        if (pc.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (pc.SurgeUsed)
            throw new LocalizedException("L’action donnée par Fougue ne peut pas être l’action Magie.", "The action given by Action Surge cannot be the Magic action.");
        var targets = AbjureTargets(pc);
        if (targets.Count == 0)
            throw new LocalizedException("Aucun adversaire à effrayer.", "No enemy to frighten.");
        return (feature, targets);
    }

    /// <summary>Null when Abjure Foes can be used now.</summary>
    public LocalizedText? CanAbjureFoes() => Try(() => PrepareAbjure());

    /// <summary>
    /// Abjure Foes (Channel Divinity, Magic action): up to Charisma-modifier enemies (the most dangerous first) make a Wisdom
    /// save (the spell save DC) or are Frightened for 1 minute or until they take damage.
    /// </summary>
    public void AbjureFoes()
    {
        var (feature, targets) = PrepareAbjure();
        var pc = Current;
        pc.ActionUsed = true;
        pc.AttacksLeft = 0;
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        int dc = Stats().SpellSaveDc(Ability.Charisma);
        Say(LocalizedText.Create(l => $"{pc.Name[l]} — {feature.Name[l]}, {AbjureFoesName[l]}."));
        foreach (var target in targets)
        {
            var save = RollSave(target, Ability.Wisdom, dc, Condition.Frightened, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(target, Ability.Wisdom))[l]));
            if (save.Success == true)
                continue;
            Inflict(target, Condition.Frightened, AbjureFoesName);
            if (target.Conditions.Has(Condition.Frightened))
                target.AbjuredUntilRound = Round + 10;
        }
    }

    /// <summary>The automatic turn abjures when at least two enemies could be frightened.</summary>
    internal bool AbjureWorthwhile(Combatant pc) =>
        !pc.ActionUsed && CanAbjureFoes() is null && AbjureTargets(pc).Count >= 2;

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
