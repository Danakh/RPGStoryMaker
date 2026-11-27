using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Cleric and Druid features of levels 11 to 15 in fights: Improved Blessed Strikes' Temporary Hit Points on a damaging
/// cantrip (its Divine Strike / Primal Strike die upgrade is in <c>FightClericDruid6To10.cs</c>'s <c>ExtraStrikeDamage</c>,
/// Divine Spark's extra d8 at Cleric level 13 was already dynamic) and Nature's Sanctuary (Circle of the Land level 14).
/// </summary>
public sealed partial class Fight
{
    // ───────────── Improved Blessed Strikes (Potent Spellcasting option) ─────────────

    /// <summary>
    /// Improved Blessed Strikes (Cleric level 14), Potent Spellcasting option: after a Cleric cantrip deals damage, the game's
    /// simplification gives the caster Temporary Hit Points equal to twice their Wisdom modifier (the SRD lets it go to another
    /// creature within 60 feet instead; the engine always keeps them, like Blessed Healer's own healing).
    /// </summary>
    private void ImprovedPotentSpellcastingTempHp(Combatant pc, CastPlan plan, Combatant? target, int targetHpBefore)
    {
        var stats = Stats();
        var spell = plan.Spell.Spell;
        if (stats.ImprovedBlessedStrikesSource is not { } source || !spell.IsCantrip
            || !stats.PotentSpellcastingLists.Any(spell.Lists.Contains) || target is null || (!target.Dead && target.HitPoints >= targetHpBefore))
            return;
        int amount = Math.Max(0, 2 * stats.AbilityModifier(Ability.Wisdom));
        if (amount <= 0)
            return;
        pc.TemporaryHitPoints = Math.Max(pc.TemporaryHitPoints, amount);
        Say(LocalizedText.Create(l => l.Pick($"  {source[l]} : {pc.Name[l]} reçoit {amount} points de vie temporaires.",
            $"  {source[l]}: {pc.Name[l]} gains {amount} Temporary Hit Points.")));
    }

    // ───────────── Nature's Sanctuary ─────────────

    private static readonly LocalizedText NaturesSanctuaryCoverName = new("Sanctuaire de dame Nature (Abri partiel)", "Nature's Sanctuary (Half Cover)");

    private static readonly DamageType[] NaturesWardTypes = [DamageType.Fire, DamageType.Cold, DamageType.Lightning, DamageType.Poison];

    /// <summary>Null when the current Druid can use Nature's Sanctuary now (Magic action, a Wild Shape use).</summary>
    public LocalizedText? CanNaturesSanctuary() => Try(() => PrepareNaturesSanctuary());

    private void PrepareNaturesSanctuary()
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer || Stats().NaturesSanctuarySource is null)
            throw new LocalizedException("Aptitude Sanctuaire de dame Nature absente.", "No Nature's Sanctuary feature.");
        if (pc.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (pc.SurgeUsed)
            throw new LocalizedException("L’action donnée par Fougue ne peut pas être l’action Magie.", "The action given by Action Surge cannot be the Magic action.");
        if (!CanSpendWildShape())
            throw new LocalizedException("Plus d’utilisation de Forme sauvage (repos nécessaire).", "No Wild Shape use left (rest needed).");
    }

    /// <summary>
    /// Nature's Sanctuary (Circle of the Land level 14, Magic action, a use of Wild Shape): for 1 minute (game's rule on bands,
    /// as the Paladin's auras: the party's side standing in the Druid's own band), the Druid and their allies there have Half
    /// Cover and the current Resistance of Nature's Ward, until the Druid is Incapacitated or dies. The Bonus Action moving the
    /// area is not modeled (the band it covers already follows the Druid).
    /// </summary>
    public void NaturesSanctuary()
    {
        PrepareNaturesSanctuary();
        var pc = Current;
        pc.ActionUsed = true;
        pc.AttacksLeft = 0;
        SpendWildShape();
        pc.NaturesSanctuaryUntilRound = Round + 10;
        var source = Stats().NaturesSanctuarySource!;
        Say(LocalizedText.Create(l => l.Pick(
            $"{pc.Name[l]} — {source[l]} (une utilisation de Forme sauvage) : {pc.Name[l]} et ses alliés dans sa bande ont l’Abri partiel et la Résistance de Protégé de dame Nature pendant 1 minute.",
            $"{pc.Name[l]} — {source[l]} (a use of Wild Shape): {pc.Name[l]} and their allies in their band have Half Cover and Nature's Ward's Resistance for 1 minute.")));
    }

    /// <summary>The Druids whose active Nature's Sanctuary covers <paramref name="c"/> (itself included): conscious, in the same band.</summary>
    private IEnumerable<Combatant> NaturesSanctuaryBearers(Combatant c) =>
        !c.OnPartySide ? [] : PartySide.Where(p => p.IsPlayer && !p.Incapacitated && RangeBetween(p, c) == CombatRange.Melee
            && p.NaturesSanctuaryUntilRound > 0 && Round <= p.NaturesSanctuaryUntilRound);

    /// <summary>Whether an active Nature's Sanctuary gives <paramref name="target"/> Half Cover.</summary>
    internal bool NaturesSanctuaryCovers(Combatant target) => NaturesSanctuaryBearers(target).Any();

    /// <summary>The Resistance Nature's Sanctuary gives <paramref name="member"/> now (a bearer's current Nature's Ward type), or null.</summary>
    internal DamageType? NaturesSanctuaryResistanceType(Combatant member) =>
        NaturesSanctuaryBearers(member).SelectMany(p => StatsOf(p).Resistances.Intersect(NaturesWardTypes)).Cast<DamageType?>().FirstOrDefault();

    /// <summary>
    /// The automatic turn's heuristic: Nature's Sanctuary spends the whole action for a defensive buff with no damage, so it is
    /// only worth it with at least one other member of the party's side sharing the Druid's band against a live enemy.
    /// </summary>
    internal bool NaturesSanctuaryWorthwhile(Combatant pc) =>
        !pc.ActionUsed && CanNaturesSanctuary() is null && Enemies.Any(e => !e.Dead)
        && PartySide.Count(p => !p.Dead && RangeBetween(p, pc) == CombatRange.Melee) >= 2;
}
