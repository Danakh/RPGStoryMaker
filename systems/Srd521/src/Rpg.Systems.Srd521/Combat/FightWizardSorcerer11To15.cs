using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Wizard and Sorcerer features of levels 11 to 15: Overchannel (Evoker, a <c>CastSpell</c> option maxing a damaging spell's
/// dice, like Metamagic) and Dragon Wings (Draconic Sorcery, a Bonus Action registered in <c>Features.ActivatedAbilities</c>).
/// Slots, prepared spells and spellbook growth of both classes are data (<c>spellcasting-11..15</c> features); Evocation
/// Savant's free spell at each new slot level (11, 13, 15) is the same mechanism as levels 5–9 (<c>Classes/WizardSorcerer6To10Tests</c>).
/// </summary>
public sealed partial class Fight
{
    /// <summary>Set for the one spell resolved right after Overchannel is applied: every damage die of that spell rolls its maximum.</summary>
    private bool _overchannelMax;

    // ───────────── Overchannel ─────────────

    /// <summary>
    /// Whether <paramref name="overchannel"/> was asked and applies to this cast: the character has Overchannel, the spell is
    /// a Wizard spell cast with a spell slot of levels 1–5 and deals damage.
    /// </summary>
    private bool CheckOverchannel(SpellDefinition spell, CastPlan plan, bool overchannel)
    {
        if (!overchannel)
            return false;
        if (Stats().OverchannelSource is null)
            throw new LocalizedException("Aptitude Surcharge magique absente.", "No Overchannel feature.");
        if (!spell.Lists.Contains("wizard"))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Surcharge magique ne s’applique qu’aux sorts de Magicien ({spell.Name[l]} n’en est pas un).",
                $"Overchannel only applies to Wizard spells ({spell.Name[l]} isn’t one).")));
        if (plan.Cost != CastCost.Slot || plan.SlotLevel is < 1 or > 5)
            throw new LocalizedException("Surcharge magique ne s’applique qu’à un sort lancé avec un emplacement du 1er au 5e niveau.",
                "Overchannel only applies to a spell cast with a spell slot of levels 1 to 5.");
        if (spell.Effect is not (SpellAttackEffect or SpellRaysEffect or SpellMissilesEffect or SpellSaveEffect { Damage: not null }))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{spell.Name[l]} ne cause pas de dégâts.", $"{spell.Name[l]} deals no damage.")));
        return true;
    }

    /// <summary>Overchannel, right before the spell resolves: it will deal maximum damage (<see cref="_overchannelMax"/>, read by <c>RollDamage</c>).</summary>
    private int BeginOverchannel(SpellDefinition spell)
    {
        int uses = ActorSheet.OverchannelUses + 1;
        ActorSheet = ActorSheet with { OverchannelUses = uses };
        Say(LocalizedText.Create(l => l.Pick($"  Surcharge magique : {spell.Name[l]} inflige les dégâts maximaux.", $"  Overchannel: {spell.Name[l]} deals maximum damage.")));
        _overchannelMax = true;
        return uses;
    }

    /// <summary>
    /// Overchannel, right after the spell resolved: the first use since the last Long Rest is free, every next one deals
    /// Necrotic self-damage immediately (<paramref name="uses"/> dice of 1d12 per level of <paramref name="slotLevel"/>),
    /// ignoring Resistance and Immunity in the SRD (simplified here: resolved through the normal defenses, which essentially
    /// never apply to a Wizard — the same simplification as Wish's stress, <see cref="ApplyWishStress"/>).
    /// </summary>
    private void EndOverchannel(Combatant pc, SpellDefinition spell, int slotLevel, int uses)
    {
        _overchannelMax = false;
        if (uses < 2)
            return;
        var dice = DiceExpression.Parse($"{uses * slotLevel}d12");
        var (value, text) = RollDamage(dice, critical: false, greatWeapon: false);
        Damage(pc, SpellSource(spell, DamageType.Necrotic), pc, value, DamageType.Necrotic, critical: false,
            LocalizedText.Create(l => l.Pick($"Surcharge magique ({text})", $"Overchannel ({text})")));
    }

    /// <summary>
    /// The automatic turn's use of Overchannel on a damaging slot spell: only its free use (the first since the last Long
    /// Rest), and only on a spell of levels 1 to 5 — the automatic turn casts at the spell's own level, and Overchannel
    /// applies to no slot above the 5th (<see cref="CheckOverchannel"/> refuses it, which used to throw from a level 17+
    /// Wizard's automatic turn once spells of levels 6 to 9 were prepared).
    /// </summary>
    internal bool AutomaticOverchannel(string spellId) =>
        Stats().OverchannelSource is not null && ActorSheet.OverchannelUses == 0
        && Spellcasting.Find(_catalog, spellId) is { } spell && spell.Lists.Contains("wizard") && spell.Level is >= 1 and <= 5
        && spell.Effect is SpellAttackEffect or SpellRaysEffect or SpellMissilesEffect or SpellSaveEffect { Damage: not null };

    // ───────────── Dragon Wings ─────────────

    public LocalizedText? CanDragonWings() => Try(() =>
    {
        EnsureCanAct();
        var c = Current;
        if (!c.IsPlayer || Stats().DragonWings is null)
            throw new LocalizedException("Aptitude Ailes de dragon absente.", "No Dragon Wings feature.");
        if (c.DragonWingsActive)
            throw new LocalizedException("Les Ailes de dragon sont déjà actives.", "Dragon Wings are already active.");
        if (Stats().RemainingUses(Stats().DragonWings!) == 0)
            throw new LocalizedException("Plus d’utilisation d’Ailes de dragon (Repos long nécessaire).", "No Dragon Wings use left (Long Rest needed).");
        if (c.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
    });

    /// <summary>Dragon Wings (Draconic Sorcery level 14): Bonus Action, a Fly Speed of 60 feet for 1 hour (told beyond this fight).</summary>
    public void DragonWings()
    {
        if (CanDragonWings() is { } error)
            throw new LocalizedException(error);
        var c = Current;
        c.BonusActionUsed = true;
        c.DragonWingsActive = true;
        ActorSheet = ActorSheet.WithExpendedUse(CharacterStats.DragonWingsId);
        Say(LocalizedText.Create(l => l.Pick($"{c.Name[l]} — Ailes de dragon : Vitesse de vol de 18 m pendant 1 heure.",
            $"{c.Name[l]} — Dragon Wings: a Fly Speed of 60 feet for 1 hour.")));
    }
}
