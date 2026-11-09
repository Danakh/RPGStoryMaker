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
    /// <param name="wasHurt">The target was missing Hit Points before the hit (Colossus Slayer).</param>
    private void ExtraWeaponDamage(Combatant pc, AttackOption option, Combatant target, bool critical, bool wasHurt)
    {
        if (pc.PendingSmite is { } smiteId && !pc.BonusActionUsed && _catalog.Spells.TryGetValue(smiteId, out var spell)
            && spell.Effect is SpellSmiteEffect smite && (option.Melee || (smite.AnyWeapon && option.ItemId is not null)))
            Smite(pc, spell, smite, target, critical);
        // Colossus Slayer: once per turn, 1d8 more against a creature already missing Hit Points.
        if (!target.Dead && wasHurt && option.ItemId is not null && pc.ColossusTurn != _turnCounter && Stats().ColossusSlayerSource is { } colossus)
        {
            pc.ColossusTurn = _turnCounter;
            var (extra, extraText) = RollDamage(DiceExpression.Parse("1d8"), critical, greatWeapon: false);
            Damage(pc, option, target, extra, option.DamageType, critical, LocalizedText.Create(l => $"{colossus[l]} {extraText}"));
        }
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
        ActorSheet = Spellcasting.Cast(ActorSheet, plan);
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
            case "ensnaring":
            {
                int dc = Stats().SpellSaveDc(plan.Spell.Ability);
                var save = RollSave(target, Ability.Strength, dc, Condition.Restrained);
                Say(LocalizedText.Create(l => "  " + D20TestText.Describe(save, SaveLabel(target, Ability.Strength))[l] + $" ({spell.Name[l]})"));
                if (save.Success == true)
                    break;
                Inflict(target, Condition.Restrained, spell.Name);
                target.ConcentrationBy = pc.Id;
                target.SpellConditions = [.. target.SpellConditions, nameof(Condition.Restrained)];
                target.EnsnaredDice = plan.Dice(smite.Damage);
                break;
            }
            case "shining":
                target.Shining = true;
                target.ConcentrationBy = pc.Id;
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
        if (c.EnsnaredDice is { } ensnared && !c.Dead && c.Conditions.Has(Condition.Restrained) && _catalog.Spells.TryGetValue("ensnaring-strike", out var vines))
        {
            var (value, text) = RollDamage(DiceExpression.Parse(ensnared), critical: false, greatWeapon: false);
            Damage(Player, SpellSource(vines, DamageType.Piercing), c, value, DamageType.Piercing, critical: false, LocalizedText.Create(l => $"{vines.Name[l]} {text}"));
        }
    }

    // ───────────── Ranger ─────────────

    /// <summary>Marking spells: Hunter's Mark (Force) and Hex (Necrotic), 1d6 more when the player character hits the creature with an attack roll.</summary>
    private static readonly (string Id, DamageType Type)[] MarkSpells = [("hunters-mark", DamageType.Force), ("hex", DamageType.Necrotic)];

    private static bool IsMarkedBy(Combatant c, string spellId) => spellId == "hex" ? c.Hexed : c.Marked;

    private static void SetMark(Combatant c, string spellId, bool value)
    {
        if (spellId == "hex")
            c.Hexed = value;
        else
            c.Marked = value;
    }

    private void HuntersMarkDamage(Combatant pc, Combatant target, bool critical)
    {
        foreach (var (id, type) in MarkSpells)
        {
            if (target.Dead || !IsMarkedBy(target, id) || !HasEffect(id) || !_catalog.Spells.TryGetValue(id, out var mark))
                continue;
            var (value, text) = RollDamage(DiceExpression.Parse("1d6"), critical, greatWeapon: false);
            Damage(pc, SpellSource(mark, type), target, value, type, critical, LocalizedText.Create(l => $"{mark.Name[l]} {text}"));
        }
    }

    /// <summary>Whether casting a marking spell now only moves the mark (the spell lasts, the marked creature is down): a Bonus Action, no spell slot.</summary>
    private bool MovesHuntersMark(SpellDefinition spell) =>
        spell.Effect is SpellSpecialEffect { Id: "hunters-mark" or "hex" } && HasEffect(spell.Id) && !Enemies.Any(e => IsMarkedBy(e, spell.Id) && !e.Dead);

    private void MoveHuntersMark(SpellDefinition spell, string? targetId)
    {
        EnsureCanAct();
        var pc = Current;
        if (pc.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        var target = Find(targetId ?? throw new LocalizedException("Précisez l’adversaire visé (numéro).", "Specify the targeted enemy (number)."));
        if (target.Dead || target.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        pc.BonusActionUsed = true;
        foreach (var enemy in Enemies)
            SetMark(enemy, spell.Id, false);
        SetMark(target, spell.Id, true);
        Say(LocalizedText.Create(l => l.Pick($"{pc.Name[l]} déplace sa {spell.Name[l]} sur {target.Name[l]} (action Bonus).", $"{pc.Name[l]} moves their {spell.Name[l]} to {target.Name[l]} (Bonus Action).")));
    }

    /// <summary>Horde Breaker: once per turn, after a weapon attack, the same weapon against another creature at the target's distance.</summary>
    private void HordeBreaker(Combatant pc, AttackOption option, Combatant target)
    {
        if (!pc.IsPlayer || option.ItemId is null || pc.HordeTurn == _turnCounter || IsOver || pc.IsDown || Stats().HordeBreakerSource is null)
            return;
        var other = Enemies.Where(e => e != target && !e.Dead && e.Range == target.Range && option.CanReach(e.Range)).OrderBy(e => e.HitPoints).FirstOrDefault();
        if (other is null)
            return;
        pc.HordeTurn = _turnCounter;
        ResolveAttack(pc, option, other, AttackKind.HordeBreaker);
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

    /// <summary>
    /// Null when the current character can use Lay On Hands now (Bonus Action, Hit Points missing, pool not empty), on
    /// themselves or on <paramref name="targetId"/>, another character of the party.
    /// </summary>
    public LocalizedText? CanLayOnHands(string? targetId = null) => Try(() => PrepareLayOnHands(targetId));

    private (LimitedUse Pool, Combatant Target) PrepareLayOnHands(string? targetId)
    {
        EnsureCanAct();
        var pc = Current;
        var target = targetId is null ? pc : Find(targetId);
        if (!target.IsPlayer || target.Dead)
            throw new LocalizedException("Cible invalide : un membre du groupe.", "Invalid target: a member of the party.");
        if (!pc.IsPlayer || Stats().LayOnHands is not { } pool)
            throw new LocalizedException("Aptitude Imposition des mains absente.", "No Lay On Hands feature.");
        if (Stats().RemainingUses(pool) == 0)
            throw new LocalizedException("La réserve d’Imposition des mains est vide (Repos long nécessaire).", "The Lay On Hands pool is empty (Long Rest needed).");
        if (pc.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        if (target.HitPoints >= target.MaxHitPoints)
            throw new LocalizedException(target == pc
                ? new LocalizedText("Vous avez déjà tous vos points de vie.", "You already have all your Hit Points.")
                : LocalizedText.Create(l => l.Pick($"{target.Name[l]} a déjà tous ses points de vie.", $"{target.Name[l]} already has all their Hit Points.")));
        return (pool, target);
    }

    /// <summary>
    /// Lay On Hands (Bonus Action): restores up to <paramref name="amount"/> Hit Points (default: what is missing) from the
    /// pool, to the current character or <paramref name="targetId"/>.
    /// </summary>
    public void LayOnHands(int? amount = null, string? targetId = null)
    {
        var (pool, target) = PrepareLayOnHands(targetId);
        var pc = Current;
        int spent = Math.Min(Math.Min(amount ?? int.MaxValue, Stats().RemainingUses(pool)), target.MaxHitPoints - target.HitPoints);
        if (spent <= 0)
            throw new LocalizedException("Nombre de points de vie invalide.", "Invalid number of Hit Points.");
        pc.BonusActionUsed = true;
        ActorSheet = ActorSheet.WithExpendedUse(pool.Id, spent);
        int healed = Heal(target, spent);
        int left = Stats().RemainingUses(pool);
        var who = target == pc ? LocalizedText.Empty : LocalizedText.Create(l => " → " + target.Name[l]);
        Say(LocalizedText.Create(l => l.Pick($"{pc.Name[l]} — {pool.Name[l]}{who[l]} : +{healed} PV ({target.HitPoints}/{target.MaxHitPoints}), {left} PV restants dans la réserve.",
            $"{pc.Name[l]} — {pool.Name[l]}{who[l]}: +{healed} HP ({target.HitPoints}/{target.MaxHitPoints}), {left} HP left in the pool.")));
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
        ActorSheet = ActorSheet.WithExpendedUse(feature.Id);
        pc.SacredWeapon = true;
        int bonus = Math.Max(1, Stats().AbilityModifier(Ability.Charisma));
        Say(LocalizedText.Create(l => l.Pick($"{pc.Name[l]} — {feature.Name[l]}, Arme sacrée : +{bonus} aux jets d’attaque avec ses armes de corps à corps, qui émettent une Lumière vive (10 minutes).",
            $"{pc.Name[l]} — {feature.Name[l]}, Sacred Weapon: +{bonus} to attack rolls with their melee weapons, which shed Bright Light (10 minutes).")));
    }
}
