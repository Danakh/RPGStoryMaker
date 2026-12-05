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

    // ───────────── Casting without a slot (Divine Intervention) ─────────────

    /// <summary>The plan of a spell an ability casts at will (Divine Intervention): read by <see cref="CanCast"/> and <see cref="CastSpell"/> instead of the character's own.</summary>
    private CastPlan? _interventionPlan;

    private T WithFreeCast<T>(CharacterSpell known, Func<T> run)
    {
        _interventionPlan = new CastPlan(known, CastCost.AtWill, known.Spell.Level);
        try
        {
            return run();
        }
        finally
        {
            _interventionPlan = null;
        }
    }
}
