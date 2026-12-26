using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Magic;

/// <summary>What casting a spell costs.</summary>
public enum CastCost
{
    /// <summary>A cantrip.</summary>
    Cantrip,
    /// <summary>A ritual: 10 minutes longer, no spell slot.</summary>
    Ritual,
    /// <summary>Magic Initiate's cast without a spell slot (once per Long Rest).</summary>
    FreeCast,
    /// <summary>Without a spell slot, at will (Eldritch Invocations).</summary>
    AtWill,
    /// <summary>Read from a Spell Scroll, which crumbles to dust (<see cref="CastPlan.ScrollId"/>).</summary>
    Scroll,
    /// <summary>A charge of a magic item (a wand: <see cref="CastPlan.ScrollId"/> is its id).</summary>
    Charge,
    /// <summary>
    /// Once per dawn from a magic item, each of its spells (Helm of Telepathy: <see cref="CastPlan.ScrollId"/> is the use's key,
    /// <see cref="MagicItems.DailyKey"/>).
    /// </summary>
    Daily,
    /// <summary>A spell slot of the spell's level.</summary>
    Slot,
}

/// <summary>A spell the character is able to cast now, what it costs and the spell slot level used (the spell's level unless upcast).</summary>
public sealed record CastPlan(CharacterSpell Spell, CastCost Cost, int SlotLevel = 0)
{
    /// <summary>The Spell Scroll read (<see cref="CastCost.Scroll"/>): its item id, used up by the cast.</summary>
    public string? ScrollId { get; init; }

    /// <summary>
    /// A scroll of a spell of a higher level than the reader can cast: the DC of the ability check (spellcasting ability) that
    /// decides whether it is cast (10 + the spell's level); a failure, the spell vanishes from the scroll. Null otherwise.
    /// </summary>
    public int? ScrollCheckDc { get; init; }

    /// <summary>The save DC an item sets for the spell it casts (Wand of Web: 15); null: the caster's.</summary>
    public int? FixedDc { get; init; }

    /// <summary>An item's spell that can target only its user (Ring of Jumping).</summary>
    public bool SelfOnly { get; init; }

    /// <summary>Spell slot levels above the spell's level ("Using a Higher-Level Spell Slot").</summary>
    public int ExtraLevels => Cost == CastCost.Slot ? Math.Max(0, SlotLevel - Spell.Spell.Level) : 0;

    /// <summary>Damage or healing dice of the spell cast with this plan.</summary>
    public string Dice(string baseDice) => SpellUpcast.AddDice(baseDice, Spell.Spell.Upcast?.Dice, ExtraLevels);

    /// <summary>Hit Points of the spell (Aid, False Life) increased for the slot used: <see cref="SpellUpcast.HitPoints"/> per level above the spell's.</summary>
    public int ExtraHitPoints => (Spell.Spell.Upcast?.HitPoints ?? 0) * ExtraLevels;

    public LocalizedText CostText => Cost switch
    {
        CastCost.Cantrip => new("sort mineur", "cantrip"),
        CastCost.Ritual => new("rituel, sans emplacement (10 minutes de plus)", "ritual, no spell slot (10 more minutes)"),
        CastCost.FreeCast => new("sans emplacement (une fois par Repos long)", "no spell slot (once per Long Rest)"),
        CastCost.AtWill => new("à volonté, sans emplacement", "at will, no spell slot"),
        CastCost.Scroll => new("parchemin de sort, sans emplacement", "spell scroll, no spell slot"),
        CastCost.Charge => new("une charge de l’objet, sans emplacement", "one charge of the item, no spell slot"),
        CastCost.Daily => new("une fois par aube par l’objet, sans emplacement", "once per dawn from the item, no spell slot"),
        _ => LocalizedText.Create(l => l.Pick($"emplacement du niveau {SlotLevel}", $"level {SlotLevel} spell slot")),
    };
}

/// <summary>
/// Casting rules shared by exploration (GM action) and fights: which spell, whether it can be cast, what it costs,
/// and the lasting effects kept on the sheet (<see cref="CharacterSheet.ActiveSpells"/>, one Concentration spell at a time).
/// </summary>
public static class Spellcasting
{
    /// <summary>Spells whose effect lasts and is tracked on the sheet once cast.</summary>
    public static readonly IReadOnlySet<string> LastingEffects = new HashSet<string>
        { "bless", "shield-of-faith", "mage-armor", "guidance", "resistance", "sanctuary", "shillelagh", "aid", "invisibility", "mislead", "summon-dragon", "animate-objects", "spiritual-weapon", "arcane-hand", "spirit-guardians", "haste",
          "divine-favor", "fog-cloud", "heroism", "protection-from-evil-and-good", "dispel-evil-and-good", "magic-weapon", "hunters-mark", "barkskin", "longstrider", "pass-without-trace", "dragons-breath", "hex", "blur", "light", "warding-bond", EnlargeEffect,
          FlyEffect, SeeInvisibilityEffect, "death-ward", "freedom-of-movement", "greater-invisibility", "stoneskin", "fire-shield", "conjure-woodland-beings", "conjure-minor-elementals",
          "globe-of-invulnerability", "true-seeing", "flesh-to-stone", "irresistible-dance",
          "animal-shapes", "antimagic-field", "holy-aura", "mind-blank", "maze", "conjure-celestial", "forcecage", "foresight" };

    /// <summary>The spells that make the caster Invisible until they attack, deal damage or cast a spell (Invisibility, Mislead).</summary>
    public static readonly IReadOnlySet<string> InvisibilityEffects = new HashSet<string> { "invisibility", "mislead" };

    /// <summary>Lasting effects that survive a Short Rest and the end of a fight (Mage Armor, Aid: 8 hours; Foresight: 8 hours).</summary>
    public static readonly IReadOnlySet<string> LongEffects = new HashSet<string> { "mage-armor", "aid", "magic-weapon", "barkskin", "longstrider", "warding-bond", "death-ward", "foresight" };

    /// <summary>Aid: Hit Point maximum and current Hit Points increased by 5 with a level 2 slot (5 more per slot level above).</summary>
    public const int AidHitPoints = 5;

    /// <summary>The Hit Points Aid gives the character now: 0 when it is not active, else 5 + 5 per slot level above 2.</summary>
    public static int AidHitPointsOf(CharacterSheet sheet, RulesCatalog catalog) =>
        sheet.ActiveSpells.Contains("aid") && catalog.Spells.TryGetValue("aid", out var aid)
            ? AidHitPoints + (aid.Upcast?.HitPoints ?? 0) * ExtraLevels(sheet, aid)
            : 0;

    /// <summary>False Life: 2d4 + 4 Temporary Hit Points, 5 more per slot level above 1; the total and the dice rolled.</summary>
    public static (int Amount, string Dice) FalseLife(CastPlan plan, Core.Dice.IRandomSource random)
    {
        int first = random.NextInt(1, 4), second = random.NextInt(1, 4);
        int extra = plan.ExtraHitPoints;
        return (first + second + 4 + extra, $"2d4 [{first}, {second}] + 4" + (extra > 0 ? $" + {extra}" : ""));
    }

    /// <summary>Spell slot levels above the spell's own level of an active lasting spell (0 when cast with a slot of its level).</summary>
    public static int ExtraLevels(CharacterSheet sheet, SpellDefinition spell) =>
        sheet.ActiveSpells.Contains(spell.Id) && sheet.ActiveSpellSlots.TryGetValue(spell.Id, out int slot) ? Math.Max(0, slot - spell.Level) : 0;

    /// <summary>Conditions Lesser Restoration ends, in the order it picks one.</summary>
    public static readonly IReadOnlyList<Conditions.Condition> RestorableConditions =
        [Conditions.Condition.Paralyzed, Conditions.Condition.Poisoned, Conditions.Condition.Blinded, Conditions.Condition.Deafened];

    /// <summary>Id of the lasting effect a spell leaves (its id), or null: special effects of <see cref="LastingEffects"/>, Spiritual Weapon.</summary>
    public static string? LastingEffect(SpellDefinition spell) => spell.Effect switch
    {
        SpellSpecialEffect special when LastingEffects.Contains(special.Id) => spell.Id,
        SpellAttackEffect { Rider: "spiritualWeapon" or "vampiricTouch" } => spell.Id,
        SpellSmiteEffect { Rider: "shining" or "ensnaring" } => spell.Id,
        // Cloudkill, Insect Plague: the area lasts with the Concentration.
        SpellSaveEffect { Lingers: true, Damage: not null } => spell.Id,
        _ => null,
    };

    /// <summary>A spell of the catalog by id or name in either language (case, accents and spacing ignored).</summary>
    public static SpellDefinition? Find(RulesCatalog catalog, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        // By its id: what automatic turns ask for, hundreds of times each.
        if (catalog.Spells.TryGetValue(text, out var known))
            return known;
        var key = RulesText.Normalize(text);
        return catalog.Spells.Values.FirstOrDefault(s => s.Id == text || RulesText.Normalize(s.Id) == key
            || RulesText.Normalize(s.Name.French) == key || RulesText.Normalize(s.Name.English) == key);
    }

    /// <summary>Names of the spells the character can cast, for error messages.</summary>
    public static string Castable(CharacterStats stats, Language l) =>
        stats.Spells.Count == 0 ? l.Pick("aucun", "none") : string.Join(", ", stats.Spells.Select(s => s.Spell.Name[l]));

    /// <summary>How the character can cast <paramref name="spell"/>; throws <see cref="LocalizedException"/> when it can't.</summary>
    /// <param name="ritual">Cast as a ritual (no slot; Ritual Adept allows spellbook spells that are not prepared).</param>
    /// <param name="slotLevel">Spell slot level to use (upcasting); null = Magic Initiate's free cast first, then the lowest slot left.</param>
    public static CastPlan Plan(CharacterStats stats, SpellDefinition spell, bool ritual, int? slotLevel = null)
    {
        var known = stats.Spells.FirstOrDefault(s => s.Spell == spell);
        if (ritual)
        {
            if (!spell.Ritual)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{spell.Name[l]} ne peut pas être lancé comme rituel.", $"{spell.Name[l]} cannot be cast as a ritual.")));
            if (known is not null)
                return new CastPlan(known, CastCost.Ritual);
            if (stats.RitualAdept && stats.Spellbook.Contains(spell) && stats.SpellcastingAbilities.TryGetValue("wizard", out var ability))
                return new CastPlan(new CharacterSpell(spell, ability, new("Grimoire", "Spellbook")), CastCost.Ritual);
        }
        if (known is null)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{stats.Sheet.Name} ne connaît pas ou n’a pas préparé le sort {spell.Name[l]}. Sorts disponibles : {Castable(stats, l)}.",
                $"{stats.Sheet.Name} does not know or has not prepared {spell.Name[l]}. Available spells: {Castable(stats, l)}.")));
        if (stats.UntrainedArmor is { } armor)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Impossible de lancer un sort en portant {armor.Name[l]} sans formation.", $"Cannot cast spells while wearing {armor.Name[l]} without training.")));
        if (spell.IsCantrip)
            return new CastPlan(known, CastCost.Cantrip);
        if (known.AtWill && slotLevel is null)
            return new CastPlan(known, CastCost.AtWill, spell.Level);
        if (slotLevel is { } wanted)
        {
            if (wanted < spell.Level || wanted > stats.SpellSlots.Count)
                throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                    $"Impossible de lancer {spell.Name[l]} avec un emplacement du niveau {wanted}.", $"Cannot cast {spell.Name[l]} with a level {wanted} spell slot.")));
            if (stats.RemainingSlots(wanted) > 0)
                return new CastPlan(known, CastCost.Slot, wanted);
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Plus d’emplacement de sort du niveau {wanted} (repos nécessaire).", $"No level {wanted} spell slot left (rest needed).")));
        }
        if (known.FreeCastId is { } freeCast && stats.RemainingUses(stats.FreeCasts.Single(f => f.Id == freeCast)) > 0)
            return new CastPlan(known, CastCost.FreeCast, spell.Level);
        for (int level = spell.Level; level <= stats.SpellSlots.Count; level++)
            if (stats.RemainingSlots(level) > 0)
                return new CastPlan(known, CastCost.Slot, level);
        bool higher = stats.SpellSlots.Count > spell.Level;
        throw new LocalizedException(LocalizedText.Create(l => l.Pick(
            $"Plus d’emplacement de sort du niveau {spell.Level}{(higher ? " ou plus" : "")} pour lancer {spell.Name[l]} (repos nécessaire).",
            higher ? $"No spell slot of level {spell.Level} or higher left to cast {spell.Name[l]} (rest needed)." : $"No level {spell.Level} spell slot left to cast {spell.Name[l]} (rest needed).")
            + (spell.Ritual && !ritual ? l.Pick(" Il peut être lancé comme rituel.", " It can be cast as a ritual.") : "")));
    }

    /// <summary>
    /// Reading a Spell Scroll of <paramref name="spell"/> the character carries ("Spell Scroll"): the spell must be on one of
    /// their class's spell lists (else the scroll is unintelligible), cast with that list's ability; a spell of a higher level
    /// than any spell slot they have asks an ability check (<see cref="CastPlan.ScrollCheckDc"/>). The scroll's own save DC and
    /// attack bonus are not used: the reader's apply (the game's simplification).
    /// </summary>
    /// <exception cref="LocalizedException">No such scroll carried, or a spell not on the character's lists.</exception>
    public static CastPlan PlanScroll(CharacterStats stats, SpellDefinition spell)
    {
        var scrollId = Crafting.ScrollId(spell.Id);
        // No scroll, but a wand of the spell with a charge left: any user casts it (with the wand's DC when it sets one).
        if (!stats.Sheet.Inventory.Any(e => e.ItemId == scrollId) && MagicItems.WandOf(stats, spell.Id) is { } wand)
        {
            var use = (SpellItemUse)wand.Use!;
            var wandAbility = spell.Lists.Where(stats.SpellcastingAbilities.ContainsKey).Select(list => (Ability?)stats.SpellcastingAbilities[list]).FirstOrDefault()
                ?? stats.SpellcastingAbilities.Values.Cast<Ability?>().FirstOrDefault() ?? Ability.Charisma;
            return new CastPlan(new CharacterSpell(spell, wandAbility, wand.Name) { FixedAttackBonus = use.AttackBonus }, use.OncePerDawn ? CastCost.Daily : wand.Charges > 0 ? CastCost.Charge : CastCost.AtWill, spell.Level)
            {
                ScrollId = use.OncePerDawn ? MagicItems.DailyKey(wand.Id, spell.Id) : wand.Id, FixedDc = use.Dc, SelfOnly = use.SelfOnly,
            };
        }
        if (!stats.Sheet.Inventory.Any(e => e.ItemId == scrollId))
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{stats.Sheet.Name} n’a pas de parchemin de {spell.Name[l]}.", $"{stats.Sheet.Name} has no scroll of {spell.Name[l]}.")));
        if (stats.UntrainedArmor is { } armor)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"Impossible de lancer un sort en portant {armor.Name[l]} sans formation.", $"Cannot cast spells while wearing {armor.Name[l]} without training.")));
        if (spell.Lists.Where(stats.SpellcastingAbilities.ContainsKey).Select(list => (Ability?)stats.SpellcastingAbilities[list]).FirstOrDefault() is not { } ability)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick(
                $"{spell.Name[l]} n’est pas sur la liste de sorts de {stats.Sheet.Name} : le parchemin lui est inintelligible.",
                $"{spell.Name[l]} is not on {stats.Sheet.Name}’s spell list: the scroll is unintelligible to them.")));
        int highest = Enumerable.Range(1, stats.SpellSlots.Count).Where(level => stats.SpellSlots[level - 1].Maximum > 0).DefaultIfEmpty(0).Max();
        return new CastPlan(new CharacterSpell(spell, ability, new("Parchemin de sort", "Spell Scroll")), CastCost.Scroll, spell.Level)
        {
            ScrollId = scrollId,
            ScrollCheckDc = spell.Level > highest && !spell.IsCantrip ? 10 + spell.Level : null,
        };
    }

    /// <summary>Boon of Spell Recall's feat id (<c>Content/Data/feats.json</c>), checked straight on <c>CharacterStats.Feats</c>.</summary>
    public const string SpellRecallFeatId = "boon-of-spell-recall";

    /// <summary>
    /// Spends what the cast costs and records its lasting effect (ending the previous Concentration spell).
    /// </summary>
    /// <param name="stats">The caster's stats and <paramref name="random"/>: together, Boon of Spell Recall's Free Casting
    /// (a level 1-4 spell slot spent rolls 1d4; a result matching the slot's level keeps it instead of spending it). Every
    /// caller that already has them in scope passes them; <c>Srd521PlayerCharacter.CastWithoutRoll</c> (a spell needing no
    /// roll of its own, cast through the GM's non-rolling <c>Apply</c>) does not — a genuine architecture limit, since
    /// <c>IPlayerCharacter.Apply</c> carries no random source by design, not a shortcut taken here.</param>
    public static CharacterSheet Cast(CharacterSheet sheet, CastPlan plan, CharacterStats? stats = null, IRandomSource? random = null)
    {
        sheet = plan.Cost switch
        {
            CastCost.FreeCast => sheet.WithExpendedUse(plan.Spell.FreeCastId!),
            CastCost.Slot => SpendSlot(sheet, plan.SlotLevel, stats, random),
            CastCost.Scroll => Equipment.Remove(sheet, plan.ScrollId!),
            CastCost.Charge or CastCost.Daily => MagicItems.SpendCharge(sheet, plan.ScrollId!),
            _ => sheet,
        };
        var spell = plan.Spell.Spell;
        if (spell.Concentration)
            sheet = EndConcentration(sheet);
        if (LastingEffect(spell) is { } effect)
        {
            if (!sheet.ActiveSpells.Contains(effect))
                sheet = sheet with { ActiveSpells = [.. sheet.ActiveSpells, effect] };
            // Cast again: its duration starts over.
            sheet = spell.DurationMinutes is { } minutes
                ? sheet.WithEffect(new TimedEffect(TimedEffect.OfSpell(effect), EffectEnd.Timer, minutes))
                : sheet.WithoutEffect(TimedEffect.OfSpell(effect));
            // The slot level matters for the effect's later turns (Spiritual Weapon, Spirit Guardians…) and for Aid.
            var slots = new Dictionary<string, int>(sheet.ActiveSpellSlots);
            if (plan.ExtraLevels > 0)
                slots[effect] = plan.SlotLevel;
            else
                slots.Remove(effect);
            sheet = sheet with { ActiveSpellSlots = slots };
        }
        return sheet;
    }

    /// <summary>
    /// Spends a spell slot, unless Boon of Spell Recall's Free Casting keeps it: whenever a level 1-4 slot is spent, 1d4 is
    /// rolled; a result matching the slot's level keeps it instead of spending it (the exact SRD text — no limit on how
    /// often, and it doesn't cost an action or use up anything else).
    /// </summary>
    private static CharacterSheet SpendSlot(CharacterSheet sheet, int slotLevel, CharacterStats? stats, IRandomSource? random)
    {
        if (random is not null && slotLevel is >= 1 and <= 4 && stats is not null && stats.Feats.Contains(SpellRecallFeatId)
            && random.NextInt(1, 4) == slotLevel)
            return sheet;
        return sheet.WithExpendedUse(CharacterStats.SpellSlotId(slotLevel));
    }

    /// <summary>Disciple of Life: 2 + the slot's level more Hit Points when a spell cast with a spell slot restores Hit Points; else 0.</summary>
    public static int DiscipleOfLife(CharacterStats stats, CastPlan plan) =>
        stats.DiscipleOfLifeSource is not null && plan.Cost == CastCost.Slot && plan.Spell.Spell.Effect is SpellHealEffect ? 2 + plan.SlotLevel : 0;

    /// <summary>Ends the active Concentration spell, if any.</summary>
    public static CharacterSheet EndConcentration(CharacterSheet sheet, RulesCatalog? catalog = null)
    {
        catalog ??= Content.ContentLoader.LoadSrd();
        // Spells received from another member are kept: their Concentration is the caster's.
        return (sheet with
        {
            ActiveSpells = sheet.ActiveSpells.Where(id => sheet.ReceivedSpells.ContainsKey(id) || (catalog.Spells.TryGetValue(id, out var s) && !s.Concentration)).ToList(),
            ConcentrationElsewhere = null,
        }).WithoutStaleEffects();
    }

    /// <summary>The Concentration spell the character keeps up: one on themselves (not received), else one on someone else.</summary>
    public static SpellDefinition? ConcentrationOf(CharacterSheet sheet, RulesCatalog catalog) =>
        sheet.ActiveSpells.Where(id => !sheet.ReceivedSpells.ContainsKey(id)).Select(id => catalog.Spells.GetValueOrDefault(id)).FirstOrDefault(s => s?.Concentration == true)
        ?? (sheet.ConcentrationElsewhere is { } elsewhere ? catalog.Spells.GetValueOrDefault(elsewhere) : null);

    /// <summary>Spells whose effect may be cast on another member of the party and kept on their sheet.</summary>
    public static readonly IReadOnlySet<string> AllyEffects = new HashSet<string>
        { "bless", "shield-of-faith", "mage-armor", "guidance", "resistance", "sanctuary", "aid", "invisibility", "haste", "heroism",
          "protection-from-evil-and-good", "barkskin", "longstrider", "warding-bond", EnlargeEffect, FlyEffect, "death-ward", "freedom-of-movement", "greater-invisibility", "stoneskin",
          "mind-blank", "foresight" };

    /// <summary>Enlarge/Reduce: its "enlarge" effect on a willing member of the party (the "reduce" effect stays told by the GM).</summary>
    public const string EnlargeEffect = "enlarge-reduce";

    /// <summary>Fly: a Fly Speed of <see cref="FlySpeed"/> feet on the caster or a willing member of the party (<c>CharacterStats.FlySpeed</c>).</summary>
    public const string FlyEffect = "fly";
    public const int FlySpeed = 60;

    /// <summary>See Invisibility: the caster sees Invisible creatures as if visible (1 hour, it survives a fight).</summary>
    public const string SeeInvisibilityEffect = "see-invisibility";

    /// <summary>
    /// <paramref name="target"/> receives the lasting effect of a spell <paramref name="caster"/> cast on them (the cost was paid
    /// by the caster): recorded like the caster's own (duration, slot level), marked as received when it needs the caster's
    /// Concentration (or when it is bound to the caster, Warding Bond); Aid's Hit Points are added.
    /// </summary>
    public static CharacterSheet Receive(CharacterSheet target, CastPlan plan, string caster, RulesCatalog catalog)
    {
        var spell = plan.Spell.Spell;
        if (LastingEffect(spell) is not { } effect)
            return target;
        bool hadAid = effect == "aid" && target.ActiveSpells.Contains("aid");
        if (!target.ActiveSpells.Contains(effect))
            target = target with { ActiveSpells = [.. target.ActiveSpells, effect] };
        target = spell.DurationMinutes is { } minutes
            ? target.WithEffect(new TimedEffect(TimedEffect.OfSpell(effect), EffectEnd.Timer, minutes))
            : target.WithoutEffect(TimedEffect.OfSpell(effect));
        var slots = new Dictionary<string, int>(target.ActiveSpellSlots);
        if (plan.ExtraLevels > 0)
            slots[effect] = plan.SlotLevel;
        else
            slots.Remove(effect);
        var received = new Dictionary<string, string>(target.ReceivedSpells);
        if (spell.Concentration || effect == "warding-bond")
            received[effect] = caster;
        else
            received.Remove(effect);
        target = target with { ActiveSpellSlots = slots, ReceivedSpells = received };
        if (effect == "aid" && !hadAid)
            target = target with { CurrentHitPoints = target.CurrentHitPoints + AidHitPointsOf(target, catalog) };
        return target;
    }

    /// <summary>
    /// The caster of a spell cast on another member: its effect is not on the caster (Bless excepted, whose blessing may include
    /// them), and a Concentration spell is kept up elsewhere.
    /// </summary>
    public static CharacterSheet CastOnAnother(CharacterSheet caster, SpellDefinition spell, bool hadEffect)
    {
        if (spell.Id != "bless" && !hadEffect)
            caster = EndEffect(caster, spell.Id);
        return spell.Concentration && !caster.ActiveSpells.Contains(spell.Id) ? caster with { ConcentrationElsewhere = spell.Id } : caster;
    }

    /// <summary>
    /// Received spells whose caster no longer keeps them up end: a Concentration spell when the caster's Concentration ended
    /// (or the caster is gone, dead, or out of the party), Warding Bond when the caster drops to 0 Hit Points.
    /// </summary>
    /// <param name="members">Every member's sheet, by name.</param>
    public static CharacterSheet DropOrphanedSpells(CharacterSheet target, IReadOnlyDictionary<string, CharacterSheet> members, RulesCatalog catalog)
    {
        if (target.ReceivedSpells.Count == 0)
            return target;
        var kept = new Dictionary<string, string>();
        foreach (var (spell, casterName) in target.ReceivedSpells)
        {
            bool holds = target.ActiveSpells.Contains(spell) && members.TryGetValue(casterName, out var caster) && !caster.Dead
                && (spell == "warding-bond" ? caster.CurrentHitPoints > 0
                    : caster.ActiveSpells.Contains(spell) && !caster.ReceivedSpells.ContainsKey(spell) || caster.ConcentrationElsewhere == spell);
            if (holds)
                kept[spell] = casterName;
            else
                target = EndEffect(target, spell);
        }
        return target with { ReceivedSpells = kept };
    }

    /// <summary>Removes one active effect (e.g. Guidance once its check is rolled).</summary>
    public static CharacterSheet EndEffect(CharacterSheet sheet, string spellId) =>
        (sheet with { ActiveSpells = sheet.ActiveSpells.Where(id => id != spellId).ToList() }).WithoutEffect(TimedEffect.OfSpell(spellId));

    /// <summary>Lasting effects that survive the end of a fight but not a rest (Light: 1 hour).</summary>
    public static readonly IReadOnlySet<string> HourEffects = new HashSet<string> { "light", SeeInvisibilityEffect, "freedom-of-movement", "fire-shield", "true-seeing" };

    /// <summary>Short effects end with a fight or a rest; Mage Armor lasts until a Long Rest, Light (1 hour) survives a fight.</summary>
    public static CharacterSheet EndShortEffects(CharacterSheet sheet, bool afterFight = false)
    {
        var kept = sheet.ActiveSpells.Where(id => LongEffects.Contains(id) || afterFight && HourEffects.Contains(id)).ToList();
        var concentration = sheet.ConcentrationElsewhere is { } elsewhere && (LongEffects.Contains(elsewhere) || afterFight && HourEffects.Contains(elsewhere)) ? elsewhere : null;
        return (sheet with
        {
            ActiveSpells = kept,
            ReceivedSpells = sheet.ReceivedSpells.Where(r => kept.Contains(r.Key)).ToDictionary(r => r.Key, r => r.Value),
            ConcentrationElsewhere = concentration,
        }).WithoutStaleEffects();
    }
}
