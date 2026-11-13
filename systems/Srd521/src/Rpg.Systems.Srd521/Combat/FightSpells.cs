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
            && s.Spell.Effect is not SpellSpecialEffect { Id: "goodberry" or "guidance" }
            && (s.Spell.Effect is not SpellSpecialEffect { Id: "stabilize" } || Companions.Count > 0)).ToList();

    /// <summary>Whether the spell may target a character of the party (healing, Spare the Dying); without a target, the caster (or the first one dying).</summary>
    public static bool TargetsAlly(SpellDefinition spell) => spell.Effect is SpellHealEffect or SpellSpecialEffect { Id: "stabilize" };

    /// <summary>Party characters at 0 Hit Points still making death saving throws.</summary>
    public IEnumerable<Combatant> Dying => Party.Where(p => p.HitPoints == 0 && !p.Dead && !p.Stable);

    /// <summary>Whether the spell needs an enemy target (attacks, single or group saves, Magic Missile).</summary>
    public static bool NeedsTarget(SpellDefinition spell) => spell.Effect switch
    {
        SpellAttackEffect or SpellMissilesEffect or SpellRaysEffect => true,
        SpellSaveEffect save => save.Area is not (SpellArea.Melee or SpellArea.Near),
        SpellSpecialEffect { Id: "command" or "sleep" or "hunters-mark" or "hex" } => true,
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

    private (CastPlan Plan, Combatant? Target) PrepareCast(string spellId, string? targetId, int? slotLevel, string? metamagic = null, bool scroll = false)
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer)
            throw new LocalizedException("Seul le personnage lance des sorts.", "Only the character casts spells.");
        if (pc.Raging)
            throw new LocalizedException("Impossible de lancer un sort en Rage.", "Cannot cast spells while raging.");
        if (pc.WildShapeForm is not null)
            throw new LocalizedException("Impossible de lancer un sort sous une Forme sauvage.", "Cannot cast spells in a Wild Shape form.");
        var spell = Spellcasting.Find(_catalog, spellId)
            ?? throw new LocalizedException($"Sort inconnu : « {spellId} ».", $"Unknown spell: \"{spellId}\".");
        if (spell.CastingTime is SpellCastingTime.Reaction or SpellCastingTime.Minute or SpellCastingTime.TenMinutes)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{spell.Name[l]} ne se lance pas ainsi en combat{(spell.CastingTime == SpellCastingTime.Reaction && spell.Effect is not null ? " (Réaction automatique)" : "")}.",
                $"{spell.Name[l]} is not cast this way in a fight{(spell.CastingTime == SpellCastingTime.Reaction && spell.Effect is not null ? " (automatic Reaction)" : "")}.")));
        if (spell.Effect is SpellSpecialEffect { Id: "goodberry" or "guidance" } || (spell.Effect is SpellSpecialEffect { Id: "stabilize" } && Companions.Count == 0))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{spell.Name[l]} n’a pas d’usage dans ce combat.", $"{spell.Name[l]} has no use in this fight.")));
        if (slotLevel is not null && spell.IsCantrip)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{spell.Name[l]} est un sort mineur, sans emplacement.", $"{spell.Name[l]} is a cantrip, it uses no spell slot.")));
        if (scroll && slotLevel is not null)
            throw new LocalizedException("Un parchemin se lit au niveau de son sort.", "A scroll is read at its spell’s level.");
        var plan = scroll ? Spellcasting.PlanScroll(Stats(), spell) : Spellcasting.Plan(Stats(), spell, ritual: false, slotLevel);
        var meta = CheckMetamagic(spell, metamagic);
        bool bonus = spell.CastingTime == SpellCastingTime.BonusAction || meta?.Id == "quickened";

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
        if (TargetsAlly(spell))
        {
            bool stabilize = spell.Effect is SpellSpecialEffect { Id: "stabilize" };
            // An enemy given as the target (the single enemy chosen by default by commands) is ignored.
            target = targetId is not null && Find(targetId) is { IsPlayer: true } ally ? ally : stabilize ? Dying.FirstOrDefault() : null;
            if (stabilize && target is null)
                throw new LocalizedException("Personne n’est mourant dans le groupe.", "Nobody of the party is dying.");
            if (target is not null && (!target.IsPlayer || target.Dead))
                throw new LocalizedException("Cible invalide : un membre du groupe.", "Invalid target: a member of the party.");
            if (stabilize && (target!.HitPoints > 0 || target.Stable))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} n’est pas mourant.", $"{target.Name[l]} is not dying.")));
            if (target == pc)
                target = null;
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
            int range = spell.Effect is SpellAttackEffect { Melee: true, Rider: not "spiritualWeapon" } ? 5
                : (spell.Effect as SpellSaveEffect)?.ReachFeet ?? spell.RangeFeet ?? 0;
            // Distant Spell: the range doubles (Touch: 30 feet).
            if (meta?.Id == "distant")
                range = range <= 5 ? 30 : range * 2;
            if (target.Range.Feet() > Math.Max(range, 5))
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{target.Name[l]} est hors de portée de {spell.Name[l]} ({SpellText.Range(spell)[l]}).",
                    $"{target.Name[l]} is out of range of {spell.Name[l]} ({SpellText.Range(spell)[l]}).")));
            if (BehindTotalCover(target, target.Range) is { } hidden && range > 5)
                throw new LocalizedException(hidden);
            if (spell.Effect is SpellSaveEffect { CreatureType: { } type } && target.Monster?.IsOfType(type) != true)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"{spell.Name[l]} ne fonctionne que sur un {CreatureTypeName(type)[l]} : {target.Name[l]} n’en est pas un.",
                    $"{spell.Name[l]} only works on a {CreatureTypeName(type)[l]}: {target.Name[l]} is not one.")));
        }
        else if (spell.Effect is SpellSpecialEffect { Id: "lesser-restoration" } && !Spellcasting.RestorableConditions.Any(pc.Conditions.Has))
        {
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{pc.Name[l]} n’a aucun état que {spell.Name[l]} puisse guérir.",
                $"{pc.Name[l]} has no condition {spell.Name[l]} can end.")));
        }
        else if (spell.Effect is SpellSpecialEffect { Id: "misty-step" } && Enemies.Where(e => !e.Dead).All(e => e.Range == CombatRange.Far))
        {
            throw new LocalizedException("Tous les adversaires sont déjà loin.", "Every enemy is already far away.");
        }
        else if (spell.Effect is SpellSaveEffect { Area: SpellArea.Near } && !Enemies.Any(e => !e.Dead && e.Range is CombatRange.Melee or CombatRange.Near))
        {
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Aucun adversaire à 9 m ou moins pour {spell.Name[l]}.", $"No enemy within 30 feet for {spell.Name[l]}.")));
        }
        else if (spell.Effect is SpellSaveEffect { Area: SpellArea.Melee } && !Enemies.Any(e => !e.Dead && e.Range == CombatRange.Melee))
        {
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Aucun adversaire au contact pour {spell.Name[l]}.", $"No enemy in melee for {spell.Name[l]}.")));
        }
        return (plan, target);
    }

    /// <summary>
    /// The player character casts a spell (at an enemy for spells that need a target), with the lowest spell slot left
    /// or one of <paramref name="slotLevel"/> (a higher-level slot strengthens some spells).
    /// </summary>
    public void CastSpell(string spellId, string? targetId = null, int? slotLevel = null, string? metamagic = null, bool scroll = false)
    {
        if (!scroll && slotLevel is null && Spellcasting.Find(_catalog, spellId) is { } moved && MovesHuntersMark(moved))
        {
            MoveHuntersMark(moved, targetId);
            return;
        }
        var (plan, target) = PrepareCast(spellId, targetId, slotLevel, metamagic, scroll);
        var pc = Current;
        var spell = plan.Spell.Spell;
        var meta = CheckMetamagic(spell, metamagic);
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
        if (spell.CastingTime == SpellCastingTime.BonusAction || meta?.Id == "quickened")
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

        var previous = ConcentrationSpell();
        bool hadAid = HasEffect("aid");
        bool hadHaste = HasEffect("haste");
        ActorSheet = Spellcasting.Cast(ActorSheet, plan);
        if (spell.Concentration && previous is not null)
        {
            ClearConcentrationConditions();
            if (previous.Id == "haste" && spell.Id != "haste")
                pc.Lethargic = true;
        }
        Say(LocalizedText.Create(l => $"{pc.Name[l]} {l.Pick("lance", "casts")} {spell.Name[l]} ({plan.CostText[l]})"
            + (target is null ? "" : $" → {target.Name[l]}") + "."));
        if (meta is { } option)
            ApplyMetamagic(pc, spell, option);

        int ability = Stats().AbilityModifier(plan.Spell.Ability);
        // Innate Sorcery: +1 to the save DC of Sorcerer spells.
        int dc = Stats().SpellSaveDc(plan.Spell.Ability) + (InnateFor(plan.Spell) ? 1 : 0);
        if (spell.Effect is SpellSpecialEffect { Id: "aid" } && !hadAid)
        {
            pc.MaxHitPoints = Stats().MaxHitPoints;
            pc.HitPoints += Spellcasting.AidHitPointsOf(ActorSheet, _catalog);
        }
        // Haste doubles the Speed: the movement of this turn too.
        if (spell.Effect is SpellSpecialEffect { Id: "haste" } && !hadHaste)
            pc.MovementLeft += Speed(pc) / 2;
        switch (spell.Effect)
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
            {
                var healDice = plan.Dice(heal.Dice);
                var roll = new DiceRoller(_random).Roll(DiceExpression.Parse(healDice));
                int disciple = DiscipleOfLife(plan);
                int amount = Math.Max(0, roll.Total + (heal.AddModifier ? ability : 0)) + disciple;
                // Mass Healing Word: every wounded character of the party (one roll); else the target, or the caster.
                var healedOnes = spell.Id == "mass-healing-word" && Companions.Count > 0
                    ? Party.Where(p => !p.Dead && p.HitPoints < p.MaxHitPoints).DefaultIfEmpty(pc).ToList()
                    : [target ?? pc];
                var results = healedOnes.Select(who => (Who: who, Healed: Heal(who, amount))).ToList();
                Say(LocalizedText.Create(l => $"  {healDice} [{string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}] {RulesText.Signed(heal.AddModifier ? ability : 0)}{DiscipleText(disciple)[l]} = {amount}"
                    + (results.Count == 1 && results[0].Who == pc
                        ? l.Pick($" → +{results[0].Healed} PV ({pc.HitPoints}/{pc.MaxHitPoints}).", $" → +{results[0].Healed} HP ({pc.HitPoints}/{pc.MaxHitPoints}).")
                        : " → " + string.Join(", ", results.Select(r => l.Pick($"{r.Who.Name[l]} +{r.Healed} PV ({r.Who.HitPoints}/{r.Who.MaxHitPoints})", $"{r.Who.Name[l]} +{r.Healed} HP ({r.Who.HitPoints}/{r.Who.MaxHitPoints})"))) + ".")));
                break;
            }
            case SpellSaveEffect save:
                SaveSpell(pc, plan, save, dc, target);
                break;
            case SpellSpecialEffect special:
                SpecialSpell(pc, plan, special.Id, dc, target);
                break;
        }
        ClearMetamagic();
        // Invisibility ends right after the character casts another spell.
        if (spell.Effect is not SpellSpecialEffect { Id: "invisibility" })
            EndInvisibility();
        if (spell.Components.Contains('V'))
            EndHiding(pc, new("sort à composante verbale", "spell with a Verbal component"));
        RefreshPlayerArmorClass();
        CheckOutcome();
    }

    // ───────────── Effects ─────────────

    /// <summary>Disciple of Life: 2 + the slot's level more Hit Points for a healing spell cast with a spell slot; else 0.</summary>
    private int DiscipleOfLife(CastPlan plan) => Spellcasting.DiscipleOfLife(Stats(), plan);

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
                var stats = StatsOf(caster);
                var setup = new D20TestSetup(new D20TestSpec(D20TestKind.AttackRoll, known.Ability))
                    .AddModifier(RulesText.Abbreviation(known.Ability), stats.AbilityModifier(known.Ability))
                    .AddModifier(new("Maîtrise", "Proficiency"), stats.ProficiencyBonus);
                ConditionRules.ApplyToOwnTest(setup, caster.Conditions);
                if (InnateFor(known))
                    setup.AddAdvantage(new("Sorcellerie innée", "Innate Sorcery"), RollMode.Advantage);
                return setup;
            },
            // Eldritch Blast: more beams, not more dice.
            DamageDice = spell.Effect is SpellRaysEffect { Beams: true } ? DiceExpression.Parse(attack.Damage) : ScaledDice(spell, SpellUpcast.AddDice(attack.Damage, spell.Upcast?.Dice, extraLevels)),
            DamageBonus = attack.AddModifier ? Stats().AbilityModifier(known.Ability) : 0,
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
        int bonus = target.Monster.SavingThrow(save.Ability);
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
            || spell.Effect is not (SpellAttackEffect or SpellMissilesEffect or SpellRaysEffect or SpellSaveEffect { Damage: not null }))
            return 0;
        if (PlanCast(spell.Id, NeedsTarget(spell) ? target.Id : null) is not { } plan)
            return 0;
        switch (spell.Effect)
        {
            case SpellMissilesEffect missiles:
            {
                int count = missiles.Count + (spell.Upcast?.Count ?? 0) * plan.ExtraLevels;
                return Math.Min(target.HitPoints, count * AttackOption.Average(DiceExpression.Parse(missiles.Damage)) * DefenseFactor(target, missiles.DamageType));
            }
            case SpellRaysEffect rays:
            {
                int count = rays.Count + (spell.Upcast?.Count ?? 0) * plan.ExtraLevels;
                var option = SpellAttackOption(known, plan.ExtraLevels);
                return Math.Min(target.HitPoints + 1, count * ExpectedDamage(Actor, option, target, RangeBetween(Actor, target)));
            }
            case SpellAttackEffect:
            {
                var option = SpellAttackOption(known, plan.ExtraLevels);
                return CheckAttack(Actor, option, target) is null ? Math.Min(target.HitPoints, ExpectedDamage(Actor, option, target, RangeBetween(Actor, target))) : 0;
            }
            case SpellSaveEffect { Damage: { } damage, DamageType: { } type } save:
            {
                var reached = save.Area switch
                {
                    SpellArea.Melee => Enemies.Where(e => !e.Dead && e.Range == CombatRange.Melee).ToList(),
                    SpellArea.Near => Enemies.Where(e => !e.Dead && e.Range is CombatRange.Melee or CombatRange.Near).ToList(),
                    SpellArea.Group => Enemies.Where(e => !e.Dead && e.Range == target.Range).ToList(),
                    _ => [target],
                };
                int dc = Stats().SpellSaveDc(known.Ability) + (InnateFor(known) ? 1 : 0);
                double average = AttackOption.Average(DiceExpression.Parse(plan.Dice(damage)));
                double total = 0;
                foreach (var enemy in reached.Where(e => e.Monster is not null))
                {
                    double fail = Math.Clamp((dc - enemy.Monster!.SavingThrow(save.Ability) - 1) / 20.0, 0.05, 0.95);
                    total += Math.Min(enemy.HitPoints, average * DefenseFactor(enemy, type) * (fail + (save.HalfOnSuccess ? (1 - fail) / 2 : 0)));
                }
                return total;
            }
            default:
                return 0;
        }
    }

    /// <summary>An option standing for a spell in damage logs (no attack roll).</summary>
    private static AttackOption SpellSource(SpellDefinition spell, DamageType type) => new()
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
        var dice = DiceExpression.Parse(missiles.Damage);
        int count = missiles.Count + (known.Spell.Upcast?.Count ?? 0) * plan.ExtraLevels;
        var rolls = Enumerable.Range(0, count).Select(_ => new DiceRoller(_random).Roll(dice)).ToList();
        int total = rolls.Sum(r => r.Total);
        var detail = LocalizedText.Create(l => string.Join(" + ", rolls.Select(r => $"{dice}[{string.Join(", ", r.Terms.SelectMany(t => t.Dice).Select(d => d.Value))}]")));
        Damage(pc, SpellSource(known.Spell, missiles.DamageType), target, total, missiles.DamageType, critical: false, detail);
    }

    private void Rays(Combatant pc, CastPlan plan, SpellRaysEffect rays, Combatant target)
    {
        EndSanctuary(pc);
        var option = SpellAttackOption(plan.Spell, plan.ExtraLevels);
        int count = rays.Beams ? CantripDice(plan.Spell.Spell) : rays.Count + (plan.Spell.Spell.Upcast?.Count ?? 0) * plan.ExtraLevels;
        int range = plan.Spell.Spell.RangeFeet ?? 0;
        for (int i = 0; i < count && !IsOver; i++)
        {
            if (target.Dead && Enemies.Where(e => !e.Dead && e.Range.Feet() <= range).OrderBy(e => e.Range).FirstOrDefault() is not { } next)
                break;
            else if (target.Dead)
                target = Enemies.Where(e => !e.Dead && e.Range.Feet() <= range).OrderBy(e => e.Range).First();
            bool hit = ResolveAttack(pc, option, target, AttackKind.Normal);
            // Repelling Blast: a Large or smaller creature is pushed 10 feet away (from melee to near).
            if (hit && rays.Beams && !target.Dead && Stats().RepellingBlastSource is { } repelling && target.Range == CombatRange.Melee
                && Size(target) <= Definitions.Size.Large)
            {
                target.Range = CombatRange.Near;
                Say(LocalizedText.Create(l => l.Pick($"  {repelling[l]} : {target.Name[l]} est repoussé ({CombatRange.Near.Name()[l]}).", $"  {repelling[l]}: {target.Name[l]} is pushed away ({CombatRange.Near.Name()[l]}).")));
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

    private void SaveSpell(Combatant pc, CastPlan plan, SpellSaveEffect save, int dc, Combatant? target)
    {
        var spell = plan.Spell.Spell;
        var targets = save.Area switch
        {
            SpellArea.Melee => Enemies.Where(e => !e.Dead && e.Range == CombatRange.Melee).ToList(),
            SpellArea.Near => Enemies.Where(e => !e.Dead && e.Range is CombatRange.Melee or CombatRange.Near).ToList(),
            SpellArea.Group => Enemies.Where(e => !e.Dead && e.Range == target!.Range).ToList(),
            _ => WithExtraTargets(plan, target!),
        };
        if (save.Damage is not null)
            EndSanctuary(pc);
        var dice = save.Damage is { } d ? ScaledDice(spell, plan.Dice(d)) : null;
        var damageType = save.DamageType is { } st && _transmuted && ElementalTypes.Contains(st) && targets.Count > 0 ? BestElement(targets[0], st) : save.DamageType;
        bool heightened = _heightened;
        (int Value, string Text)? damage = dice is null ? null : RollDamage(dice, critical: false, greatWeapon: false);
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
            var result = RollSave(t, save.Ability, dc, save.Condition, mode);
            Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(t, save.Ability))[l]));
            bool failed = result.Success != true;
            if (damage is { } rolled)
            {
                bool potent = spell.IsCantrip && Stats().PotentCantripSource is not null;
                int amount = failed ? rolled.Value : save.HalfOnSuccess || potent ? rolled.Value / 2 : 0;
                if (amount > 0)
                {
                    var text = rolled.Text + (failed ? "" : " / 2");
                    Damage(pc, SpellSource(spell, damageType!.Value), t, amount, damageType!.Value, critical: false, LocalizedText.Invariant(text));
                }
            }
            if (!failed || t.Dead)
                continue;
            if (spell.Concentration)
                t.ConcentrationBy = pc.Id;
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
            if (save.Condition is { } condition)
            {
                Inflict(t, condition, spell.Name);
                if (spell.Concentration)
                    t.SpellConditions = [.. t.SpellConditions, condition.ToString()];
                if (save.Flee)
                    t.Fleeing = true;
                if (save.RepeatSave)
                    t.HoldDc = dc;
            }
            if (save.Push && t.Range == CombatRange.Melee)
            {
                t.Range = CombatRange.Near;
                Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} est repoussé ({CombatRange.Near.Name()[l]}).", $"  {t.Name[l]} is pushed away ({CombatRange.Near.Name()[l]}).")));
            }
        }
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
            : [target, .. Enemies.Where(e => e != target && !e.Dead && e.Range.Feet() <= range && (type is null || e.Monster?.IsOfType(type) == true))
                .OrderBy(e => e.Range.Feet()).Take(extra)];
    }

    private void SpecialSpell(Combatant pc, CastPlan plan, string id, int dc, Combatant? target)
    {
        var spell = plan.Spell.Spell;
        LocalizedText Line(string fr, string en) => LocalizedText.Create(l => $"  {spell.Name[l]}{l.Pick(" : ", ": ")}{l.Pick(fr, en)}");
        switch (id)
        {
            case "stabilize":
            {
                var dying = target ?? pc;
                dying.Stable = true;
                dying.DeathSaveSuccesses = dying.DeathSaveFailures = 0;
                Say(LocalizedText.Create(l => $"  {spell.Name[l]}{l.Pick(" : ", ": ")}" + l.Pick($"{dying.Name[l]} est Stabilisé.", $"{dying.Name[l]} is Stable.")));
                break;
            }
            case "bless":
                Say(Line("+1d4 aux jets d’attaque et de sauvegarde (Concentration).", "+1d4 to attack rolls and saving throws (Concentration)."));
                break;
            case "shield-of-faith":
                Say(Line("+2 à la CA (Concentration).", "+2 to AC (Concentration)."));
                break;
            case "mage-armor":
                Say(Line("CA de base 13 + Dextérité.", "base AC 13 + Dexterity."));
                break;
            case "resistance":
                Say(Line("les prochains dégâts subis sont réduits de 1d4 (une fois par tour, Concentration).", "the next damage taken is reduced by 1d4 (once per turn, Concentration)."));
                break;
            case "sanctuary":
                Say(Line("un adversaire doit réussir un jet de sauvegarde de Sagesse pour vous attaquer ; le sort prend fin si vous attaquez ou infligez des dégâts.",
                    "an enemy must succeed on a Wisdom saving throw to attack you; the spell ends if you attack or deal damage."));
                break;
            case "shillelagh":
                Say(Line("gourdin ou bâton : caractéristique d’incantation, dé de dégâts d8.", "club or quarterstaff: spellcasting ability, d8 damage die."));
                break;
            case "aid":
                Say(LocalizedText.Create(l => $"  {spell.Name[l]}{l.Pick(" : ", ": ")}"
                    + l.Pick($"+{Spellcasting.AidHitPoints} PV maximum et actuels pendant 8 heures ({pc.HitPoints}/{pc.MaxHitPoints}).",
                        $"+{Spellcasting.AidHitPoints} maximum and current HP for 8 hours ({pc.HitPoints}/{pc.MaxHitPoints}).")));
                break;
            case "lesser-restoration":
            {
                var condition = Spellcasting.RestorableConditions.First(pc.Conditions.Has);
                pc.Conditions = pc.Conditions.Without(condition);
                Say(LocalizedText.Create(l => $"  {spell.Name[l]}{l.Pick(" : ", ": ")}" + l.Pick($"fin de l’état {RulesText.Name(condition)[l]}.", $"the {RulesText.Name(condition)[l]} condition ends.")));
                break;
            }
            case "invisibility":
                pc.Conditions = pc.Conditions.With(Condition.Invisible);
                Say(Line("Invisible (Concentration) ; le sort prend fin après un jet d’attaque, des dégâts infligés ou un autre sort.",
                    "Invisible (Concentration); the spell ends after an attack roll, dealing damage or casting another spell."));
                break;
            case "hunters-mark":
                foreach (var enemy in Enemies)
                    enemy.Marked = false;
                target!.Marked = true;
                target.ConcentrationBy = pc.Id;
                Say(LocalizedText.Create(l => $"  {spell.Name[l]}{l.Pick(" : ", ": ")}" + l.Pick($"+1d6 dégâts de force quand vous touchez {target.Name[l]} (Concentration) ; si la cible tombe, la marque se déplace par une action Bonus.",
                    $"+1d6 Force damage when you hit {target.Name[l]} (Concentration); if the target drops, the mark moves as a Bonus Action.")));
                break;
            case "light":
                Say(Line("un objet du personnage diffuse une Lumière vive sur 6 m et une Lumière faible sur 6 m de plus (1 heure).",
                    "an object of the character sheds Bright Light in a 20-foot radius and Dim Light for an additional 20 feet (1 hour)."));
                break;
            case "blur":
                Say(Line("les créatures ont le Désavantage aux jets d’attaque contre vous (Concentration).", "creatures have Disadvantage on attack rolls against you (Concentration)."));
                break;
            case "hex":
                foreach (var enemy in Enemies)
                    enemy.Hexed = false;
                target!.Hexed = true;
                target.ConcentrationBy = pc.Id;
                Say(LocalizedText.Create(l => $"  {spell.Name[l]}{l.Pick(" : ", ": ")}" + l.Pick($"+1d6 dégâts nécrotiques quand vous touchez {target.Name[l]} (Concentration) ; si la cible tombe, le maléfice se déplace par une action Bonus.",
                    $"+1d6 Necrotic damage when you hit {target.Name[l]} (Concentration); if the target drops, the hex moves as a Bonus Action.")));
                break;
            case "barkskin":
                Say(Line("la CA ne peut pas être inférieure à 17 (1 heure).", "the AC can’t be lower than 17 (1 hour)."));
                break;
            case "longstrider":
                pc.MovementLeft += 10;
                Say(Line($"Vitesse +{RulesText.Distance(10, Language.French)} (1 heure).", $"Speed +{RulesText.Distance(10, Language.English)} (1 hour)."));
                break;
            case "pass-without-trace":
                Say(Line("+10 aux tests de Dextérité (Discrétion) (Concentration).", "+10 to Dexterity (Stealth) checks (Concentration)."));
                break;
            case "dragons-breath":
                Say(Line("par l’action Magie à chaque tour, un cône de 4,50 m : JS de Dextérité, 3d6 dégâts (Concentration).",
                    "as a Magic action each turn, a 15-foot Cone: Dexterity save, 3d6 damage (Concentration)."));
                break;
            case "divine-favor":
                Say(Line("+1d4 dégâts radiants aux attaques avec une arme qui touchent (1 minute).", "+1d4 Radiant damage on weapon hits (1 minute)."));
                break;
            case "heroism":
                Say(Line("immunité contre l’état Effrayé et des points de vie temporaires au début de chaque tour (Concentration).",
                    "immune to the Frightened condition and Temporary Hit Points at the start of each turn (Concentration)."));
                Heroism(pc);
                break;
            case "protection-from-evil-and-good":
                Say(Line("Aberrations, Célestes, Élémentaires, Fées, Fiélons et Morts-vivants ont le Désavantage aux attaques contre vous (Concentration).",
                    "Aberrations, Celestials, Elementals, Fey, Fiends and Undead have Disadvantage on attacks against you (Concentration)."));
                break;
            case "magic-weapon":
                Say(Line("+1 aux jets d’attaque et de dégâts avec vos armes (1 heure).", "+1 to attack and damage rolls with your weapons (1 hour)."));
                break;
            case "spirit-guardians":
                Say(Line("des esprits protecteurs entourent le personnage (Émanation de 4,50 m, Concentration) : un adversaire au contact effectue un jet de sauvegarde de Sagesse quand il y entre ou y termine son tour (3d8 dégâts radiants, la moitié en cas de réussite).",
                    "protective spirits surround the character (15-foot Emanation, Concentration): an enemy in melee makes a Wisdom saving throw when it enters or ends its turn there (3d8 Radiant damage, half on a success)."));
                foreach (var enemy in Enemies.Where(e => !e.Dead && e.Range == CombatRange.Melee).ToList())
                    SpiritGuardians(enemy);
                break;
            case "haste":
                Say(LocalizedText.Create(l => $"  {spell.Name[l]}{l.Pick(" : ", ": ")}" + l.Pick(
                    $"Vitesse doublée, CA {pc.ArmorClass + 2}, Avantage aux JS de Dextérité, une action de plus à chaque tour (une attaque d’arme, Pointe ou Désengagement) ; léthargie à la fin du sort (Concentration).",
                    $"Speed doubled, AC {pc.ArmorClass + 2}, Advantage on Dexterity saves, one more action each turn (one weapon attack, Dash or Disengage); lethargy when the spell ends (Concentration).")));
                break;
            case "misty-step":
                // A 30-foot teleport: one band farther from every enemy, without Opportunity Attacks.
                foreach (var enemy in Enemies.Where(e => !e.Dead))
                    enemy.Range = (CombatRange)Math.Min((int)CombatRange.Far, (int)enemy.Range + 1);
                Say(Line($"téléportation à {RulesText.Distance(30, Language.French)}, plus loin de chaque adversaire (sans attaque d’Opportunité).",
                    $"teleport up to {RulesText.Distance(30, Language.English)}, farther from every enemy (no Opportunity Attacks)."));
                break;
            case "command":
                foreach (var t in WithExtraTargets(plan, target!))
                {
                    var result = RollSave(t, Ability.Wisdom, dc, null);
                    Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(t, Ability.Wisdom))[l]));
                    if (result.Success != true)
                    {
                        t.SkipTurn = true;
                        Say(LocalizedText.Create(l => l.Pick($"  « Halte ! » : {t.Name[l]} ne fera rien à son prochain tour.", $"  \"Halt!\": {t.Name[l]} will do nothing on its next turn.")));
                    }
                }
                break;
            case "sleep":
                foreach (var t in Enemies.Where(e => !e.Dead && e.Range == target!.Range).ToList())
                {
                    if (t.Monster?.ExhaustionImmunity == true)
                    {
                        Say(LocalizedText.Create(l => l.Pick($"  {t.Name[l]} ne dort pas (immunisé contre l’Épuisement).", $"  {t.Name[l]} does not sleep (immune to Exhaustion).")));
                        continue;
                    }
                    var result = RollSave(t, Ability.Wisdom, dc, null);
                    Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(t, Ability.Wisdom))[l]));
                    if (result.Success != true)
                    {
                        Inflict(t, Condition.Incapacitated, spell.Name);
                        t.ConcentrationBy = pc.Id;
                        t.SleepStage = 1;
                        t.SleepDc = dc;
                    }
                }
                break;
        }
    }

    // ───────────── Lasting effects ─────────────

    private SpellDefinition? ConcentrationSpell() =>
        ActorSheet.ActiveSpells.Select(id => _catalog.Spells.GetValueOrDefault(id)).FirstOrDefault(s => s?.Concentration == true);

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
        ActorSheet = Spellcasting.EndConcentration(ActorSheet, _catalog);
        ClearConcentrationConditions();
        if (spell.Id == "invisibility")
            Actor.Conditions = Actor.Conditions.Without(Condition.Invisible);
        if (spell.Id == "haste" && !Actor.Dead)
            Actor.Lethargic = true;
        RefreshPlayerArmorClass();
        Say(LocalizedText.Create(l => l.Pick($"  {Actor.Name[l]} perd sa concentration ({why[l]}) : {spell.Name[l]} prend fin.",
            $"  {Actor.Name[l]} loses concentration ({why[l]}): {spell.Name[l]} ends.")));
    }

    /// <summary>The <see cref="Actor"/>'s Concentration spell ends: what it did to the enemies ends too.</summary>
    private void ClearConcentrationConditions()
    {
        foreach (var enemy in Enemies.Where(e => (e.ConcentrationBy ?? HeroId) == Actor.Id))
        {
            enemy.ConcentrationBy = null;
            foreach (var condition in enemy.SpellConditions)
                enemy.Conditions = enemy.Conditions.Without(Enum.Parse<Condition>(condition));
            enemy.SpellConditions = [];
            enemy.HoldDc = 0;
            enemy.Shining = false;
            enemy.Marked = false;
            enemy.Hexed = false;
            enemy.EnsnaredDice = null;
            enemy.Fleeing = false;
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
        if (!HasEffect("invisibility"))
            return;
        ActorSheet = Spellcasting.EndEffect(ActorSheet, "invisibility");
        Actor.Conditions = Actor.Conditions.Without(Condition.Invisible);
        Say(new("  Invisibilité prend fin.", "  Invisibility ends."));
    }

    /// <summary>End of a combatant's turn: an enemy in Spirit Guardians saves, a creature held by Hold Person repeats its Wisdom save.</summary>
    internal void EndTurnSpells(Combatant c)
    {
        if (!c.IsPlayer && !c.Dead && c.Range == CombatRange.Melee)
            SpiritGuardians(c);
        if (c.HoldDc <= 0 || c.Dead || !c.Conditions.Has(Condition.Paralyzed))
            return;
        var result = RollSave(c, Ability.Wisdom, c.HoldDc, Condition.Paralyzed);
        Say(LocalizedText.Create(l => "  " + D20TestText.Describe(result, SaveLabel(c, Ability.Wisdom))[l] + l.Pick(" (Immobilisation de personne)", " (Hold Person)")));
        if (result.Success != true)
            return;
        c.HoldDc = 0;
        c.Conditions = c.Conditions.Without(Condition.Paralyzed);
        c.SpellConditions = c.SpellConditions.Where(x => x != nameof(Condition.Paralyzed)).ToList();
        Say(LocalizedText.Create(l => l.Pick($"  {c.Name[l]} n’est plus paralysé.", $"  {c.Name[l]} is no longer paralyzed.")));
    }

    /// <summary>
    /// Spirit Guardians: an enemy entering the Emanation (the melee band), in it when the spell is cast or ending its turn
    /// there makes a Wisdom save (3d8 Radiant damage, half on a success), once per turn.
    /// </summary>
    private void SpiritGuardians(Combatant enemy)
    {
        foreach (var caster in Party.Where(p => HasEffect(p, "spirit-guardians")).ToList())
            As(caster, () => SpiritGuardiansOf(caster, enemy));
    }

    private void SpiritGuardiansOf(Combatant caster, Combatant enemy)
    {
        if (!HasEffect("spirit-guardians") || enemy.Dead || enemy.IsPlayer || enemy.GuardiansTurn == _turnCounter || IsOver)
            return;
        if (Stats().Spells.FirstOrDefault(s => s.Spell.Effect is SpellSpecialEffect { Id: "spirit-guardians" }) is not { } known)
            return;
        enemy.GuardiansTurn = _turnCounter;
        var spell = known.Spell;
        var dice = DiceExpression.Parse(SpellUpcast.AddDice("3d8", spell.Upcast?.Dice, Spellcasting.ExtraLevels(ActorSheet, spell)));
        var result = RollSave(enemy, Ability.Wisdom, Stats().SpellSaveDc(known.Ability), null);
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

    private CharacterSpell? VampiricTouchSpell() =>
        Stats().Spells.FirstOrDefault(s => s.Spell.Effect is SpellAttackEffect { Rider: "vampiricTouch" } && HasEffect(s.Spell.Id));

    /// <summary>Null when the player character can repeat the attack of Vampiric Touch against <paramref name="targetId"/> now (Magic action).</summary>
    public LocalizedText? CanVampiricTouch(string? targetId)
    {
        try
        {
            PrepareVampiricTouch(targetId);
            return null;
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
    }

    private (CharacterSpell Known, Combatant Target) PrepareVampiricTouch(string? targetId)
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer || VampiricTouchSpell() is not { } known)
            throw new LocalizedException("Aucune Caresse du vampire en cours.", "No Vampiric Touch in effect.");
        if (pc.ActionUsed)
            throw new LocalizedException("L’action de ce tour est déjà utilisée.", "This turn’s action is already used.");
        if (pc.SurgeUsed)
            throw new LocalizedException("L’action donnée par Fougue ne peut pas être l’action Magie.", "The action given by Action Surge cannot be the Magic action.");
        var target = targetId is null ? Enemies.Where(e => !e.Dead && e.Range == CombatRange.Melee).OrderBy(e => e.HitPoints).FirstOrDefault() : Find(targetId);
        if (target is null || target.Dead || target.IsPlayer)
            throw new LocalizedException("Aucun adversaire au contact.", "No enemy in melee.");
        if (target.Range != CombatRange.Melee)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est hors d’allonge : approchez-vous d’abord.", $"{target.Name[l]} is out of reach: move closer first.")));
        return (known, target);
    }

    /// <summary>Vampiric Touch: the melee spell attack again (Magic action on a later turn, no spell slot).</summary>
    public void VampiricTouch(string? targetId = null)
    {
        var (known, target) = PrepareVampiricTouch(targetId);
        var pc = Current;
        pc.ActionUsed = true;
        pc.AttacksLeft = 0;
        EndSanctuary(pc);
        int before = target.HitPoints;
        if (ResolveAttack(pc, SpellAttackOption(known, Spellcasting.ExtraLevels(ActorSheet, known.Spell)), target, AttackKind.Normal))
            DrainLife(pc, known.Spell, before - target.HitPoints);
        CheckOutcome();
    }

    // ───────────── Spiritual Weapon ─────────────

    private CharacterSpell? SpiritualWeaponSpell() =>
        HasEffect("spiritual-weapon") ? Stats().Spells.FirstOrDefault(s => s.Spell.Effect is SpellAttackEffect { Rider: "spiritualWeapon" }) : null;

    /// <summary>Null when the Spiritual Weapon can attack <paramref name="targetId"/> (or any enemy) now, as a Bonus Action.</summary>
    public LocalizedText? CanSpiritualWeapon(string? targetId)
    {
        try
        {
            PrepareSpiritualWeapon(targetId);
            return null;
        }
        catch (LocalizedException ex)
        {
            return ex.Text;
        }
    }

    private (CharacterSpell Known, Combatant Target) PrepareSpiritualWeapon(string? targetId)
    {
        EnsureCanAct();
        var pc = Current;
        if (!pc.IsPlayer || SpiritualWeaponSpell() is not { } known)
            throw new LocalizedException("Aucune arme spirituelle en jeu.", "No Spiritual Weapon in play.");
        if (pc.BonusActionUsed)
            throw new LocalizedException("L’action Bonus de ce tour est déjà utilisée.", "This turn’s Bonus Action is already used.");
        var target = targetId is null ? Enemies.Where(e => !e.Dead).OrderBy(e => e.Range).ThenBy(e => e.HitPoints).FirstOrDefault() : Find(targetId);
        if (target is null || target.Dead || target.IsPlayer)
            throw new LocalizedException("Cible invalide.", "Invalid target.");
        if (target.Range.Feet() > (known.Spell.RangeFeet ?? 0))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{target.Name[l]} est trop loin de l’arme spirituelle.", $"{target.Name[l]} is too far from the Spiritual Weapon.")));
        return (known, target);
    }

    /// <summary>The Spiritual Weapon moves and attacks again (Bonus Action on a later turn).</summary>
    public void SpiritualWeapon(string? targetId = null)
    {
        var (known, target) = PrepareSpiritualWeapon(targetId);
        var pc = Current;
        pc.BonusActionUsed = true;
        EndSanctuary(pc);
        ResolveAttack(pc, SpellAttackOption(known, Spellcasting.ExtraLevels(ActorSheet, known.Spell)), target, AttackKind.Normal);
        CheckOutcome();
    }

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
        if (damage <= 0 || ConcentrationSpell() is null)
            return;
        if (Actor.HitPoints == 0)
        {
            EndConcentration(new("inconscient", "unconscious"));
            return;
        }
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
        pc.ReactionUsed = true;
        ActorSheet = Spellcasting.Cast(ActorSheet, plan);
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
            var result = RollSave(c, Ability.Wisdom, c.SleepDc, null);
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
        if (damage <= 0 || target.IsPlayer)
            return;
        if (target.SleepStage > 0 && !target.Dead)
            WakeUp(target);
        if (target.TurnedUntilRound > 0 && !target.Dead)
            EndTurned(target, new("dégâts", "damage"));
        if (attacker.IsPlayer && target.Conditions.Has(Condition.Charmed) && !target.Dead)
        {
            target.Conditions = target.Conditions.Without(Condition.Charmed);
            Say(LocalizedText.Create(l => l.Pick($"  {target.Name[l]} n’est plus charmé.", $"  {target.Name[l]} is no longer charmed.")));
        }
    }
}
