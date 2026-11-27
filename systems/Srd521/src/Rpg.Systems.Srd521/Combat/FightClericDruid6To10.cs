using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Features;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Cleric and Druid features of levels 6 to 10 in fights: Blessed Healer, Divine Strike and Primal Strike (once per turn, on a
/// weapon hit), Potent Spellcasting (cantrip damage) and Divine Intervention (a Cleric spell of level 5 or lower cast for free).
/// </summary>
public sealed partial class Fight
{
    private const string StrikeTurnKey = "strike-turn";

    private static readonly DamageType[] DivineStrikeTypes = [DamageType.Radiant, DamageType.Necrotic];
    private static readonly DamageType[] PrimalStrikeTypes = [DamageType.Fire, DamageType.Cold, DamageType.Lightning, DamageType.Thunder];

    /// <summary>Potent Spellcasting: the Wisdom modifier added to the damage of a cantrip of a list the feature names.</summary>
    internal int PotentSpellcastingBonus(CharacterSpell known) =>
        known.Spell.IsCantrip && Stats().PotentSpellcastingLists.Any(known.Spell.Lists.Contains) ? Math.Max(0, Stats().AbilityModifier(Ability.Wisdom)) : 0;

    /// <summary>
    /// Divine Strike (Cleric) and Primal Strike (Druid, also with a Beast form's attack): once per turn, extra damage of the
    /// type the target resists least — 1d8, or 2d8 once Improved Blessed Strikes / Improved Elemental Fury is gained (level 14/15).
    /// </summary>
    private void ExtraStrikeDamage(Combatant pc, AttackOption option, Combatant target, bool critical)
    {
        var stats = Stats();
        var (source, types, improved) = stats.DivineStrikeSource is { } divine && option.ItemId is not null ? (divine, DivineStrikeTypes, stats.ImprovedBlessedStrikesSource is not null)
            : stats.PrimalStrikeSource is { } primal && (option.ItemId is not null || pc.WildShapeForm is not null) ? (primal, PrimalStrikeTypes, stats.ImprovedElementalFurySource is not null)
            : (null, null, false);
        if (source is null || types is null || target.Dead || pc.SpellsCast.GetValueOrDefault(StrikeTurnKey, -1) == _turnCounter)
            return;
        pc.SpellsCast = new Dictionary<string, int>(pc.SpellsCast) { [StrikeTurnKey] = _turnCounter };
        var type = types.OrderByDescending(t => DefenseFactor(target, t)).First();
        var (extra, text) = RollDamage(DiceExpression.Parse(improved ? "2d8" : "1d8"), critical, greatWeapon: false);
        Damage(pc, option, target, extra, type, critical, LocalizedText.Create(l => $"{source[l]} {text}"));
    }

    /// <summary>Blessed Healer: a healing spell cast with a spell slot on others heals the caster 2 + the slot's level.</summary>
    private void BlessedHealer(Combatant pc, CastPlan plan, IEnumerable<Combatant> healed)
    {
        if (Stats().BlessedHealerSource is not { } source || plan.Cost != CastCost.Slot || healed.All(h => h == pc))
            return;
        int amount = 2 + plan.SlotLevel;
        int regained = Heal(pc, amount);
        Say(LocalizedText.Create(l => l.Pick($"  {source[l]} : {pc.Name[l]} récupère {regained} PV ({pc.HitPoints}/{pc.MaxHitPoints}).",
            $"  {source[l]}: {pc.Name[l]} regains {regained} HP ({pc.HitPoints}/{pc.MaxHitPoints}).")));
    }

    /// <summary>Land's Aid: 2d6, one more d6 at Druid levels 10 and 14.</summary>
    private string LandsAidDice()
    {
        int level = Stats().ClassLevel("druid");
        return $"{2 + (level >= 10 ? 1 : 0) + (level >= 14 ? 1 : 0)}d6";
    }

    // ───────────── Divine Intervention ─────────────

    private CastPlan? _interventionPlan;

    private T WithIntervention<T>(SpellDefinition spell, Func<T> run)
    {
        _interventionPlan = InterventionPlan(spell);
        try
        {
            return run();
        }
        finally
        {
            _interventionPlan = null;
        }
    }

    private CastPlan InterventionPlan(SpellDefinition spell) =>
        new(new CharacterSpell(spell, Ability.Wisdom, new("Intervention divine", "Divine Intervention")), CastCost.AtWill, spell.Level);

    /// <summary>The Cleric spells of level 1 to 5 Divine Intervention may cast in this fight (no Reaction).</summary>
    public IEnumerable<SpellDefinition> InterventionSpells() =>
        _catalog.Spells.Values.Where(s => s.Lists.Contains("cleric") && s.Level is >= 1 and <= 5 && s.Effect is not null
            && s.CastingTime is SpellCastingTime.Action or SpellCastingTime.BonusAction && UsableInThisFight(s));

    /// <summary>Null when Divine Intervention can cast <paramref name="spellId"/> now (at the enemy or party member given, if any).</summary>
    public LocalizedText? CanDivineIntervention(string? spellId, string? targetId)
    {
        if (Stats().DivineIntervention is not { } feature)
            return new("Aptitude Intervention divine absente.", "No Divine Intervention feature.");
        if (Stats().RemainingUses(feature) == 0)
            return new("Intervention divine déjà utilisée (Repos long nécessaire).", "Divine Intervention already used (Long Rest needed).");
        if (spellId is null)
            return InterventionChoice(targetId) is null ? new("Aucun sort utile pour l’Intervention divine.", "No useful spell for Divine Intervention.") : null;
        var spell = Spellcasting.Find(_catalog, spellId);
        if (spell is null || !InterventionSpells().Contains(spell))
            return new("Sort invalide pour l’Intervention divine (sort de Clerc du niveau 1 à 5, sans Réaction).", "Invalid spell for Divine Intervention (a level 1 to 5 Cleric spell, no Reaction).");
        return WithIntervention(spell, () => CanCast(spell.Id, targetId));
    }

    /// <summary>The spell cast and its target when none is named: the most damaging one at the enemy, else a healing one.</summary>
    internal (SpellDefinition Spell, string? Target)? InterventionChoice(string? enemyId)
    {
        var targets = enemyId is not null ? [Find(enemyId)] : Enemies.Where(e => !e.Dead && !Absent(e)).OrderBy(e => RangeOf(e)).ToList();
        (SpellDefinition Spell, string? Target, double Score)? best = null;
        foreach (var spell in InterventionSpells())
            foreach (var target in targets)
            {
                double score = WithIntervention(spell, () => ExpectedSpellDamage(_interventionPlan!.Spell, target));
                if (score > 0 && (best is null || score > best.Value.Score))
                    best = (spell, NeedsTarget(spell) ? target.Id : null, score);
            }
        if (best is { } found)
            return (found.Spell, found.Target);
        return null;
    }

    /// <summary>The cast of Divine Intervention: a Magic action, no spell slot, once per Long Rest.</summary>
    public void DivineIntervention(string? spellId, string? targetId)
    {
        if (CanDivineIntervention(spellId, targetId) is { } error)
            throw new LocalizedException(error);
        var feature = Stats().DivineIntervention!;
        SpellDefinition spell;
        if (spellId is null)
        {
            var choice = InterventionChoice(targetId)!.Value;
            (spell, targetId) = (choice.Spell, choice.Target);
        }
        else
        {
            spell = Spellcasting.Find(_catalog, spellId)!;
        }
        var pc = Current;
        Say(LocalizedText.Create(l => l.Pick($"{pc.Name[l]} — {feature.Name[l]} : {spell.Name[l]}.", $"{pc.Name[l]} — {feature.Name[l]}: {spell.Name[l]}.")));
        WithIntervention<object?>(spell, () =>
        {
            CastSpell(spell.Id, targetId);
            return null;
        });
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
    }

    /// <summary>What the automatic turn does with Divine Intervention: a strong damaging spell at the enemies, or healing when Bloodied.</summary>
    internal AbilityUse? InterventionTactic(Combatant pc)
    {
        if (InterventionChoice(null) is { } choice && WithIntervention(choice.Spell, () => ExpectedSpellDamage(_interventionPlan!.Spell, Find(choice.Target ?? Enemies.First(e => !e.Dead).Id))) >= 20)
            return new AbilityUse(Option: choice.Spell.Id) { EnemyId = choice.Target };
        if (pc.Bloodied && InterventionSpells().FirstOrDefault(s => s.Id == "mass-cure-wounds") is { } heal && CanDivineIntervention(heal.Id, null) is null)
            return new AbilityUse(Option: heal.Id);
        return null;
    }
}
