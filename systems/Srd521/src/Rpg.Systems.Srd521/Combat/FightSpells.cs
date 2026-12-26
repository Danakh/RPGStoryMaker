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
/// Spells in fights (player character only). Zones simplify areas: a cone or cube from the caster hits every enemy in melee,
/// a sphere or square aimed at an enemy hits every enemy at its distance. Lasting effects live in the sheet's ActiveSpells;
/// conditions inflicted by a Concentration spell end with it.
/// </summary>
public sealed partial class Fight
{
    /// <summary>
    /// Spells the <see cref="Actor"/> could cast in a fight (cantrips and prepared spells with a combat effect; Spare the Dying
    /// only with companions, to stabilize one of the party).
    /// </summary>
    public IReadOnlyList<CharacterSpell> CombatSpells() =>
        Stats().Spells.Where(s => s.Spell.Effect is not null && s.Spell.CastingTime is SpellCastingTime.Action or SpellCastingTime.BonusAction
            && UsableInThisFight(s.Spell)).ToList();

    /// <summary>A special spell with a use in this fight (its handler says so); every other spell.</summary>
    private bool UsableInThisFight(SpellDefinition spell) =>
        SpecialOf(spell) is not { } special || !special.NoUseInFights && special.Offered?.Invoke(this) != false;

    /// <summary>Whether the spell may target a character of the party (healing, Spare the Dying); without a target, the caster (or the first one dying).</summary>
    public static bool TargetsAlly(SpellDefinition spell) => spell.Effect is SpellHealEffect || SpecialOf(spell)?.TargetsAlly == true
        || (spell.Effect is SpellSpecialEffect special && Spellcasting.AllyEffects.Contains(special.Id));

    /// <summary>Party characters at 0 Hit Points still making death saving throws.</summary>
    public IEnumerable<Combatant> Dying => Party.Where(p => p.HitPoints == 0 && !p.Dead && !p.Stable);

    /// <summary>Whether the spell needs an enemy target (attacks, single or group saves, Magic Missile).</summary>
    public static bool NeedsTarget(SpellDefinition spell) => spell.Effect switch
    {
        SpellAttackEffect or SpellMissilesEffect or SpellRaysEffect => true,
        SpellSaveEffect save => save.Area is not (SpellArea.Melee or SpellArea.Near),
        SpellSpecialEffect => SpecialOf(spell)?.NeedsEnemy == true,
        _ => false,
    };

    /// <summary>
    /// Null when the player character can cast <paramref name="spellId"/> now (at <paramref name="targetId"/> if it needs one,
    /// with a spell slot of <paramref name="slotLevel"/> if given).
    /// </summary>
    public LocalizedText? CanCast(string spellId, string? targetId, int? slotLevel = null, string? metamagic = null, bool scroll = false)
    {
        try
        {
            PrepareCast(spellId, targetId, slotLevel, metamagic, scroll);
            return null;
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
    }

    /// <summary>How the player character would cast <paramref name="spellId"/> now (cost, slot level), or null when it can't.</summary>
    public CastPlan? PlanCast(string spellId, string? targetId, int? slotLevel = null)
    {
        try
        {
            return PrepareCast(spellId, targetId, slotLevel).Plan;
        }
        catch (LocalizedException)
        {
            return null;
        }
    }

    /// <summary>The same, with where a spell with an area would fall on a map.</summary>
    private (CastPlan Plan, AreaPlacement? Placed)? PlanPlacedCast(string spellId, string? targetId)
    {
        try
        {
            var (plan, _, placed) = PrepareCast(spellId, targetId, null);
            return (plan, placed);
        }
        catch (LocalizedException)
        {
            return null;
        }
    }

    private (CastPlan Plan, Combatant? Target, AreaPlacement? Placed) PrepareCast(string spellId, string? targetId, int? slotLevel, string? metamagic = null, bool scroll = false)
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer)
            throw new LocalizedException("Seul le personnage lance des sorts.", "Only the character casts spells.");
        if (pc.Raging)
            throw new LocalizedException("Impossible de lancer un sort en Rage.", "Cannot cast spells while raging.");
        // Beast Spells (Druid level 18) lifts this restriction; the SRD's exception for a costly or consumed Material
        // component is told, not enforced (the engine does not track regular Material components either).
        if (pc.WildShapeForm is not null && Stats().BeastSpellsSource is null)
            throw new LocalizedException("Impossible de lancer un sort sous une Forme sauvage.", "Cannot cast spells in a Wild Shape form.");
        var spell = Spellcasting.Find(_catalog, spellId)
            ?? throw new LocalizedException($"Sort inconnu : « {spellId} ».", $"Unknown spell: \"{spellId}\".");
        if (spell.CastingTime is SpellCastingTime.Reaction || spell.CastingTime >= SpellCastingTime.Minute)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{spell.Name[l]} ne se lance pas ainsi en combat{(spell.CastingTime == SpellCastingTime.Reaction && spell.Effect is not null ? " (Réaction automatique)" : "")}.",
                $"{spell.Name[l]} is not cast this way in a fight{(spell.CastingTime == SpellCastingTime.Reaction && spell.Effect is not null ? " (automatic Reaction)" : "")}.")));
        if (SpecialOf(spell) is { } special && (special.NoUseInFights || special.Offered?.Invoke(this) == false))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{spell.Name[l]} n’a pas d’usage dans ce combat.", $"{spell.Name[l]} has no use in this fight.")));
        if (slotLevel is not null && spell.IsCantrip)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{spell.Name[l]} est un sort mineur, sans emplacement.", $"{spell.Name[l]} is a cantrip, it uses no spell slot.")));
        if (scroll && slotLevel is not null)
            throw new LocalizedException("Un parchemin se lit au niveau de son sort.", "A scroll is read at its spell’s level.");
        var plan = _interventionPlan ?? (scroll ? Spellcasting.PlanScroll(Stats(), spell) : Spellcasting.Plan(Stats(), spell, ritual: false, slotLevel));
        var meta = CheckMetamagics(spell, metamagic);
        bool bonus = spell.CastingTime == SpellCastingTime.BonusAction || Uses(meta, "quickened");

        if (bonus ? pc.BonusActionUsed : pc.ActionUsed)
            throw new LocalizedException(bonus
                ? new LocalizedText("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.")
                : new LocalizedText("L’action de ce tour est déjà utilisée.", "This turn’s action is already used."));
        if (!bonus && pc.SurgeUsed)
            throw new LocalizedException("L’action donnée par Fougue ne peut pas être l’action Magie.", "The action given by Action Surge cannot be the Magic action.");
        if (plan.Cost == CastCost.Slot && pc.SlotSpentTurn == _turnCounter)
            throw new LocalizedException("Un seul emplacement de sort peut être dépensé par tour.", "Only one spell slot can be expended per turn.");
        if (spell.Effect is SpellSmiteEffect && pc.PendingSmite == spell.Id && pc.PendingSmiteSlot == slotLevel)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{spell.Name[l]} est déjà prêt.", $"{spell.Name[l]} is already readied.")));

        Combatant? target = null;
        AreaPlacement? placed = null;
        if (TargetsAlly(spell))
        {
            bool stabilize = SpecialOf(spell)?.TargetsDying == true;
            bool revive = SpecialOf(spell)?.TargetsDead == true;
            // An enemy given as the target (the single enemy chosen by default by commands) is ignored.
            target = targetId is not null && Find(targetId) is { IsPlayer: true } ally ? ally : stabilize ? Dying.FirstOrDefault() : revive ? Fallen.FirstOrDefault() : null;
            if (stabilize && target is null)
                throw new LocalizedException("Personne n’est mourant dans le groupe.", "Nobody of the party is dying.");
            if (revive)
            {
                if (target is null || !target.Dead)
                    throw new LocalizedException("Personne n’est mort depuis moins d’une minute dans le groupe.", "Nobody of the party died within the last minute.");
                if (!Fallen.Contains(target))
                    throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est mort depuis trop longtemps.", $"{target.Name[l]} has been dead for too long.")));
                if (spell.MaterialCostGp is { } cost && plan.Cost != CastCost.Scroll && !CanPayComponent(cost))
                    throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                        $"{spell.Name[l]} demande {spell.Material![l]} : le groupe n’a pas {cost} po.", $"{spell.Name[l]} needs {spell.Material![l]}: the party doesn’t have {cost} GP.")));
            }
            else if (target is not null && (!target.IsPlayer || target.Dead))
                throw new LocalizedException("Cible invalide : un membre du groupe.", "Invalid target: a member of the party.");
            if (stabilize && (target!.HitPoints > 0 || target.Stable))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} n’est pas mourant.", $"{target.Name[l]} is not dying.")));
            if (target == pc)
                target = null;
            if (target is not null && plan.SelfOnly)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{plan.Spell.Source[l]} ne lance {spell.Name[l]} que sur son porteur.", $"{plan.Spell.Source[l]} casts {spell.Name[l]} only on its wearer.")));
            if (target is null && spell.Effect is SpellSpecialEffect { Id: "warding-bond" })
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{spell.Name[l]} se lance sur un autre membre du groupe.", $"{spell.Name[l]} is cast on another member of the party.")));
            // On a map, the ally must be within the spell's range and in sight.
            if (Grid is not null && target is not null)
            {
                int reach = Math.Max(Reach, (spell.RangeFeet ?? 0) is > 5 and var far ? Uses(meta, "distant") ? 2 * far : far : Uses(meta, "distant") ? 30 : Reach);
                if (Distance(pc, target) > reach)
                    throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                        $"{target.Name[l]} est hors de portée de {spell.Name[l]} ({SpellText.Range(spell)[l]}).", $"{target.Name[l]} is out of range of {spell.Name[l]} ({SpellText.Range(spell)[l]}).")));
                if (BehindTotalCover(target, Distance(pc, target), pc) is { } unseen)
                    throw new LocalizedException(unseen);
            }
            if (SpecialOf(spell)?.Check?.Invoke(this, target ?? pc, spell) is { } cannot)
                throw new LocalizedException(cannot);
        }
        // On a map, an area is aimed at a square, or laid to catch the enemy named, or the most enemies.
        else if (Grid is not null && spell.Effect?.Shape is not null)
        {
            if (Aimed is null && targetId is not null)
            {
                target = Find(targetId);
                if (target.Dead || target.OnPartySide || Absent(target))
                    throw new LocalizedException("Cible invalide.", "Invalid target.");
                if (CharmedAgainst(pc, target))
                    throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{pc.Name[l]}, charmé, ne peut pas viser {target.Name[l]}.", $"{pc.Name[l]}, charmed, can’t target {target.Name[l]}.")));
            }
            if (SpecialOf(spell)?.Check?.Invoke(this, target ?? pc, spell) is { } useless)
                throw new LocalizedException(useless);
            placed = PlaceSpell(pc, plan, target, Aimed, Uses(meta, "distant"), Uses(meta, "careful")) ?? throw new LocalizedException(LocalizedText.Create(l => target is not null
                ? l.Pick($"{spell.Name[l]} ne peut pas atteindre {target.Name[l]} d’ici.", $"{spell.Name[l]} cannot reach {target.Name[l]} from here.")
                : l.Pick($"Aucun adversaire connu à portée de {spell.Name[l]}.", $"No known enemy within reach of {spell.Name[l]}.")));
        }
        else if (NeedsTarget(spell))
        {
            if (targetId is null)
                throw new LocalizedException("Précisez l’adversaire visé (numéro).", "Specify the targeted enemy (number).");
            target = Find(targetId);
            if (target.Dead || target.IsPlayer)
                throw new LocalizedException("Cible invalide.", "Invalid target.");
            if (SwallowBlocks(pc, target) is { } swallowed)
                throw new LocalizedException(swallowed);
            if (CharmedAgainst(pc, target))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{pc.Name[l]}, charmé, ne peut pas viser {target.Name[l]}.", $"{pc.Name[l]}, charmed, can’t target {target.Name[l]}.")));
            if (Absent(target))
                throw new LocalizedException("Cible invalide.", "Invalid target.");
            int range = spell.Effect is SpellAttackEffect { Melee: true, Rider: not "spiritualWeapon" } ? 5
                : (spell.Effect as SpellSaveEffect)?.ReachFeet ?? spell.RangeFeet ?? 0;
            // Distant Spell: the range doubles (Touch: 30 feet).
            if (Uses(meta, "distant"))
                range = range <= 5 ? 30 : range * 2;
            if (DistanceTo(target) > Math.Max(range, 5))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{target.Name[l]} est hors de portée de {spell.Name[l]} ({SpellText.Range(spell)[l]}).",
                    $"{target.Name[l]} is out of range of {spell.Name[l]} ({SpellText.Range(spell)[l]}).")));
            if (BehindTotalCover(target, DistanceTo(target)) is { } hidden && range > 5)
                throw new LocalizedException(hidden);
            if (SpecialOf(spell)?.Check?.Invoke(this, target, spell) is { } nothing)
                throw new LocalizedException(nothing);
            if (spell.Effect is SpellSaveEffect { CreatureType: { } type } && target.Monster?.IsOfType(type) != true)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{spell.Name[l]} ne fonctionne que sur un {CreatureTypeName(type)[l]} : {target.Name[l]} n’en est pas un.",
                    $"{spell.Name[l]} only works on a {CreatureTypeName(type)[l]}: {target.Name[l]} is not one.")));
        }
        else if (SpecialOf(spell)?.Check?.Invoke(this, pc, spell) is { } blocked)
        {
            throw new LocalizedException(blocked);
        }
        else if (spell.Effect is SpellSaveEffect { Area: SpellArea.Near } nearSave && !Enemies.Any(e => !e.Dead && InNear(e, nearSave)))
        {
            int reach = nearSave.ReachFeet ?? NearFeet;
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Aucun adversaire à {RulesText.Distance(reach, l)} ou moins pour {spell.Name[l]}.", $"No enemy within {reach} feet for {spell.Name[l]}.")));
        }
        else if (spell.Effect is SpellSaveEffect { Area: SpellArea.Melee } && !Enemies.Any(e => !e.Dead && InMelee(e)))
        {
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Aucun adversaire au contact pour {spell.Name[l]}.", $"No enemy in melee for {spell.Name[l]}.")));
        }
        return (plan, target, placed);
    }

    /// <summary>
    /// The player character casts a spell (at an enemy for spells that need a target), with the lowest spell slot left
    /// or one of <paramref name="slotLevel"/> (a higher-level slot strengthens some spells).
    /// </summary>
    public void CastSpell(string spellId, string? targetId = null, int? slotLevel = null, string? metamagic = null, bool scroll = false, bool overchannel = false)
    {
        if (!scroll && slotLevel is null && Spellcasting.Find(_catalog, spellId) is { } moved && MovesHuntersMark(moved))
        {
            MoveHuntersMark(moved, targetId);
            return;
        }
        var (plan, target, placed) = PrepareCast(spellId, targetId, slotLevel, metamagic, scroll);
        var pc = Current;
        var spell = plan.Spell.Spell;
        var meta = CheckMetamagics(spell, metamagic);
        bool overchanneling = CheckOverchannel(spell, plan, overchannel);
        // A scroll of a spell beyond the reader's slots: an ability check, or the spell vanishes and the action is lost.
        if (plan.ScrollCheckDc is { } scrollDc)
        {
            var check = D20TestResolver.Resolve(Stats().BuildTest(D20TestSpec.Check(plan.Spell.Ability, scrollDc)), _random);
            Say(LocalizedText.Create(l => $"{pc.Name[l]} — " + D20TestText.Describe(check, LocalizedText.Create(x => x.Pick($"Test {RulesText.OfAbility(plan.Spell.Ability)} (parchemin de {spell.Name[x]})",
                $"{RulesText.Name(plan.Spell.Ability)[x]} check (scroll of {spell.Name[x]})")))[l]));
            if (check.Success != true)
            {
                ActorSheet = Equipment.Remove(ActorSheet, plan.ScrollId!);
                pc.ActionUsed = true;
                pc.AttacksLeft = 0;
                Say(LocalizedText.Create(l => l.Pick($"Le sort s’efface du parchemin sans effet.", $"The spell vanishes from the scroll with no effect.")));
                return;
            }
        }
        // A smite is cast right after a melee hit: readied now, cast (and paid) by the hit.
        if (spell.Effect is SpellSmiteEffect)
        {
            PrepareSmite(pc, plan, slotLevel);
            return;
        }
        if (spell.CastingTime == SpellCastingTime.BonusAction || Uses(meta, "quickened"))
            pc.BonusActionUsed = true;
        else
        {
            pc.ActionUsed = true;
            pc.AttacksLeft = 0;
        }
        if (plan.Cost == CastCost.Slot)
            pc.SlotSpentTurn = _turnCounter;
        if (spell.Concentration)
            pc.ExtendedConcentration = false;
        // A monster's Counterspell (Protective Magic): the spell dissipates and the action is wasted, but not the slot.
        if (MonsterCounterspell(pc, spell))
        {
            CheckOutcome();
            return;
        }

        var previous = ConcentrationSpell();
        bool wasActive = HasEffect(spell.Id);
        // Lasting effects kept on another member: the previous Concentration's (on oneself or elsewhere) end with it.
        var previousHolders = previous is null ? [] : ReceivedFrom(pc, previous.Id);
        ActorSheet = Spellcasting.Cast(ActorSheet, plan, Stats(), _random);
        if (spell.Concentration && previous is not null)
        {
            ClearConcentrationConditions();
            if (previous.Id != spell.Id)
                SpecialOf(previous)?.Ended?.Invoke(this, pc);
            DropOrphanedSpells(previous, previousHolders);
        }
        Say(LocalizedText.Create(l => $"{pc.Name[l]} {l.Pick("lance", "casts")} {spell.Name[l]} ({plan.CostText[l]})"
            + (target is null ? "" : $" → {target.Name[l]}") + "."));
        // Wish's stress (Magic.Wish): every spell cast afterwards, Wish included, deals Necrotic damage per its level.
        ApplyWishStress(pc, spell);
        // A lasting spell on another member of the party: the effect is theirs, the caster keeps up the Concentration.
        if (target is { IsPlayer: true } ally && ally != pc && spell.Effect is SpellSpecialEffect { Id: var allyEffect } && Spellcasting.AllyEffects.Contains(allyEffect))
        {
            bool allyHad = HasEffect(ally, spell.Id);
            ActorSheet = Spellcasting.CastOnAnother(ActorSheet, spell, wasActive);
            ally.Sheet = Spellcasting.Receive(ally.Sheet, plan, pc.Sheet.Name, _catalog);
            As(ally, () =>
            {
                if (!allyHad && allyEffect != "aid")
                    SpecialOf(spell)?.Started?.Invoke(this, ally);
                if (allyEffect == "aid")
                    ally.MaxHitPoints = Stats().MaxHitPoints;
                if (allyEffect is "invisibility" or "greater-invisibility")
                    ally.Conditions = ally.Conditions.With(Condition.Invisible);
                RefreshPlayerArmorClass();
            });
            if (allyEffect == "aid" && !allyHad)
                ally.HitPoints += Spellcasting.AidHitPointsOf(ally.Sheet, _catalog);
            RefreshPlayerArmorClass();
            Say(LocalizedText.Create(l => l.Pick($"  {spell.Name[l]} : l’effet est sur {ally.Name[l]} (CA {ally.ArmorClass}, {ally.HitPoints}/{ally.MaxHitPoints} PV){(spell.Concentration ? $", Concentration de {pc.Name[l]}" : "")}.",
                $"  {spell.Name[l]}: the effect is on {ally.Name[l]} (AC {ally.ArmorClass}, {ally.HitPoints}/{ally.MaxHitPoints} HP){(spell.Concentration ? $", {pc.Name[l]}’s Concentration" : "")}.")));
            CheckOutcome();
            return;
        }
        foreach (var option in meta)
            ApplyMetamagic(pc, spell, option);

        int ability = Stats().AbilityModifier(plan.Spell.Ability);
        // Innate Sorcery: +1 to the save DC of Sorcerer spells.
        int dc = plan.FixedDc ?? CreatureOf(Actor).SpellSaveDc(plan.Spell.Ability) + (InnateFor(plan.Spell) ? 1 : 0);
        // A lasting effect that starts now (Aid's Hit Points, Haste's movement this turn).
        if (!wasActive)
            SpecialOf(spell)?.Started?.Invoke(this, pc);
        // A monster warded by Sanctuary: a harmful spell aimed at it may be lost (attack rolls are checked by the attack).
        bool warded = target is { IsEnemy: true, SanctuaryDc: > 0 } && placed is null
            && (spell.Effect is SpellSaveEffect or SpellMissilesEffect || SpecialOf(spell) is { NeedsEnemy: true })
            && StoppedByMonsterSanctuary(pc, target);
        int overchannelUses = overchanneling ? BeginOverchannel(spell) : 0;
        int targetHpBefore = target?.HitPoints ?? 0;
        switch (warded ? null : spell.Effect)
        {
            case SpellAttackEffect attack:
                SpellAttack(pc, plan, attack, target!);
                break;
            case SpellMissilesEffect missiles:
                Missiles(pc, plan, missiles, target!);
                break;
            case SpellRaysEffect rays:
                Rays(pc, plan, rays, target!);
                break;
            case SpellHealEffect heal:
                HealSpell(pc, plan, heal, ability, target);
                break;
            case SpellSaveEffect save:
                SaveSpell(pc, plan, save, dc, target, placed);
                break;
            case SpellSpecialEffect:
                SpecialOf(spell)?.Cast(this, new SpecialCast(pc, plan, dc, target) { Placed = placed });
                break;
        }
        if (overchanneling)
            EndOverchannel(pc, spell, plan.SlotLevel, overchannelUses);
        // Improved Blessed Strikes (Cleric level 14), Potent Spellcasting option: Temporary Hit Points on a damaging cantrip.
        ImprovedPotentSpellcastingTempHp(pc, plan, target, targetHpBefore);
        ClearMetamagic();
        // Invisibility ends right after the character casts another spell.
        if (spell.Effect is not SpellSpecialEffect { Id: var cast } || !Spellcasting.InvisibilityEffects.Contains(cast))
            EndInvisibility();
        if (spell.Components.Contains('V'))
            EndHiding(pc, new("sort à composante verbale", "spell with a Verbal component"));
        RefreshPlayerArmorClass();
        CheckOutcome();
    }

    // ───────────── Effects ─────────────

    /// <summary>
    /// A healing spell of the party (<paramref name="heal"/>, cast with <paramref name="plan"/>): its <see cref="HealEffect"/>
    /// rolled once — maxed by Supreme Healing —, plus the spellcasting modifier (<paramref name="ability"/>) and Disciple of
    /// Life, for the target or the caster, or every wounded character of the party (Mass Healing Word, Mass Cure Wounds).
    /// </summary>
    private void HealSpell(Combatant pc, CastPlan plan, SpellHealEffect heal, int ability, Combatant? target)
    {
        var healing = heal.Healing(plan);
        var (rolled, values) = healing.Roll(_random, Stats().SupremeHealingSource is not null);
        int modifier = heal.AddModifier ? ability : 0;
        int disciple = DiscipleOfLife(plan);
        int amount = HealEffect.Amount(rolled, modifier) + disciple;
        var healedOnes = heal.Mass && Companions.Count > 0
            ? Party.Where(p => !p.Dead && p.HitPoints < p.MaxHitPoints).DefaultIfEmpty(pc).ToList()
            : [target ?? pc];
        var results = healedOnes.Select(who => (Who: who, Healed: Heal(who, amount))).ToList();
        BlessedHealer(pc, plan, healedOnes);
        Say(LocalizedText.Create(l => $"  {healing.Dice} {values} {RulesText.Signed(modifier)}{DiscipleText(disciple)[l]} = {amount}"
            + (results.Count == 1 && results[0].Who == pc
                ? l.Pick($" → +{results[0].Healed} PV ({pc.HitPoints}/{pc.MaxHitPoints}).", $" → +{results[0].Healed} HP ({pc.HitPoints}/{pc.MaxHitPoints}).")
                : " → " + string.Join(", ", results.Select(r => l.Pick($"{r.Who.Name[l]} +{r.Healed} PV ({r.Who.HitPoints}/{r.Who.MaxHitPoints})", $"{r.Who.Name[l]} +{r.Healed} HP ({r.Who.HitPoints}/{r.Who.MaxHitPoints})"))) + ".")));
    }


    /// <summary>Disciple of Life: 2 + the slot's level more Hit Points for a healing spell cast with a spell slot; else 0.</summary>
    private int DiscipleOfLife(CastPlan plan) => Spellcasting.DiscipleOfLife(Stats(), plan);

    /// <summary>Healing spells with an effect of their own (not a <see cref="SpellHealEffect"/>), weighed by <see cref="ExpectedHealing"/>.</summary>
    internal static readonly IReadOnlySet<string> SpecialHeals = new HashSet<string> { "heal", "power-word-heal", "mass-heal" };

    /// <summary>
    /// The Hit Points a healing spell cast now by the current combatant at <paramref name="slotLevel"/> (null: its usual
    /// cost) would restore on average — never more than what is missing; for a mass healing, the total over the wounded
    /// of the party —, and the cast's plan; null when it cannot be cast so.
    /// </summary>
    internal (double Amount, CastPlan Plan)? ExpectedHealing(string spellId, string? targetId, int? slotLevel)
    {
        if (PlanCast(spellId, targetId, slotLevel) is not { } plan)
            return null;
        var patient = targetId is null ? Current : Find(targetId);
        static double Missing(Combatant c) => c.Dead ? 0 : c.MaxHitPoints - c.HitPoints;
        double? amount = plan.Spell.Spell.Effect switch
        {
            SpellHealEffect heal => HealEffectAmount(plan, heal) is var each && heal.Mass && Companions.Count > 0
                ? Party.Where(p => !p.Dead && p.HitPoints < p.MaxHitPoints).Sum(p => Math.Min(each, Missing(p)))
                : Math.Min(each, Missing(patient)),
            SpellSpecialEffect { Id: "heal" } => Math.Min(70 + plan.ExtraHitPoints, Missing(patient)),
            SpellSpecialEffect { Id: "power-word-heal" } => Missing(patient),
            SpellSpecialEffect { Id: "mass-heal" } => Math.Min(700, Party.Sum(Missing)),
            _ => null,
        };
        return amount is { } value ? (value, plan) : null;
    }

    /// <summary>What a <see cref="SpellHealEffect"/> heals each creature on average (Supreme Healing: the dice's maximum).</summary>
    private double HealEffectAmount(CastPlan plan, SpellHealEffect heal)
    {
        var dice = DiceExpression.Parse(plan.Dice(heal.Dice));
        return (Stats().SupremeHealingSource is not null ? dice.Maximum : AttackOption.Average(dice))
            + (heal.AddModifier ? Stats().AbilityModifier(plan.Spell.Ability) : 0) + DiscipleOfLife(plan);
    }

    private static LocalizedText DiscipleText(int bonus) =>
        bonus == 0 ? LocalizedText.Empty : LocalizedText.Create(l => l.Pick($" +{bonus} Disciple de la Vie", $" +{bonus} Disciple of Life"));

    private int CantripDice(SpellDefinition spell) => spell.IsCantrip ? 1 + (ActorSheet.Level >= 5 ? 1 : 0) + (ActorSheet.Level >= 11 ? 1 : 0) + (ActorSheet.Level >= 17 ? 1 : 0) : 1;

    private DiceExpression ScaledDice(SpellDefinition spell, string damage)
    {
        var dice = DiceExpression.Parse(damage);
        int factor = CantripDice(spell);
        return factor == 1 ? dice : DiceExpression.Parse(string.Join("+", Enumerable.Repeat(damage, factor)));
    }

    /// <summary>The spell as an attack option: spell attack bonus, damage dice, no ability modifier to damage.</summary>
    internal AttackOption SpellAttackOption(CharacterSpell known) => SpellAttackOption(known, 0);

    /// <param name="extraLevels">Spell slot levels above the spell's (more damage dice for some spells).</param>
    internal AttackOption SpellAttackOption(CharacterSpell known, int extraLevels)
    {
        var spell = known.Spell;
        var caster = Actor;
        var attack = spell.Effect switch
        {
            SpellRaysEffect rays => new SpellAttackEffect(false, rays.Damage, rays.DamageType, AddModifier: rays.Beams && Stats().AgonizingBlastSource is not null),
            _ => (SpellAttackEffect)spell.Effect!,
        };
        return new AttackOption
        {
            Id = "spell:" + spell.Id,
            Name = spell.Name,
            Melee = attack.Melee,
            RangeNormal = attack.Melee ? null : spell.RangeFeet,
            RangeLong = attack.Melee ? null : spell.RangeFeet,
            BuildTest = () =>
            {
                // An item's own attack bonus (Circlet of Blasting) replaces the caster's.
                var setup = known.FixedAttackBonus is { } fixedBonus
                    ? StatsOf(caster).BuildSpellAttack(known.Ability, new(known.Source, fixedBonus))
                    : CreatureOf(caster).SpellAttack(known.Ability);
                if (InnateFor(known))
                    setup.AddAdvantage(new("Sorcellerie innée", "Innate Sorcery"), RollMode.Advantage);
                return setup;
            },
            // Eldritch Blast: more beams, not more dice.
            DamageDice = spell.Effect is SpellRaysEffect { Beams: true } ? DiceExpression.Parse(attack.Damage) : ScaledDice(spell, attack.Burst is null ? SpellUpcast.AddDice(attack.Damage, spell.Upcast?.Dice, extraLevels) : attack.Damage),
            // Elemental Affinity, Empowered Evocation: one damage roll (a ray of several is handled by Rays).
            DamageBonus = (attack.AddModifier ? Stats().AbilityModifier(known.Ability) : 0) + PotentSpellcastingBonus(known)
                + (spell.Effect is SpellAttackEffect ? SpellExtraDamage(known, attack.DamageType) : 0),
            DamageType = attack.DamageType,
            SpellId = spell.Id,
        };
    }

    /// <summary>
    /// Expected damage of a damaging single-target save cantrip (Sacred Flame…) against <paramref name="target"/>, for tactics:
    /// chance of a failed save × average damage (half on a success when the spell or Potent Cantrip says so); 0 when it cannot be cast at it.
    /// </summary>
    internal double ExpectedSaveCantripDamage(CharacterSpell known, Combatant target)
    {
        if (known.Spell is not { IsCantrip: true, Effect: SpellSaveEffect { Area: SpellArea.Single, Damage: { } damage, DamageType: { } type } save }
            || target.Monster is null || CanCast(known.Spell.Id, target.Id) is not null)
            return 0;
        int dc = Stats().SpellSaveDc(known.Ability) + (InnateFor(known) ? 1 : 0);
        int bonus = CreatureOf(target).SavingThrowModifier(save.Ability);
        double fail = Math.Clamp((dc - bonus - 1) / 20.0, 0.05, 0.95);
        if (target.Dodging && save.Ability == Ability.Dexterity)
            fail *= fail;
        double average = AttackOption.Average(ScaledDice(known.Spell, damage)) * DefenseFactor(target, type);
        bool half = save.HalfOnSuccess || Stats().PotentCantripSource is not null;
        return average * (fail + (half ? (1 - fail) / 2 : 0));
    }

    /// <summary>
    /// Expected damage of a damaging spell of level 1 or more cast now with the Magic action at <paramref name="target"/>, for
    /// tactics: over every enemy it would reach (area spells), never more than their Hit Points left; 0 when it cannot be cast,
    /// deals no damage or is not an action.
    /// </summary>
    internal double ExpectedSpellDamage(CharacterSpell known, Combatant target)
    {
        var spell = known.Spell;
        if (spell.IsCantrip || spell.CastingTime != SpellCastingTime.Action || target.Monster is null
            || spell.Effect is not (SpellAttackEffect or SpellMissilesEffect or SpellRaysEffect or SpellSaveEffect { Damage: not null } or SpellSpecialEffect { Id: SpiritGuardiansId }))
            return 0;
        if (PlanPlacedCast(spell.Id, NeedsTarget(spell) ? target.Id : null) is not var (plan, placed))
            return 0;
        switch (spell.Effect)
        {
            case SpellMissilesEffect missiles:
            {
                int count = missiles.Count + (spell.Upcast?.Count ?? 0) * plan.ExtraLevels;
                return Math.Min(target.HitPoints, count * AttackOption.Average(DiceExpression.Parse(plan.Dice(missiles.Damage))) * DefenseFactor(target, missiles.DamageType));
            }
            case SpellRaysEffect rays:
            {
                int count = rays.Count + (spell.Upcast?.Count ?? 0) * plan.ExtraLevels;
                var option = SpellAttackOption(known, plan.ExtraLevels);
                return Math.Min(target.HitPoints + 1, count * ExpectedDamage(Actor, option, target, Distance(Actor, target)));
            }
            case SpellAttackEffect:
            {
                var option = SpellAttackOption(known, plan.ExtraLevels);
                return CheckAttack(Actor, option, target) is null ? Math.Min(target.HitPoints, ExpectedDamage(Actor, option, target, Distance(Actor, target))) : 0;
            }
            case SpellSaveEffect { Damage: { } damage, DamageType: { } type } save:
            {
                // On a map, the friends caught count against the spell.
                var spared = placed is null ? [] : Spared(Actor, placed, SparedCount(plan, careful: false));
                var reached = placed is not null ? placed.Caught.Except(spared).ToList() : save.Area switch
                {
                    SpellArea.Melee => Enemies.Where(e => !e.Dead && !Absent(e) && InMelee(e)).ToList(),
                    SpellArea.Near => Enemies.Where(e => !e.Dead && !Absent(e) && InNear(e, save)).ToList(),
                    SpellArea.Group => Enemies.Where(e => !e.Dead && !Absent(e) && Together(e, target)).ToList(),
                    _ => [target],
                };
                int dc = Stats().SpellSaveDc(known.Ability) + (InnateFor(known) ? 1 : 0);
                double average = AttackOption.Average(DiceExpression.Parse(plan.Dice(damage)));
                double total = 0;
                foreach (var enemy in reached.Where(e => e.Monster is not null || placed is not null))
                {
                    double fail = SpellSaveFailChance(enemy, save.Ability, dc);
                    double factor = fail + (save.HalfOnSuccess ? (1 - fail) / 2 : 0);
                    double damageDone = average * DefenseFactor(enemy, type) * factor
                        + (save.ExtraDamage is { } extraDamage && save.ExtraDamageType is { } extraType
                            ? AttackOption.Average(ScaledDice(known.Spell, extraDamage)) * DefenseFactor(enemy, extraType) * factor : 0);
                    total += (enemy.OnPartySide ? -FriendWeight : 1) * Math.Min(enemy.HitPoints, damageDone);
                }
                return total;
            }
            case SpellSpecialEffect { Id: SpiritGuardiansId }:
                return ExpectedSpiritGuardiansDamage(known, plan);
            default:
                return 0;
        }
    }

    /// <summary>The chance a monster fails a saving throw against a spell (Magic Resistance: with Advantage).</summary>
    private double SpellSaveFailChance(Combatant enemy, Ability ability, int dc)
    {
        double fail = Math.Clamp((dc - (enemy.Monster?.SavingThrow(ability) ?? CreatureOf(enemy).SavingThrowModifier(ability)) - 1) / 20.0, 0.05, 0.95);
        return enemy.Monster is { } stats && stats.Traits.OfType<MagicResistanceTrait>().Any() ? fail * fail : fail;
    }

    /// <summary>
    /// Spirit Guardians, weighed by the automatic turn (none while it already lasts): its Radiant damage on each enemy in
    /// melee or coming to fight there, counted for two of their turns (the cast or their arrival, then the end of a turn).
    /// </summary>
    private double ExpectedSpiritGuardiansDamage(CharacterSpell known, CastPlan plan)
    {
        if (HasEffect(SpiritGuardiansId))
            return 0;
        double average = AttackOption.Average(DiceExpression.Parse(SpellUpcast.AddDice("3d8", known.Spell.Upcast?.Dice, plan.ExtraLevels)));
        int dc = Stats().SpellSaveDc(known.Ability);
        return Enemies.Where(e => !e.Dead && !Absent(e) && e.Monster is not null
                && (InMelee(Actor, e) || e.Monster.Attacks.Any(a => a.IsMelee)))
            .Sum(e =>
            {
                double fail = SpellSaveFailChance(e, Ability.Wisdom, dc);
                return Math.Min(e.HitPoints, 2 * average * DefenseFactor(e, DamageType.Radiant) * (fail + (1 - fail) / 2));
            });
    }

    /// <summary>An option standing for a spell in damage logs (no attack roll).</summary>
    internal static AttackOption SpellSource(SpellDefinition spell, DamageType type) => new()
    {
        Id = "spell:" + spell.Id,
        Name = spell.Name,
        Melee = false,
        BuildTest = () => new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, Ability.Intelligence)),
        DamageBonus = 0,
        DamageType = type,
        SpellId = spell.Id,
    };

    private void SpellAttack(Combatant pc, CastPlan plan, SpellAttackEffect attack, Combatant target)
    {
        var known = plan.Spell;
        EndSanctuary(pc);
        var option = SpellAttackOption(known, plan.ExtraLevels);
        // Chromatic Orb, Sorcerous Burst, Transmuted Spell: the elemental type the target fears most.
        if (attack.Rider == "chromatic" || (_transmuted && ElementalTypes.Contains(option.DamageType)))
            option = option with { DamageType = BestElement(target, option.DamageType) };
        int before = target.HitPoints;
        bool hit = ResolveAttack(pc, option, target, AttackKind.Normal);
        AfterSpellAttack(pc, option, attack, target, hit, Stats().SpellSaveDc(known.Ability) + (InnateFor(known) ? 1 : 0), plan.Dice);
        if (hit && attack.Rider == "vampiricTouch")
        {
            DrainLife(pc, known.Spell, before - target.HitPoints);
            Say(LocalizedText.Create(l => l.Pick($"  {known.Spell.Name[l]} : l’attaque peut être répétée à chaque tour par l’action Magie (Concentration).",
                $"  {known.Spell.Name[l]}: the attack can be repeated each turn as a Magic action (Concentration).")));
        }
        if (!hit && known.Spell.IsCantrip && Stats().PotentCantripSource is { } potent && !target.Dead)
        {
            var (value, text) = RollDamage(option.DamageDice!, critical: false, greatWeapon: false);
            if (value / 2 > 0)
                Damage(pc, option, target, value / 2, attack.DamageType, critical: false,
                    LocalizedText.Create(l => $"{text} / 2 ({potent[l]})"));
        }
        if (!hit || target.Dead)
            return;
        var name = known.Spell.Name;
        switch (attack.Rider)
        {
            case "advantageNextAttack":
                // Until the end of the caster's next turn: every other combatant plays once before it.
                target.GuidedUntilTurn = _turnCounter + _order.Count;
                Say(LocalizedText.Create(l => l.Pick($"  {name[l]} : la prochaine attaque contre {target.Name[l]} a l’Avantage.",
                    $"  {name[l]}: the next attack against {target.Name[l]} has Advantage.")));
                break;
            case "slow10":
                target.SlowedBy = pc.Id;
                Say(LocalizedText.Create(l => l.Pick($"  {name[l]} : Vitesse de {target.Name[l]} réduite de {RulesText.Distance(10, l)}.",
                    $"  {name[l]}: {target.Name[l]}’s Speed is reduced by {RulesText.Distance(10, l)}.")));
                break;
            case "spiritualWeapon":
                Say(LocalizedText.Create(l => l.Pick($"  {name[l]} : par une action Bonus aux tours suivants, l’arme attaque de nouveau (Concentration).",
                    $"  {name[l]}: as a Bonus Action on later turns, the weapon attacks again (Concentration).")));
                break;
            case "noOpportunityAttacks":
                target.ReactionUsed = true;
                Say(LocalizedText.Create(l => l.Pick($"  {name[l]} : {target.Name[l]} ne peut pas faire d’attaque d’Opportunité avant son prochain tour.",
                    $"  {name[l]}: {target.Name[l]} can’t make Opportunity Attacks until its next turn.")));
                break;
        }
    }

    private void Missiles(Combatant pc, CastPlan plan, SpellMissilesEffect missiles, Combatant target)
    {
        var known = plan.Spell;
        EndSanctuary(pc);
        // Heat Metal: the dice of a higher slot go to the one dart.
        var dice = DiceExpression.Parse(plan.Dice(missiles.Damage));
        int count = missiles.Count + (known.Spell.Upcast?.Count ?? 0) * plan.ExtraLevels;
        var rolls = Enumerable.Range(0, count).Select(_ => new DiceRoller(_random).Roll(dice)).ToList();
        int extraDamage = SpellExtraDamage(known, missiles.DamageType);
        int total = rolls.Sum(r => r.Total) + extraDamage;
        var detail = LocalizedText.Create(l => string.Join(" + ", rolls.Select(r => $"{dice}[{string.Join(", ", r.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}]")) + (extraDamage > 0 ? $" + {extraDamage}" : ""));
        Damage(pc, SpellSource(known.Spell, missiles.DamageType), target, total, missiles.DamageType, critical: false, detail);
    }

    private void Rays(Combatant pc, CastPlan plan, SpellRaysEffect rays, Combatant target)
    {
        EndSanctuary(pc);
        var option = SpellAttackOption(plan.Spell, plan.ExtraLevels);
        int count = rays.Beams ? CantripDice(plan.Spell.Spell) : rays.Count + (plan.Spell.Spell.Upcast?.Count ?? 0) * plan.ExtraLevels;
        int range = plan.Spell.Spell.RangeFeet ?? 0;
        // Elemental Affinity, Empowered Evocation: one damage roll of the spell, the first ray that hits.
        int pendingExtra = SpellExtraDamage(plan.Spell, rays.DamageType);
        for (int i = 0; i < count && !IsOver; i++)
        {
            if (target.Dead && Enemies.Where(e => !e.Dead && !Absent(e) && DistanceTo(e) <= range).OrderBy(e => DistanceTo(e)).FirstOrDefault() is not { } next)
                break;
            else if (target.Dead)
                target = Enemies.Where(e => !e.Dead && !Absent(e) && DistanceTo(e) <= range).OrderBy(e => DistanceTo(e)).First();
            bool hit = ResolveAttack(pc, pendingExtra > 0 ? option with { DamageBonus = option.DamageBonus + pendingExtra } : option, target, AttackKind.Normal);
            if (hit)
                pendingExtra = 0;
            // Repelling Blast: a Large or smaller creature is pushed 10 feet away (from melee to near).
            if (hit && rays.Beams && !target.Dead && Stats().RepellingBlastSource is { } repelling && InMelee(target)
                && Size(target) <= Definitions.Size.Large)
            {
                var pushed = Push(target);
                Say(LocalizedText.Create(l => $"  {repelling[l]}{l.Pick(" : ", ": ")}{pushed[l]}."));
            }
        }
    }

    private static LocalizedText CreatureTypeName(string type) => type switch
    {
        "Humanoid" => new("Humanoïde", "Humanoid"),
        "Undead" => new("Mort-vivant", "Undead"),
        "Beast" => new("Bête", "Beast"),
        _ => LocalizedText.Invariant(type),
    };

    /// <summary>Whether <paramref name="enemy"/> is in the area of a <see cref="SpellArea.Near"/> spell from the caster: within 30 feet, or the spell's <see cref="SpellSaveEffect.ReachFeet"/>.</summary>
    private bool InNear(Combatant enemy, SpellSaveEffect save) => DistanceTo(enemy) <= (save.ReachFeet ?? NearFeet);

    /// <summary>How far a <see cref="SpellArea.Near"/> spell reaches unless it says otherwise.</summary>
    private const int NearFeet = 30;

    /// <param name="placed">On a map, where the area falls; null: the best place for it now (a spell released or duplicated).</param>
    private void SaveSpell(Combatant pc, CastPlan plan, SpellSaveEffect save, int dc, Combatant? target, AreaPlacement? placed = null)
    {
        var spell = plan.Spell.Spell;
        placed ??= PlaceSpell(pc, plan, target, Aimed);
        if (Grid is not null && save.Shape is not null && placed is null)
        {
            Say(LocalizedText.Create(l => l.Pick($"  {spell.Name[l]} n’atteint personne d’ici.", $"  {spell.Name[l]} reaches nobody from here.")));
            return;
        }
        if (placed is not null)
            SayCaught(spell.Name, placed);
        var ground = placed is null ? null : Written(AreaSquares(pc, placed.Shape, placed.Aim));
        // Grease: the area on the ground at the target's distance, then for the rest of the fight.
        if (save.Lingers && save.Condition is { } lingering && save.Damage is null)
        {
            LayArea(new LingeringArea(target is null ? CombatRange.Near : BandOf(target), save.Ability, dc, lingering, spell.Name) { Squares = ground, OwnerId = ground is null ? null : pc.Id });
            return;
        }
        // Sculpt Spells, Careful Spell: the friends chosen succeed on the save, and take nothing.
        var spared = placed is null ? [] : Spared(pc, placed, SparedCount(plan, _careful));
        if (spared.Count > 0)
            Say(LocalizedText.Create(l => l.Pick($"  Épargnés : {string.Join(", ", spared.Select(s => s.Name[l]))} ({(_careful ? "Sort prévenant" : Stats().SculptSpellsSource![l])}).",
                $"  Spared: {string.Join(", ", spared.Select(s => s.Name[l]))} ({(_careful ? "Careful Spell" : Stats().SculptSpellsSource![l])}).")));
        var targets = placed is not null ? [.. placed.Caught.Except(spared)] : save.Area switch
        {
            SpellArea.Melee => Enemies.Where(e => !e.Dead && !Absent(e) && InMelee(e)).ToList(),
            SpellArea.Near => Enemies.Where(e => !e.Dead && !Absent(e) && InNear(e, save)).ToList(),
            SpellArea.Group => Enemies.Where(e => !e.Dead && !Absent(e) && Together(e, target!)).ToList(),
            _ => WithExtraTargets(plan, target!),
        };
        if (save.Damage is not null)
            EndSanctuary(pc);
        var dice = save.Damage is { } d ? ScaledDice(spell, plan.Dice(d)) : null;
        var damageType = save.DamageType is { } st && _transmuted && ElementalTypes.Contains(st) && targets.Count > 0 ? BestElement(targets[0], st) : save.DamageType;
        bool heightened = _heightened;
        (int Value, string Text)? damage = dice is null ? null : RollDamage(dice, critical: false, greatWeapon: false);
        if (damage is { } plain && damageType is { } rolledType && SpellExtraDamage(plan.Spell, rolledType) is > 0 and var extraBonus)
            damage = (plain.Value + extraBonus, plain.Text + $" + {extraBonus}");
        // Potent Spellcasting (a different feature than the extra damage above: both add, once each).
        if (damage is { } rolledDamage && PotentSpellcastingBonus(plan.Spell) is > 0 and var potentBonus)
            damage = (rolledDamage.Value + potentBonus, $"{rolledDamage.Text} + {potentBonus}");
        // A second damage of another type from the same spell (Ice Storm, Vitriolic Sphere).
        (int Value, string Text)? extra = save.ExtraDamage is { } extraDice ? RollDamage(ScaledDice(spell, extraDice), critical: false, greatWeapon: false) : null;
        var effect = save.AsSave(dc, save.Damage is { } cast ? plan.Dice(cast) : null, save.ExtraDamage);
        bool potent = spell.IsCantrip && Stats().PotentCantripSource is not null;
        foreach (var t in targets)
        {
            if (t.Dead)
                continue;
            // Charm Person: Advantage on the save when the caster is fighting the target.
            var mode = save.FightAdvantage ? RollMode.Advantage : RollMode.Normal;
            // Heightened Spell: Disadvantage for one target.
            if (heightened)
            {
                heightened = false;
                mode = mode == RollMode.Advantage ? RollMode.Normal : RollMode.Disadvantage;
            }
            var result = RollSave(t, save.Ability, dc, save.Condition, mode, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(t, save.Ability))[l]));
            bool failed = result.Success != true;
            if (damage is { } rolled)
                SaveDamage(pc, SpellSource(spell, damageType!.Value), t, effect, rolled, damageType.Value, failed, halfOnSuccess: potent);
            if (extra is { } more && save.ExtraDamageType is { } moreType && !t.Dead)
                SaveDamage(pc, SpellSource(spell, moreType), t, effect, more, moreType, failed, extra: true);
            // Phantasmal Killer: a successful first save ends the spell (the damage was halved).
            if (!failed && save.RecurringDamage && spell.Concentration)
            {
                ActorSheet = Spellcasting.EndConcentration(ActorSheet, _catalog);
                ClearConcentrationConditions();
                Say(LocalizedText.Create(l => l.Pick($"  {spell.Name[l]} prend fin.", $"  {spell.Name[l]} ends.")));
            }
            if (!failed || t.Dead)
                continue;
            // A friend a monster's Concentration already holds stays under that one.
            if (spell.Concentration && (t.IsEnemy || t.ConcentrationBy is null))
                t.ConcentrationBy = pc.Id;
            if (save.Confuse)
            {
                t.ConfusedDc = dc;
                Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} est confus : à ses tours, 1d10 de 1 à 6 = aucune action.", $"  {t.Name[l]} is confused: on its turns a 1d10 of 1 to 6 means no action.")));
            }
            if (save.Outline)
            {
                t.Shining = true;
                Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} est entouré de lueurs : les jets d’attaque contre lui ont l’Avantage.", $"  {t.Name[l]} is outlined: attack rolls against it have Advantage.")));
            }
            if (save.Sap)
            {
                t.SappedBy = pc.Id;
                Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} a le Désavantage à sa prochaine attaque.", $"  {t.Name[l]} has Disadvantage on its next attack.")));
            }
            if (save.Condition is { } condition && ApplyCondition(t, effect, spell.Name, pc))
            {
                // On the party's side, a condition ends with the fight at the latest (ResultingSheetOf).
                if (spell.Concentration || t.IsPlayer)
                    t.SpellConditions = [.. t.SpellConditions, condition.ToString()];
                // Hypnotic Pattern on a friend: "Charmed… while Charmed, the creature has the Incapacitated condition and a Speed of 0".
                if (t.OnPartySide && condition == Condition.Charmed && ApplyCondition(t, effect with { Condition = new(Condition.Incapacitated) }, spell.Name, pc))
                    t.SpellConditions = [.. t.SpellConditions, nameof(Condition.Incapacitated)];
                if (save.Flee && t.IsEnemy)
                    t.Fleeing = true;
                if (save.RecurringDamage && save.Damage is not null)
                {
                    // Weird: the recurring damage (5d10) is its own dice, lower than the first failed save's (10d10).
                    t.HoldDamage = plan.Dice(save.RecurringDamageDice ?? save.Damage);
                    t.HoldDamageType = save.DamageType;
                    t.HoldSpell = spell.Id;
                }
            }
            if (save.Push && (placed is not null || InMelee(t)))
            {
                var pushed = Push(t);
                Say(LocalizedText.Create(l => $"  {pushed[l]}."));
            }
        }
        // On a map, where friends may be held too, the Concentration that holds those caught is kept on the caster's sheet: damage or
        // another such spell ends it, and frees them.
        if (placed is not null && spell.Concentration && !HasEffect(spell.Id) && _order.Any(c => !c.Dead && c.ConcentrationBy == pc.Id))
            ActorSheet = ActorSheet with { ActiveSpells = [.. ActorSheet.ActiveSpells, spell.Id] };
        // Wall of Fire, Black Tentacles, Cloudkill, Insect Plague: the area stays where it was cast (until the Concentration ends).
        if (save.Lingers && save.Damage is not null && (target is not null || placed is not null) && !IsOver)
            AddLingering(new LingeringArea(target is null ? CombatRange.Near : BandOf(target), save.Ability, dc, save.Condition, spell.Name, plan.Dice(save.Damage), save.DamageType, save.HalfOnSuccess,
                spell.Id, spell.Concentration) { Squares = ground, OwnerId = ground is null ? null : pc.Id, Obscures = save.Obscures && ground is not null });
        // Web: on a map it stays there, whoever it caught.
        else if (save.LingersOnMap && ground is not null && !IsOver)
        {
            if (!HasEffect(spell.Id))
                ActorSheet = ActorSheet with { ActiveSpells = [.. ActorSheet.ActiveSpells, spell.Id] };
            AddLingering(new LingeringArea(CombatRange.Near, save.Ability, dc, save.Condition, spell.Name, SpellId: spell.Id, Concentration: true) { Squares = ground, OwnerId = pc.Id });
        }
        if (ground is not null && save.DamageType == DamageType.Fire && !IsOver)
            Burn(pc, ground);
    }

    /// <summary>
    /// The target, plus one more enemy within range per spell slot level above the spell's for spells that target more
    /// creatures when upcast (Charm Person, Command): the nearest ones first.
    /// </summary>
    private List<Combatant> WithExtraTargets(CastPlan plan, Combatant target)
    {
        int extra = (plan.Spell.Spell.Upcast?.Targets ?? 0) * (plan.ExtraLevels + (_twinned ? 1 : 0));
        int range = Math.Max(plan.Spell.Spell.RangeFeet ?? 0, 5);
        var type = (plan.Spell.Spell.Effect as SpellSaveEffect)?.CreatureType;
        return extra == 0 ? [target]
            : [target, .. Enemies.Where(e => e != target && !e.Dead && !Absent(e) && DistanceTo(e) <= range && (type is null || e.Monster?.IsOfType(type) == true))
                .OrderBy(e => DistanceTo(e)).Take(extra)];
    }

    // ───────────── Lasting effects ─────────────

    /// <summary>How much of a spellcaster an opponent is for the cunning: 2 while it keeps up a spell, 1 for a full caster or a creature with spells, else 0.</summary>
    internal int SpellThreat(Combatant c) => !c.IsPlayer ? c.Concentration is not null ? 2 : c.Monster?.Spells.Count > 0 ? 1 : 0
        : Spellcasting.ConcentrationOf(c.Sheet, _catalog) is not null ? 2 : StatsOf(c).SpellSlots.Count * 2 > c.Sheet.Level ? 1 : 0;

    private SpellDefinition? ConcentrationSpell() => Spellcasting.ConcentrationOf(ActorSheet, _catalog);

    /// <summary>The other party characters on whom <paramref name="caster"/>'s spell <paramref name="spellId"/> is kept.</summary>
    private List<Combatant> ReceivedFrom(Combatant caster, string spellId) =>
        [.. Party.Where(p => p != caster && p.Sheet.ReceivedSpells.TryGetValue(spellId, out var by) && by == caster.Sheet.Name)];

    /// <summary>
    /// Spells received from a party character who no longer keeps them up end on <paramref name="holders"/> (or every party
    /// character): what their end does (<see cref="SpecialSpell.Ended"/>), their AC again.
    /// </summary>
    private void DropOrphanedSpells(SpellDefinition? ended = null, IReadOnlyList<Combatant>? holders = null)
    {
        var sheets = Party.GroupBy(p => p.Sheet.Name).ToDictionary(g => g.Key, g => g.First().Sheet with { CurrentHitPoints = g.First().HitPoints, Dead = g.First().Dead });
        foreach (var member in holders ?? [.. Party])
        {
            var before = member.Sheet.ReceivedSpells.Keys.ToList();
            member.Sheet = Spellcasting.DropOrphanedSpells(member.Sheet, sheets, _catalog);
            var lost = before.Where(id => !member.Sheet.ReceivedSpells.ContainsKey(id)).ToList();
            if (lost.Count == 0)
                continue;
            As(member, () =>
            {
                foreach (var id in lost)
                    if (_catalog.Spells.GetValueOrDefault(id) is { } spell)
                    {
                        SpecialOf(spell)?.Ended?.Invoke(this, member);
                        if (id == "aid")
                            member.MaxHitPoints = Stats().MaxHitPoints;
                    }
                RefreshPlayerArmorClass();
            });
            Say(LocalizedText.Create(l => l.Pick($"  Sur {member.Name[l]}, fin de : ", $"  On {member.Name[l]}, ends: ")
                + string.Join(", ", lost.Select(id => _catalog.Spells.GetValueOrDefault(id)?.Name[l] ?? id)) + "."));
        }
    }

    internal bool HasEffect(string spellId) => HasEffect(Actor, spellId);

    /// <summary>Whether a lasting spell of a party character is in effect on them.</summary>
    internal static bool HasEffect(Combatant c, string spellId) => c.IsPlayer && c.Sheet.ActiveSpells.Contains(spellId);

    /// <summary>AC of the player character from the sheet (Mage Armor, Shield of Faith) plus Shield until the start of its next turn.</summary>
    internal void RefreshPlayerArmorClass() =>
        Actor.ArmorClass = (WildShapeBeastOf(Actor)?.ArmorClass ?? Stats().ArmorClass.Total) + (Actor.ShieldActive ? 5 : 0);

    /// <summary>The Concentration spell ends: its lasting effect and the conditions it imposed.</summary>
    internal void EndConcentration(LocalizedText why)
    {
        if (ConcentrationSpell() is not { } spell)
            return;
        bool elsewhere = ActorSheet.ConcentrationElsewhere == spell.Id;
        var holders = ReceivedFrom(Actor, spell.Id);
        ActorSheet = Spellcasting.EndConcentration(ActorSheet, _catalog);
        ClearConcentrationConditions();
        if (!elsewhere)
            SpecialOf(spell)?.Ended?.Invoke(this, Actor);
        RefreshPlayerArmorClass();
        Say(LocalizedText.Create(l => l.Pick($"  {Actor.Name[l]} perd sa concentration ({why[l]}) : {spell.Name[l]} prend fin.",
            $"  {Actor.Name[l]} loses concentration ({why[l]}): {spell.Name[l]} ends.")));
        DropOrphanedSpells(spell, holders);
    }

    /// <summary>The <see cref="Actor"/>'s Concentration spell ends: what it did to the enemies ends too.</summary>
    private void ClearConcentrationConditions()
    {
        // What the Concentration kept summoned vanishes.
        foreach (var summoned in Allies.Where(a => a.SummonedBy == Actor.Id && a.SummonSpell is not null && !a.Dead).ToList())
            Vanish(summoned);
        EndConcentrationAreas();
        // On a map, friends may have been caught too.
        foreach (var enemy in Enemies.Where(e => (e.ConcentrationBy ?? HeroId) == Actor.Id).Concat(PartySide.Where(p => p.ConcentrationBy == Actor.Id)).ToList())
        {
            enemy.ConcentrationBy = null;
            foreach (var condition in enemy.SpellConditions)
                enemy.Conditions = enemy.Conditions.Without(Enum.Parse<Condition>(condition));
            // A condition held by a save of another source (an item: Pipes of Haunting) goes on.
            if (enemy.SpellConditions.Contains((enemy.HoldCondition ?? Condition.Paralyzed).ToString()))
            {
                enemy.HoldDc = 0;
                enemy.HoldCondition = null;
                enemy.HoldAbility = null;
            }
            enemy.SpellConditions = [];
            enemy.Shining = false;
            enemy.Marked = false;
            enemy.Hexed = false;
            enemy.EnsnaredDice = null;
            enemy.Fleeing = false;
            enemy.ConfusedDc = 0;
            enemy.HoldDamage = null;
            if (enemy.SleepStage > 0)
                WakeUp(enemy);
        }
    }

    private void WakeUp(Combatant c)
    {
        c.SleepStage = 0;
        c.Conditions = c.Conditions.Without(Condition.Incapacitated).Without(Condition.Unconscious);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} se réveille.", $"  {c.Name[l]} wakes up.")));
    }

    /// <summary>Invisibility ends right after the character makes an attack roll, deals damage or casts a spell.</summary>
    internal void EndInvisibility()
    {
        // Dust of Disappearance: the same end, an item effect on the sheet.
        if (Actor.IsPlayer && Consumables.InvisibleBy(ActorSheet, _catalog) is { } dust)
        {
            ActorSheet = Consumables.WithoutEffect(ActorSheet, dust.Id);
            if (!InvisibleBySpell(Actor) && Actor.HideDc == 0)
                Actor.Conditions = Actor.Conditions.Without(Condition.Invisible);
            Say(LocalizedText.Create(l => l.Pick($"  {dust.Name[l]} : {Actor.Name[l]} n’est plus Invisible.", $"  {dust.Name[l]}: {Actor.Name[l]} is no longer Invisible.")));
        }
        if (!InvisibleBySpell(Actor))
            return;
        foreach (var id in Spellcasting.InvisibilityEffects.Where(id => HasEffect(id)).ToList())
            ActorSheet = Spellcasting.EndEffect(ActorSheet, id);
        if (Actor.HideDc == 0)
            Actor.Conditions = Actor.Conditions.Without(Condition.Invisible);
        Say(new("  Invisibilité prend fin.", "  Invisibility ends."));
    }

    private static bool InvisibleBySpell(Combatant c) => Spellcasting.InvisibilityEffects.Any(id => HasEffect(c, id));

    /// <summary>Whether <paramref name="c"/> is Invisible by magic, not only hidden: the Invisibility spell (its own or a monster's) or a dust.</summary>
    internal bool MagicallyInvisible(Combatant c) =>
        InvisibleBySpell(c) || HasEffect(c, "greater-invisibility") || c.Concentration == MonsterInvisibilityId || c.ItemInvisible || (c.IsPlayer && Consumables.InvisibleBy(c.Sheet, _catalog) is not null);

    /// <summary>A condition <paramref name="c"/> ends with a <paramref name="ability"/> save against <paramref name="dc"/> repeated at the end of each of its turns.</summary>
    internal static void Hold(Combatant c, int dc, Condition condition, Ability ability)
    {
        c.HoldDc = dc;
        c.HoldCondition = condition;
        c.HoldAbility = ability;
        c.HoldWorsens = null;
    }

    /// <summary>End of a combatant's turn: an enemy in Spirit Guardians saves, a creature held by a condition (Hold Person…) repeats its save.</summary>
    internal void EndTurnSpells(Combatant c)
    {
        if (c.IsEnemy && !c.Dead)
            SpiritGuardians(c);
        if (c.OnPartySide && !c.Dead)
            foreach (var guarded in Enemies.Where(e => InEmanation(e, c, SpiritGuardiansFeet)).ToList())
                MonsterSpiritGuardians(guarded, c);
        EndConfusion(c);
        var condition = c.HoldCondition ?? Condition.Paralyzed;
        var ability = c.HoldAbility ?? Ability.Wisdom;
        if (c.HoldDc <= 0 || c.Dead || !c.Conditions.Has(condition))
        {
            StopChoking(c);
            return;
        }
        Choke(c);
        var result = RollSave(c, ability, c.HoldDc, condition, magical: c.IsEnemy);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(c, ability))[l] + l.Pick($" (état {RulesText.Name(condition)[l]})", $" ({RulesText.Name(condition)[l]} condition)")));
        if (result.Success != true)
        {
            RecurringDamage(c);
            // Petrifying Gaze: the second failure turns Restrained into Petrified, for good.
            if (c.HoldWorsens is { } worse)
            {
                c.HoldDc = 0;
                c.HoldCondition = null;
                c.HoldAbility = null;
                c.HoldWorsens = null;
                c.Conditions = c.Conditions.Without(condition);
                Inflict(c, worse, LocalizedText.Create(l => l.Pick($"second échec, au lieu de {RulesText.Name(condition)[l]}", $"second failure, instead of {RulesText.Name(condition)[l]}")));
                FallAsleep(c);
                CheckOutcome();
            }
            return;
        }
        c.HoldDc = 0;
        c.HoldCondition = null;
        c.HoldAbility = null;
        c.HoldWorsens = null;
        c.HoldDamage = null;
        c.Conditions = c.Conditions.Without(condition);
        c.SpellConditions = c.SpellConditions.Where(x => x != condition.ToString()).ToList();
        StopChoking(c);
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} n’a plus l’état {RulesText.Name(condition)[l]}.", $"  {c.Name[l]} no longer has the {RulesText.Name(condition)[l]} condition.")));
    }

    /// <summary>
    /// Spirit Guardians: an enemy entering the Emanation (in melee with the caster), in it when the spell is cast or ending its turn
    /// there makes a Wisdom save (3d8 Radiant damage, half on a success), once per turn.
    /// </summary>
    private void SpiritGuardians(Combatant enemy)
    {
        WoodlandBeings(enemy);
        foreach (var caster in Party.Where(p => HasEffect(p, "spirit-guardians")).ToList())
            As(caster, () => SpiritGuardiansOf(caster, enemy));
    }

    private void SpiritGuardiansOf(Combatant caster, Combatant enemy)
    {
        if (!HasEffect("spirit-guardians") || enemy.Dead || enemy.IsPlayer || enemy.GuardiansTurn == _turnCounter || IsOver
            || !InEmanation(caster, enemy, SpiritGuardiansFeet))
            return;
        if (Stats().Spells.FirstOrDefault(s => s.Spell.Effect is SpellSpecialEffect { Id: "spirit-guardians" }) is not { } known)
            return;
        enemy.GuardiansTurn = _turnCounter;
        var spell = known.Spell;
        var dice = DiceExpression.Parse(SpellUpcast.AddDice("3d8", spell.Upcast?.Dice, Spellcasting.ExtraLevels(ActorSheet, spell)));
        var result = RollSave(enemy, Ability.Wisdom, Stats().SpellSaveDc(known.Ability), null, magical: true);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(enemy, Ability.Wisdom))[l] + $" ({spell.Name[l]})"));
        var (value, text) = RollDamage(dice, critical: false, greatWeapon: false);
        bool failed = result.Success != true;
        int amount = failed ? value : value / 2;
        if (amount > 0)
            Damage(caster, SpellSource(spell, DamageType.Radiant), enemy, amount, DamageType.Radiant, critical: false, LocalizedText.Invariant(text + (failed ? "" : " / 2")));
    }

    /// <summary>Vampiric Touch: the caster regains half the Necrotic damage dealt.</summary>
    private void DrainLife(Combatant pc, SpellDefinition spell, int dealt)
    {
        if (dealt / 2 <= 0 || pc.IsDown)
            return;
        int healed = Heal(pc, dealt / 2);
        Say(LocalizedText.Create(l => $"  {spell.Name[l]}{l.Pick(" : ", ": ")}" + l.Pick($"+{healed} PV ({pc.HitPoints}/{pc.MaxHitPoints}).", $"+{healed} HP ({pc.HitPoints}/{pc.MaxHitPoints}).")));
    }

    // ───────────── Vampiric Touch ─────────────

    /// <summary>Vampiric Touch: the melee spell attack again (Magic action on a later turn, no spell slot) (<see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanVampiricTouch(string? targetId = null) => CanUseAbility("vampiric-touch", new Features.AbilityUse { EnemyId = targetId });

    public void VampiricTouch(string? targetId = null) => UseAbility("vampiric-touch", new Features.AbilityUse { EnemyId = targetId });

    // ───────────── Spiritual Weapon ─────────────

    /// <summary>The Spiritual Weapon moves and attacks again (Bonus Action on a later turn) (<see cref="Features.FightAbilities"/>).</summary>
    public LocalizedText? CanSpiritualWeapon(string? targetId = null) => CanUseAbility("spiritual-weapon", new Features.AbilityUse { EnemyId = targetId });

    public void SpiritualWeapon(string? targetId = null) => UseAbility("spiritual-weapon", new Features.AbilityUse { EnemyId = targetId });

    private void EndSanctuary(Combatant pc)
    {
        if (!pc.IsPlayer || !HasEffect("sanctuary"))
            return;
        ActorSheet = Spellcasting.EndEffect(ActorSheet, "sanctuary");
        Say(new("  Sanctuaire prend fin.", "  Sanctuary ends."));
    }

    /// <summary>Called when the player character takes damage: Resistance, then a Constitution save to keep Concentration.</summary>
    internal int OnPlayerDamaged(int damage)
    {
        if (damage > 0 && HasEffect("resistance") && Actor.ResistanceTurn != _turnCounter)
        {
            Actor.ResistanceTurn = _turnCounter;
            int reduction = Math.Min(damage, _random.NextInt(1, 4));
            damage -= reduction;
            Say(LocalizedText.Create(l => l.Pick($"  Résistance : −{reduction} dégâts.", $"  Resistance: −{reduction} damage.")));
        }
        return damage;
    }

    internal void ConcentrationCheck(int damage)
    {
        if (damage <= 0 || ConcentrationSpell() is not { } spell)
            return;
        if (Actor.HitPoints == 0)
        {
            EndConcentration(new("inconscient", "unconscious"));
            return;
        }
        // Relentless Hunter (Ranger level 13): damage can't break Concentration on Hunter's Mark.
        if (spell.Id == "hunters-mark" && Stats().RelentlessHunterSource is not null)
            return;
        int dc = Math.Min(30, Math.Max(10, damage / 2));
        var result = RollSave(Actor, Ability.Constitution, dc, null,
            Actor.ExtendedConcentration || Stats().EldritchMindSource is not null ? RollMode.Advantage : RollMode.Normal);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, new LocalizedText("Concentration (Constitution)", "Concentration (Constitution)"))[l]));
        if (result.Success != true)
            EndConcentration(new("dégâts", "damage"));
    }

    /// <summary>A monster attacks the player character: Sanctuary may stop it.</summary>
    internal bool StoppedBySanctuary(Combatant attacker)
    {
        if (!HasEffect("sanctuary") || attacker.IsPlayer)
            return false;
        var known = Stats().Spells.FirstOrDefault(s => s.Spell.Id == "sanctuary");
        int dc = Stats().SpellSaveDc(known?.Ability ?? Ability.Wisdom);
        var result = RollSave(attacker, Ability.Wisdom, dc, null);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(attacker, Ability.Wisdom))[l] + l.Pick(" (Sanctuaire)", " (Sanctuary)")));
        if (result.Success == true)
            return false;
        Say(LocalizedText.Create(l => l.Pick($"  {attacker.Name[l]} renonce à attaquer.", $"  {attacker.Name[l]} gives up the attack.")));
        return true;
    }

    /// <summary>A monster's attack would hit: the Shield spell, as a Reaction, if +5 AC turns it into a miss.</summary>
    internal bool TryShield(int attackTotal, bool naturalTwenty)
    {
        var pc = Actor;
        if (naturalTwenty || pc.ReactionUsed || pc.Incapacitated || pc.ShieldActive || attackTotal >= pc.ArmorClass + 5)
            return false;
        if (Stats().Spells.FirstOrDefault(s => s.Spell.Effect is SpellSpecialEffect { Id: "shield" }) is not { } known)
            return false;
        CastPlan plan;
        try
        {
            plan = Spellcasting.Plan(Stats(), known.Spell, ritual: false);
        }
        catch (LocalizedException)
        {
            return false;
        }
        if (!Reacts(pc, ReactionSettings.Shield))
            return false;
        pc.ReactionUsed = true;
        ActorSheet = Spellcasting.Cast(ActorSheet, plan, Stats(), _random);
        pc.ShieldActive = true;
        RefreshPlayerArmorClass();
        Say(LocalizedText.Create(l => l.Pick($"  {pc.Name[l]} lance {known.Spell.Name[l]} en Réaction ({plan.CostText[l]}) : CA {pc.ArmorClass}.",
            $"  {pc.Name[l]} casts {known.Spell.Name[l]} as a Reaction ({plan.CostText[l]}): AC {pc.ArmorClass}.")));
        return true;
    }

    /// <summary>Start of a combatant's turn: Shield ends for the player character; a sleeping creature repeats its save.</summary>
    internal void BeginTurnSpells(Combatant c)
    {
        PaladinTurnStart(c);
        if (c.IsPlayer && c.ShieldActive)
        {
            c.ShieldActive = false;
            RefreshPlayerArmorClass();
        }
        if (c.TurnedUntilRound > 0 && Round > c.TurnedUntilRound)
            EndTurned(c, new("1 minute écoulée", "1 minute elapsed"));
        if (c.SleepStage == 1)
        {
            var result = RollSave(c, Ability.Wisdom, c.SleepDc, null, magical: true);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(c, Ability.Wisdom))[l] + l.Pick(" (Sommeil)", " (Sleep)")));
            if (result.Success == true)
                WakeUp(c);
            else
            {
                c.SleepStage = 2;
                c.Conditions = c.Conditions.Without(Condition.Incapacitated).With(Condition.Unconscious);
                Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} s’endort (Inconscient).", $"  {c.Name[l]} falls asleep (Unconscious).")));
            }
        }
    }

    /// <summary>A creature takes damage: sleepers wake up, a charmed monster hurt by the player character is no longer charmed.</summary>
    internal void OnDamaged(Combatant attacker, Combatant target, int damage)
    {
        AbjureDamaged(target, damage);
        EndKnockOutOnDamage(target, damage);
        if (damage > 0 && target.SleepStage > 0 && !target.Dead)
            WakeUp(target);
        if (damage > 0 && target.PoisonSleep is not null && !target.Dead && target.HitPoints > 0)
            WakeFromPoison(target);
        // Charm Monster: damage from the charmer's side ends it (not a domination, nor a charm that damage doesn't end).
        if (damage > 0 && target.IsPlayer && !attacker.OnPartySide && target.CharmedBy is not null && !target.Dominated && target.Conditions.Has(Condition.Charmed) && !target.Dead
            && (target.CharmBreak == CharmBreak.Damage || target.CharmBreak == CharmBreak.NotByCharmer && attacker.Id != target.CharmedBy))
        {
            target.Conditions = target.Conditions.Without(Condition.Charmed);
            target.SpellConditions = [.. target.SpellConditions.Where(c => c != nameof(Condition.Charmed))];
            target.CharmedBy = null;
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} n’est plus charmé (il a subi des dégâts).", $"  {target.Name[l]} is no longer charmed (it took damage).")));
        }
        // Hypnotic Pattern caught a friend: damage ends it.
        if (damage > 0 && target.IsPlayer && target.CharmedBy is null && target.Conditions.Has(Condition.Charmed) && Party.Any(p => p.Id == target.ConcentrationBy))
        {
            foreach (var held in new[] { Condition.Charmed, Condition.Incapacitated }.Where(c => target.SpellConditions.Contains(c.ToString())))
                target.Conditions = target.Conditions.Without(held);
            target.SpellConditions = [.. target.SpellConditions.Where(c => c is not (nameof(Condition.Charmed) or nameof(Condition.Incapacitated)))];
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} n’est plus charmé (il a subi des dégâts).", $"  {target.Name[l]} is no longer charmed (it took damage).")));
        }
        if (damage <= 0 || target.IsPlayer)
            return;
        if (target.TurnedUntilRound > 0 && !target.Dead)
            EndTurned(target, new("dégâts", "damage"));
        if (attacker.IsPlayer && target.Conditions.Has(Condition.Charmed) && !target.Dead)
        {
            target.Conditions = target.Conditions.Without(Condition.Charmed);
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} n’est plus charmé.", $"  {target.Name[l]} is no longer charmed.")));
        }
    }
}
