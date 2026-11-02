using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Magic;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Combat;

/// <summary>
/// Paladin features and spells in fights: smites (prepared, then cast on the next melee hit of the turn), Divine Favor,
/// Heroism, Protection from Evil and Good, Lay On Hands and Sacred Weapon.
/// </summary>
public sealed partial class Fight
{
    /// <summary>Creature types Protection from Evil and Good protects against.</summary>
    private static readonly string[] ProtectionTypes = ["Aberration", "Celestial", "Elemental", "Fey", "Fiend", "Undead"];

    /// <summary>A smite spell is prepared: it is cast (Bonus Action, spell slot) on the next melee hit of this turn.</summary>
    private void PrepareSmite(Combatant pc, CastPlan plan, int? slotLevel)
    {
        pc.PendingSmite = plan.Spell.Spell.Id;
        pc.PendingSmiteSlot = slotLevel;
        var spell = plan.Spell.Spell;
        Say(LocalizedText.Create(l => l.Pick(
            $"{pc.Name[l]} prépare {spell.Name[l]} : lancé (action Bonus, {plan.CostText[l]}) au prochain coup au corps à corps qui touche à ce tour.",
            $"{pc.Name[l]} readies {spell.Name[l]}: cast (Bonus Action, {plan.CostText[l]}) on the next melee hit this turn.")));
    }

    /// <summary>After a weapon hit of the player character: the prepared smite (melee only) and Divine Favor.</summary>
    private void ExtraWeaponDamage(Combatant pc, AttackOption option, Combatant target, bool critical)
    {
        if (option.Melee && pc.PendingSmite is { } smiteId && !pc.BonusActionUsed && _catalog.Spells.TryGetValue(smiteId, out var spell)
            && spell.Effect is SpellSmiteEffect smite)
            Smite(pc, spell, smite, target, critical);
        if (!target.Dead && HasEffect("divine-favor") && option.ItemId is not null && _catalog.Spells.TryGetValue("divine-favor", out var favor))
        {
            var (value, text) = RollDamage(DiceExpression.Parse("1d4"), critical, greatWeapon: false);
            Damage(pc, SpellSource(favor, DamageType.Radiant), target, value, DamageType.Radiant, critical, LocalizedText.Create(l => $"{favor.Name[l]} {text}"));
        }
    }

    private void Smite(Combatant pc, SpellDefinition spell, SpellSmiteEffect smite, Combatant target, bool critical)
    {
        pc.PendingSmite = null;
        CastPlan plan;
        try
        {
            plan = Spellcasting.Plan(Stats(), spell, ritual: false, pc.PendingSmiteSlot);
        }
        catch (LocalizedException ex)
        {
            Say(LocalizedText.Create(l => $"  {spell.Name[l]}{l.Pick(" : ", ": ")}{ex.Text[l]}"));
            return;
        }
        if (plan.Cost == CastCost.Slot && pc.SlotSpentTurn == _turnCounter)
        {
            Say(LocalizedText.Create(l => l.Pick($"  {spell.Name[l]} : un seul emplacement de sort par tour.", $"  {spell.Name[l]}: only one spell slot per turn.")));
            return;
        }
        var previous = ConcentrationSpell();
        pc.BonusActionUsed = true;
        if (plan.Cost == CastCost.Slot)
            pc.SlotSpentTurn = _turnCounter;
        _sheet = Spellcasting.Cast(_sheet, plan);
        if (spell.Concentration && previous is not null)
            ClearConcentrationConditions();
        Say(LocalizedText.Create(l => $"  {pc.Name[l]} {l.Pick("lance", "casts")} {spell.Name[l]} ({plan.CostText[l]}) → {target.Name[l]}."));

        var dice = plan.Dice(smite.Damage);
        if (smite.ExtraDamage is { } extra && smite.ExtraVsTypes?.Any(t => target.Monster?.IsOfType(t) == true) == true)
            dice += "+" + extra;
        // Extra damage of the attack: doubled on a Critical Hit.
        var (value, text) = RollDamage(DiceExpression.Parse(dice), critical, greatWeapon: false);
        Damage(pc, SpellSource(spell, smite.DamageType), target, value, smite.DamageType, critical, LocalizedText.Create(l => $"{spell.Name[l]} {text}"));
        if (target.Dead)
            return;
        switch (smite.Rider)
        {
            case "searing":
                target.SearingDice = plan.Dice(smite.Damage);
                target.SearingDc = Stats().SpellSaveDc(plan.Spell.Ability);
                Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} brûle : {target.SearingDice} dégâts de feu au début de chacun de ses tours, jusqu’à un JS de Constitution réussi.",
                    $"  {target.Name[l]} burns: {target.SearingDice} Fire damage at the start of each of its turns, until a successful Constitution save.")));
                break;
            case "shining":
                target.Shining = true;
                Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} émet une Lumière vive : les jets d’attaque contre lui ont l’Avantage (Concentration).",
                    $"  {target.Name[l]} sheds Bright Light: attack rolls against it have Advantage (Concentration).")));
                break;
        }
    }

    /// <summary>Start of a combatant's turn: Searing Smite burns; Heroism gives the player character Temporary Hit Points.</summary>
    private void PaladinTurnStart(Combatant c)
    {
        if (c.SearingDice is { } searing && !c.Dead && _catalog.Spells.TryGetValue("searing-smite", out var spell))
        {
            var (value, text) = RollDamage(DiceExpression.Parse(searing), critical: false, greatWeapon: false);
            Damage(Player, SpellSource(spell, DamageType.Fire), c, value, DamageType.Fire, critical: false, LocalizedText.Create(l => $"{spell.Name[l]} {text}"));
            if (!c.Dead)
            {
                var save = RollSave(c, Ability.Constitution, c.SearingDc, null);
                Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(c, Ability.Constitution))[l] + $" ({spell.Name[l]})"));
                if (save.Success == true)
                {
                    c.SearingDice = null;
                    Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} ne brûle plus.", $"  {c.Name[l]} stops burning.")));
                }
            }
        }
        if (c.IsPlayer && HasEffect("heroism"))
            Heroism(c);
    }

    private void Heroism(Combatant pc)
    {
        var known = Stats().Spells.FirstOrDefault(s => s.Spell.Effect is SpellSpecialEffect { Id: "heroism" });
        int amount = known is null ? 0 : Stats().AbilityModifier(known.Ability);
        if (pc.Conditions.Has(Condition.Frightened))
            pc.Conditions = pc.Conditions.Without(Condition.Frightened);
        if (amount > pc.TemporaryHitPoints)
        {
            pc.TemporaryHitPoints = amount;
            Say(LocalizedText.Create(l => l.Pick($"  Héroïsme : {amount} points de vie temporaires.", $"  Heroism: {amount} Temporary Hit Points.")));
        }
    }

    // ───────────── Lay On Hands ─────────────

    /// <summary>Hit Points left in the Lay On Hands pool, 0 without the feature.</summary>
    public int LayOnHandsPool => Stats().LayOnHands is { } pool ? Stats().RemainingUses(pool) : 0;

    /// <summary>Null when the player character can use Lay On Hands on themselves now (Bonus Action, Hit Points missing, pool not empty).</summary>
    public LocalizedText? CanLayOnHands() => Try(() => PrepareLayOnHands());

    private LimitedUse PrepareLayOnHands()
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer || Stats().LayOnHands is not { } pool)
            throw new LocalizedException("Aptitude Imposition des mains absente.", "No Lay On Hands feature.");
        if (Stats().RemainingUses(pool) == 0)
            throw new LocalizedException("La réserve d’Imposition des mains est vide (Repos long nécessaire).", "The Lay On Hands pool is empty (Long Rest needed).");
        if (pc.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        if (pc.HitPoints >= pc.MaxHitPoints)
            throw new LocalizedException("Vous avez déjà tous vos points de vie.", "You already have all your Hit Points.");
        return pool;
    }

    /// <summary>Lay On Hands (Bonus Action): restores up to <paramref name="amount"/> Hit Points (default: what is missing) from the pool.</summary>
    public void LayOnHands(int? amount = null)
    {
        var pool = PrepareLayOnHands();
        var pc = Current;
        int spent = Math.Min(Math.Min(amount ?? int.MaxValue, Stats().RemainingUses(pool)), pc.MaxHitPoints - pc.HitPoints);
        if (spent <= 0)
            throw new LocalizedException("Nombre de points de vie invalide.", "Invalid number of Hit Points.");
        pc.BonusActionUsed = true;
        _sheet = _sheet.WithExpendedUse(pool.Id, spent);
        int healed = Heal(pc, spent);
        int left = Stats().RemainingUses(pool);
        Say(LocalizedText.Create(l => l.Pick($"{pc.Name[l]} — {pool.Name[l]} : +{healed} PV ({pc.HitPoints}/{pc.MaxHitPoints}), {left} PV restants dans la réserve.",
            $"{pc.Name[l]} — {pool.Name[l]}: +{healed} HP ({pc.HitPoints}/{pc.MaxHitPoints}), {left} HP left in the pool.")));
    }

    // ───────────── Sacred Weapon ─────────────

    /// <summary>Null when the player character can use Sacred Weapon now (Channel Divinity, as part of the Attack action).</summary>
    public LocalizedText? CanSacredWeapon() => Try(() => PrepareSacredWeapon());

    private LimitedUse PrepareSacredWeapon()
    {
        EnsureCanAct();
        var pc = Current;
        var stats = Stats();
        if (!pc.IsPlayer || stats.ChannelDivinity is not { } feature || !stats.ChannelDivinityEffects.Contains("sacredWeapon"))
            throw new LocalizedException("Aptitude Arme sacrée absente.", "No Sacred Weapon feature.");
        if (pc.SacredWeapon)
            throw new LocalizedException("Arme sacrée est déjà active.", "Sacred Weapon is already active.");
        if (stats.RemainingUses(feature) == 0)
            throw new LocalizedException("Plus d’utilisation de Conduit divin (repos nécessaire).", "No Channel Divinity use left (rest needed).");
        if (pc.ActionUsed && pc.AttacksLeft == 0)
            throw new LocalizedException("Arme sacrée accompagne l’action Attaque : l’action de ce tour est déjà utilisée.", "Sacred Weapon comes with the Attack action: this turn’s action is already used.");
        return feature;
    }

    /// <summary>Sacred Weapon (Oath of Devotion, Channel Divinity): the Charisma modifier to attack rolls with melee weapons for the fight (10 minutes).</summary>
    public void SacredWeapon()
    {
        var feature = PrepareSacredWeapon();
        var pc = Current;
        _sheet = _sheet.WithExpendedUse(feature.Id);
        pc.SacredWeapon = true;
        int bonus = Math.Max(1, Stats().AbilityModifier(Ability.Charisma));
        Say(LocalizedText.Create(l => l.Pick($"{pc.Name[l]} — {feature.Name[l]}, Arme sacrée : +{bonus} aux jets d’attaque avec ses armes de corps à corps, qui émettent une Lumière vive (10 minutes).",
            $"{pc.Name[l]} — {feature.Name[l]}, Sacred Weapon: +{bonus} to attack rolls with their melee weapons, which shed Bright Light (10 minutes).")));
    }
}
