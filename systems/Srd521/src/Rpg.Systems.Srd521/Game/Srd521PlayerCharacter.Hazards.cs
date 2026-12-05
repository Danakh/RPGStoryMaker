using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;
using static Rpg.Systems.Srd521.Game.Srd521GameRules;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Dangers outside fights (SRD "Hazards", traps and poisons): the GM's hazard action — damage dice of a type, an optional
/// saving throw (half damage or no effect on a success), a condition or a level of Exhaustion on a failure, on one character
/// or the whole party —, end_condition and heal (an NPC's care).
/// </summary>
/// <remarks>
/// Simplifications: a character dropped to 0 Hit Points outside a fight is stabilized by a conscious companion, else rolls
/// their Death Saving Throws at once; once Stable, they wake up with 1 HP (1d4 hours later, told to the GM). A hazard
/// without damage (extreme cold or heat) is automatically resisted by a character with Resistance to its damage type, and
/// extreme heat (Fire, no damage, Exhaustion) is saved with Disadvantage in Medium or Heavy armor. A hazard on the whole
/// party rolls its damage once; each member saves on their own.
/// </remarks>
public sealed partial class Srd521PlayerCharacter
{
    /// <summary>Most dice a hazard or an NPC's healing may roll (a fall: 20d6 at most).</summary>
    internal const int MaxHazardDice = 20;

    /// <summary>The parsed parameters of a hazard action.</summary>
    private sealed record HazardSpec(DiceExpression? Damage, DamageType Type, Ability? SaveAbility, int Dc, bool HalfOnSuccess,
        Condition? Condition, bool Exhaustion, bool Suffocation, EffectEnd EndsWith, bool WholeParty, string? Reason)
    {
        /// <summary>
        /// The hazard's saving throw in the common vocabulary (<see cref="SaveEffect"/>), null without one: its damage taken
        /// (half or none on a success, Evasion) is the same arithmetic as a spell's or a monster's.
        /// </summary>
        public SaveEffect? Save => SaveAbility is { } ability
            ? new(ability, Dc)
            {
                Damage = Damage is null ? null : new DamageEffect(Damage.ToString(), Type),
                HalfOnSuccess = HalfOnSuccess,
                Condition = Condition is { } condition ? new ConditionEffect(condition) { Lasting = new() { End = EndsWith, Minutes = ConditionMinutes(EndsWith) } } : null,
            }
            : null;

        /// <summary>An SRD poison (<see cref="PoisonItemUse"/>, by item id): it says everything else.</summary>
        public string? PoisonId { get; init; }
        /// <summary>The Exhaustion level comes from dehydration: no rest removes it until the character drinks a full day's water.</summary>
        public bool Dehydration { get; init; }
    }

    /// <summary>Damage dice rolled once for everyone a hazard hits.</summary>
    private sealed record RolledDamage(int Amount, string Dice);

    private LocalizedText? ValidateHazard(GmAction action, out HazardSpec? spec)
    {
        spec = null;
        if (Sheet.Dead)
            return new($"{Sheet.Name} est mort.", $"{Sheet.Name} is dead.");
        return ParseHazard(action, out spec);
    }

    /// <summary>A hazard written in an adventure (planned roll, consequence of a failed check), checked without a character.</summary>
    internal static LocalizedText? ValidateHazardParameters(GmAction action) => ParseHazard(action, out _);

    /// <summary>"Danger : 2d10 contondants, jet de sauvegarde de Dextérité DD 13 (réussite : moitié des dégâts)" for a hazard written in the content.</summary>
    internal static LocalizedText? DescribeHazard(GmAction action) => ParseHazard(action, out var spec) is null ? HazardLabel(spec!, withReason: false) : null;

    private static LocalizedText? ParseHazard(GmAction action, out HazardSpec? spec)
    {
        spec = null;
        bool wholeParty = false;
        if (action.GetString("targets") is { } targets)
        {
            if (Find(HazardTargets, targets, t => t.Label) is not { } target)
                return Invalid("targets", targets);
            wholeParty = target.WholeParty;
        }
        // An SRD poison: its own saving throw and effects, whatever the other parameters say.
        var poisonName = action.GetString("poison");
        if (!IsNone(poisonName))
        {
            if (FindPoison(Content.ContentLoader.LoadSrd(), poisonName) is not { Use: PoisonItemUse poison } item)
                return Invalid("poison", poisonName);
            spec = new(null, DamageType.Poison, Ability.Constitution, poison.Dc, poison.HalfOnSuccess, null, false, false, EffectEnd.Timer, wholeParty, action.GetText("reason"))
            {
                PoisonId = item.Id,
            };
            return null;
        }
        if (ParseDice(action.GetString("damage"), "damage", out var damage) is { } diceError)
            return diceError;
        if (!RulesText.TryParseDamageType(action.GetString("damage_type"), out var type))
            return Invalid("damage_type", action.GetString("damage_type"));
        Ability? save = null;
        if (!IsNone(action.GetString("save")))
        {
            if (!RulesText.TryParseAbility(action.GetString("save"), out var ability))
                return Invalid("save", action.GetString("save"));
            save = ability;
        }
        int dc = action.GetInt("dc") ?? 0;
        if (save is not null && dc is < 1 or > 40)
            return Invalid("dc", action.GetInt("dc")?.ToString());
        bool half = true;
        if (action.GetString("on_success") is { } onSuccess)
        {
            if (Find(SaveOutcomes, onSuccess, o => o.Label) is not { } outcome)
                return Invalid("on_success", onSuccess);
            half = outcome.Half;
        }
        Condition? condition = null;
        bool exhaustion = false, suffocation = false, dehydration = false;
        var conditionText = action.GetString("condition");
        if (conditionText is not null && (SameName(conditionText, SuffocationLabel.French) || SameName(conditionText, SuffocationLabel.English)))
            exhaustion = suffocation = true;
        else if (conditionText is not null && (SameName(conditionText, DehydrationLabel.French) || SameName(conditionText, DehydrationLabel.English)))
            exhaustion = dehydration = true;
        else if (conditionText is not null && (SameName(conditionText, RulesText.Exhaustion.French) || SameName(conditionText, RulesText.Exhaustion.English)))
            exhaustion = true;
        else if (!TryParseAgainst(conditionText, out condition) || condition is { } parsed && !HazardConditions.Contains(parsed))
            return Invalid("condition", conditionText);
        var ends = EffectEnd.Long;
        if (action.GetString("until") is { } until)
        {
            if (Find(ConditionEnds, until, e => e.Label) is not { } end)
                return Invalid("until", until);
            ends = end.End;
        }
        if (damage is null && condition is null && !exhaustion)
            return new("Un danger inflige des dégâts (« damage »), un état ou de l'Épuisement (« condition ») ; sinon, raconte-le sans action.",
                "A hazard deals damage (\"damage\"), a condition or Exhaustion (\"condition\"); otherwise, narrate it without an action.");
        spec = new(damage, type, save, dc, half, condition, exhaustion, suffocation, ends, wholeParty, action.GetText("reason")) { Dehydration = dehydration };
        return null;
    }

    /// <summary>The entry of <paramref name="values"/> whose label (either language) is <paramref name="text"/>, or null.</summary>
    private static T? Find<T>(IReadOnlyList<T> values, string text, Func<T, LocalizedText> label) where T : struct =>
        values.Where(v => SameName(text, label(v).French) || SameName(text, label(v).English)).Select(v => (T?)v).FirstOrDefault();

    /// <summary>Damage or healing dice: "2d10", at most <see cref="MaxHazardDice"/> dice, no keep rules; "aucun" = none.</summary>
    private static LocalizedText? ParseDice(string? text, string parameter, out DiceExpression? dice)
    {
        dice = null;
        if (IsNone(text))
            return null;
        if (!DiceExpression.TryParse(text, out dice) || dice.Terms.OfType<DiceTerm>().Sum(t => t.Count) is var count && (count == 0 || count > MaxHazardDice)
            || dice.Terms.OfType<DiceTerm>().Any(t => t.Keep is not null))
        {
            dice = null;
            return LocalizedText.Create(l => l.Pick(
                $"Valeur invalide pour « {parameter} » : « {text} » (des dés comme « 2d10 », {MaxHazardDice} dés au plus, ou « aucun »).",
                $"Invalid value for \"{parameter}\": \"{text}\" (dice such as \"2d10\", {MaxHazardDice} dice at most, or \"none\")."));
        }
        return null;
    }

    private static bool IsNone(string? text) =>
        text is null || string.IsNullOrWhiteSpace(text) || SameName(text, NoCondition.French) || SameName(text, NoCondition.English)
        || RulesText.Normalize(text) is "0" or "aucune" or "rien" or "nothing";

    /// <summary>"Danger : 2d10 contondants, jet de sauvegarde de Dextérité DD 13 (réussite : moitié des dégâts), tout le groupe — reason".</summary>
    private static LocalizedText HazardLabel(HazardSpec spec, bool withReason = true) => LocalizedText.Create(l =>
    {
        if (spec.PoisonId is { } poisonId && Poisons.Find(Content.ContentLoader.LoadSrd(), poisonId) is { } found)
            return l.Pick("Poison : ", "Poison: ") + Poisons.Label(found.Item, found.Use)[l] + " — " + Poisons.Effect(found.Use)[l]
                + (spec.WholeParty ? l.Pick(", tout le groupe", ", the whole party") : "")
                + (withReason && spec.Reason is not null ? $" — {spec.Reason}" : "");
        var parts = new List<string>();
        if (spec.Damage is not null)
            parts.Add($"{spec.Damage} {RulesText.Name(spec.Type)[l]}");
        if (spec.Condition is { } condition)
            parts.Add(RulesText.Name(condition)[l]);
        if (spec.Exhaustion)
            parts.Add(spec.Suffocation ? l.Pick("1 niveau d’Épuisement (asphyxie)", "1 Exhaustion level (suffocation)")
                : spec.Dehydration ? l.Pick("1 niveau d’Épuisement (déshydratation)", "1 Exhaustion level (dehydration)")
                : l.Pick("1 niveau d’Épuisement", "1 Exhaustion level"));
        var text = l.Pick("Danger : ", "Hazard: ") + string.Join(", ", parts);
        if (spec.SaveAbility is { } save)
            text += l.Pick($", jet de sauvegarde {RulesText.OfAbility(save)} DD {spec.Dc}", $", DC {spec.Dc} {RulesText.Name(save)[l]} saving throw")
                + (spec.Damage is null ? "" : spec.HalfOnSuccess ? l.Pick(" (réussite : moitié des dégâts)", " (success: half damage)") : l.Pick(" (réussite : aucun effet)", " (success: no effect)"));
        if (spec.WholeParty)
            text += l.Pick(", tout le groupe", ", the whole party");
        return text + (withReason && spec.Reason is not null ? $" — {spec.Reason}" : "");
    });

    /// <summary>Who the hazard hits: this character, or every living member of the party.</summary>
    private IReadOnlyList<Srd521PlayerCharacter> HitBy(HazardSpec spec) => spec.WholeParty ? [.. PartyMembers] : [this];

    /// <summary>A hazard with dice to roll waits for the player; a condition without save is applied at once.</summary>
    private GmActionResult ApplyHazard(GmAction action)
    {
        ValidateHazard(action, out var spec);
        // Midnight Tears: nothing to roll before midnight.
        if (spec!.PoisonId is { } delayed && Poisons.Find(catalog, delayed) is { Use.Midnight: true })
        {
            var poisoned = HitBy(spec);
            var told = Lines(poisoned.Select(t => Named(t, poisoned, t.UndergoPoison(delayed, new SeededRandomSource(0)).Outcome)));
            return new GmActionApplied(told, told);
        }
        if (spec.Damage is not null || spec.SaveAbility is not null)
            return new GmRollRequired(HazardLabel(spec!));
        var targets = HitBy(spec);
        var outcome = Lines(targets.Select(t => Named(t, targets, t.Suffer(spec, failed: true, null, null))));
        return new GmActionApplied(outcome, outcome);
    }

    /// <summary>Rolls a hazard: the damage once, then each target's saving throw, damage and condition.</summary>
    private GmRollResolution RollHazard(GmAction action, IRandomSource random)
    {
        ValidateHazard(action, out var spec);
        var label = HazardLabel(spec!);
        RolledDamage? rolled = null;
        if (spec!.Damage is not null)
        {
            var roll = new DiceRoller(random).Roll(spec.Damage);
            rolled = new(Math.Max(0, roll.Total), string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value)));
        }
        var targets = HitBy(spec);
        bool? success = null;
        var details = new List<LocalizedText>();
        var reports = new List<LocalizedText>();
        foreach (var target in targets)
        {
            var (saved, saveText, outcome) = spec.PoisonId is { } poisonId ? target.UndergoPoison(poisonId, random) : target.Undergo(spec, rolled, random);
            if (target == this)
                success = saved;
            details.Add(Named(target, targets, saveText is null ? outcome : Lines([saveText, outcome])));
            reports.Add(Named(target, targets, LocalizedText.Create(l =>
                (saved is null ? "" : saved.Value ? l.Pick("RÉUSSITE. ", "SUCCESS. ") : l.Pick("ÉCHEC. ", "FAILURE. ")) + outcome[l])));
        }
        var detail = LocalizedText.Create(l => label[l] + "\n" + Lines(details)[l]);
        var report = LocalizedText.Create(l => label[l] + l.Pick(" : ", ": ") + string.Join(" ", reports.Select(r => r[l])));
        return new GmRollResolution(detail, report, success);
    }

    /// <summary>"Mira — …" when the hazard hits several members.</summary>
    private static LocalizedText Named(Srd521PlayerCharacter member, IReadOnlyList<Srd521PlayerCharacter> targets, LocalizedText text) =>
        targets.Count == 1 ? text : LocalizedText.Create(l => $"{member.Name} — {text[l]}");

    internal static LocalizedText Lines(IEnumerable<LocalizedText> lines)
    {
        var list = lines.ToList();
        return LocalizedText.Create(l => string.Join("\n", list.Select(line => line[l])));
    }

    /// <summary>This member's saving throw against the hazard, then what it does to them.</summary>
    private (bool? Success, LocalizedText? SaveText, LocalizedText Outcome) Undergo(HazardSpec spec, RolledDamage? rolled, IRandomSource random)
    {
        bool? success = null;
        LocalizedText? saveText = null;
        // Necklace of Adaptation: breathing normally in any environment, no suffocation.
        if (spec.Suffocation && Stats().BreathAnywhereSource is { } breath)
            return (null, null, LocalizedText.Create(l => l.Pick($"{Sheet.Name} respire normalement ({breath[l]}) : pas d’asphyxie.", $"{Sheet.Name} breathes normally ({breath[l]}): no suffocation.")));
        if (spec.SaveAbility is { } ability)
        {
            var stats = Stats();
            if (spec.Damage is null && stats.Resistances.Contains(spec.Type))
            {
                success = true;
                saveText = LocalizedText.Create(l => l.Pick($"Résistance ({RulesText.Name(spec.Type)[l]}) : réussite automatique.", $"Resistance ({RulesText.Name(spec.Type)[l]}): automatic success."));
            }
            else
            {
                var testSpec = D20TestSpec.Save(ability, spec.Dc) with { Against = spec.Condition };
                var setup = stats.BuildTest(testSpec, WildShapeBeast);
                AddSaveEffects(setup, testSpec, random);
                // Extreme heat: Disadvantage in Medium or Heavy armor.
                if (spec.Damage is null && spec.Type == DamageType.Fire && spec.Exhaustion
                    && stats.EquippedArmor?.Category is ArmorCategory.Medium or ArmorCategory.Heavy)
                    setup.AddAdvantage(LocalizedText.Create(l => l.Pick("chaleur, ", "heat, ") + RulesText.Name(stats.EquippedArmor.Category)[l]), RollMode.Disadvantage);
                var result = D20TestResolver.Resolve(setup, random);
                var inspired = Inspire(ref result, random);
                success = result.Success;
                var described = D20TestText.Describe(result, LocalizedText.Create(l => l.Pick($"Jet de sauvegarde {RulesText.OfAbility(ability)}", $"{RulesText.Name(ability)[l]} saving throw")));
                saveText = inspired is null ? described : LocalizedText.Create(l => described[l] + inspired[l]);
            }
        }
        // Evasion: a Dexterity save against a half-damage effect gives no damage on a success and half on a failure.
        bool evades = spec.Save?.Evaded(Stats().EvasionSource is not null) == true
            && !new[] { Condition.Incapacitated, Condition.Paralyzed, Condition.Petrified, Condition.Stunned, Condition.Unconscious }.Any(Sheet.Conditions.Has);
        return (success, saveText, Suffer(spec, success != true, rolled, random, evasion: evades));
    }

    /// <summary>
    /// Damage (the arithmetic of <see cref="SaveEffect.DamageTaken"/>: halved after a successful save, none when the save avoids it
    /// all, Evasion), then the condition on a failure.
    /// </summary>
    private LocalizedText Suffer(HazardSpec spec, bool failed, RolledDamage? rolled, IRandomSource? random, bool evasion = false)
    {
        var lines = new List<LocalizedText>();
        if (rolled is not null && (failed || spec.HalfOnSuccess))
        {
            if (evasion && !failed)
            {
                var evasionName = Stats().EvasionSource!;
                lines.Add(LocalizedText.Create(l => l.Pick($"{evasionName[l]} : aucun dégât ({spec.Damage} [{rolled.Dice}] = {rolled.Amount} évités).", $"{evasionName[l]}: no damage ({spec.Damage} [{rolled.Dice}] = {rolled.Amount} avoided).")));
                goto afterDamage;
            }
            bool halved = !failed || evasion;
            // Without a save the hazard always "fails": all the damage.
            int taken = spec.Save?.DamageTaken(rolled.Amount, failed, evasion) ?? rolled.Amount;
            bool resists = Stats().Resistances.Contains(spec.Type);
            // Warding Bond: Resistance to all damage while its caster stands; the caster takes the same damage.
            var bond = resists ? null : WardingBondCaster();
            if (resists || bond is not null)
                taken /= 2;
            var steps = LocalizedText.Create(l => $"{spec.Damage} [{rolled.Dice}] = {rolled.Amount}"
                + (halved ? l.Pick(", moitié", ", half") : "")
                + (resists ? l.Pick($", résistance ({RulesText.Name(spec.Type)[l]})", $", resistance ({RulesText.Name(spec.Type)[l]})") : "")
                + (bond is not null ? l.Pick($", Lien de protection de {bond.Name}", $", {bond.Name}'s Warding Bond") : ""));
            lines.Add(TakeDamage(taken, spec.Type, steps, random!));
            if (bond is not null && taken > 0)
            {
                var shared = bond.TakeDamage(taken, spec.Type, LocalizedText.Create(l => l.Pick($"Lien de protection avec {Sheet.Name}", $"Warding Bond with {Sheet.Name}")), random!);
                lines.Add(LocalizedText.Create(l => $"{bond.Name} — {shared[l]}"));
            }
        }
        afterDamage:
        if (failed && !Sheet.Dead)
        {
            if (spec.Condition is { } immuneTo && AuraImmunityName(immuneTo) is { } aura)
                lines.Add(LocalizedText.Create(l => l.Pick($"{Sheet.Name} jouit de l’Immunité contre l’état {RulesText.Name(immuneTo)[l]} ({aura[l]}).",
                    $"{Sheet.Name} has Immunity to the {RulesText.Name(immuneTo)[l]} condition ({aura[l]}).")));
            else if (spec.Condition is { } condition)
            {
                Sheet =Sheet.WithLastingCondition(condition, spec.EndsWith, ConditionMinutes(spec.EndsWith));
                lines.Add(LocalizedText.Create(l => l.Pick(
                    $"{Sheet.Name} subit l’état {RulesText.Name(condition)[l]} ({UntilText(spec.EndsWith)[l]}).",
                    $"{Sheet.Name} has the {RulesText.Name(condition)[l]} condition ({UntilText(spec.EndsWith)[l]}).")));
            }
            if (spec.Exhaustion)
            {
                int level = Math.Min(ConditionState.MaxExhaustion, Sheet.ExhaustionLevel + 1);
                Sheet = Sheet with
                {
                    ExhaustionLevel = level,
                    SuffocationExhaustion = spec.Suffocation ? Sheet.SuffocationExhaustion + 1 : Sheet.SuffocationExhaustion,
                    DehydrationExhaustion = spec.Dehydration ? Sheet.DehydrationExhaustion + 1 : Sheet.DehydrationExhaustion,
                    Dead = level >= ConditionState.MaxExhaustion,
                };
                lines.Add(LocalizedText.Create(l => RulesText.Exhaustion[l] + l.Pick(" : ", ": ") + $"{level - 1} → {level}"
                    + (Sheet.Dead ? l.Pick($". {Sheet.Name} meurt d’épuisement.", $". {Sheet.Name} dies of exhaustion.")
                        : spec.Suffocation ? l.Pick(" (retiré quand il respire à nouveau : end_condition « Épuisement (asphyxie) »).", " (removed when they can breathe again: end_condition \"Exhaustion (suffocation)\").")
                        : spec.Dehydration ? l.Pick(" (aucun repos ne le retire tant qu’il n’a pas bu son quota d’eau d’une journée : end_condition « Épuisement (déshydratation) »).",
                            " (no rest removes it until they drink a full day’s water: end_condition \"Exhaustion (dehydration)\").")
                        : ".")));
            }
        }
        if (lines.Count == 0)
            lines.Add(LocalizedText.Create(l => l.Pick($"{Sheet.Name} n’est pas affecté.", $"{Sheet.Name} is unaffected.")));
        return Lines(lines);
    }

    /// <summary>The living member whose Warding Bond is on this character, while they stand (above 0 HP); null otherwise.</summary>
    private Srd521PlayerCharacter? WardingBondCaster() =>
        Sheet.ActiveSpells.Contains("warding-bond") && Sheet.ReceivedSpells.TryGetValue("warding-bond", out var by)
            ? PartyMembers.FirstOrDefault(m => m != this && m.Name == by && m.Sheet.CurrentHitPoints > 0)
            : null;

    /// <summary>
    /// How long a condition inflicted outside a fight lasts at most, in game minutes: 1 hour when a Short Rest ends it, 8 hours
    /// when a Long Rest does (the rest ends it sooner); null for a cure.
    /// </summary>
    internal static int? ConditionMinutes(EffectEnd end) => end switch
    {
        EffectEnd.Short => 60,
        EffectEnd.Long => 8 * 60,
        _ => null,
    };

    /// <summary>"1 heure au plus (ou jusqu’au prochain repos court)" / "jusqu’à ce qu’on le guérisse".</summary>
    private static LocalizedText UntilText(EffectEnd end) => end switch
    {
        EffectEnd.Short => new("1 heure au plus, ou jusqu’au prochain repos court", "1 hour at most, or until the next Short Rest"),
        EffectEnd.Long => new("8 heures au plus, ou jusqu’au prochain repos long", "8 hours at most, or until the next Long Rest"),
        _ => new("jusqu’à ce qu’on le guérisse", "until it is cured"),
    };

    /// <summary>
    /// Damage taken outside a fight: Temporary Hit Points first, then Hit Points; at 0 HP, massive damage kills, else the
    /// character falls Unconscious and is stabilized by a conscious companion or rolls their Death Saving Throws.
    /// </summary>
    private LocalizedText TakeDamage(int amount, DamageType type, LocalizedText steps, IRandomSource random)
    {
        int max = Stats().MaxHitPoints;
        int absorbed = Math.Min(Sheet.TemporaryHitPoints, amount);
        int damage = amount - absorbed;
        int before = Sheet.CurrentHitPoints;
        int hitPoints = Math.Max(0, before - damage);
        Sheet = Sheet with { TemporaryHitPoints = Sheet.TemporaryHitPoints - absorbed, CurrentHitPoints = hitPoints };
        var line = LocalizedText.Create(l => l.Pick("Dégâts : ", "Damage: ") + steps[l] + $" → {amount} {RulesText.Name(type)[l]}"
            + (absorbed > 0 ? l.Pick($" ({absorbed} absorbés par les PV temporaires)", $" ({absorbed} absorbed by Temporary Hit Points)") : "")
            + l.Pick($". {Sheet.Name} : PV {hitPoints}/{max}.", $". {Sheet.Name}: HP {hitPoints}/{max}."));
        // A poison's sleep (Essence of Ether, Oil of Taggit, Spider's Sting) or a monster's (Sleep Breath): damage wakes the character up.
        if (damage > 0 && hitPoints > 0 && (Poisons.SleepingFrom(Sheet, catalog) is not null || Sheet.Slumbers))
        {
            Sheet = Poisons.Wake(Sheet);
            return Sentences(line, LocalizedText.Create(l => l.Pick($"{Sheet.Name} se réveille.", $"{Sheet.Name} wakes up.")));
        }
        if (damage == 0 || hitPoints > 0)
            return line;
        // Lycanthropy: a cursed character who drops to 0 Hit Points becomes a lycanthrope under the GM's control instead.
        if (before > 0 && Characters.Curses.LycanthropyOf(Sheet) is { } lycanthrope)
        {
            Sheet = Sheet with { Dead = true, BecameMonster = lycanthrope.Id, CurrentHitPoints = Characters.Curses.LycanthropeHitPoints };
            return Sentences(line, LocalizedText.Create(l => l.Pick($"Au lieu de tomber à 0 point de vie, {Sheet.Name} devient {lycanthrope.Name[l]} sous le contrôle du MJ (lycanthropie).",
                $"Instead of dropping to 0 Hit Points, {Sheet.Name} becomes a {lycanthrope.Name[l]} under the GM’s control (lycanthropy).")));
        }
        // Massive damage: what is left after dropping to 0 equals the HP maximum (or any damage at 0 HP that does).
        if (damage - before >= max || before == 0 && damage >= max)
        {
            Sheet = Sheet with { Dead = true };
            return Sentences(line, LocalizedText.Create(l => l.Pick($"Dégâts massifs : {Sheet.Name} meurt sur le coup.", $"Massive damage: {Sheet.Name} dies instantly.")));
        }
        // Relentless Endurance (Orc): 1 Hit Point instead, once per Long Rest.
        if (Stats().RelentlessEndurance is { } relentless && Stats().RemainingUses(relentless) > 0)
        {
            Sheet = Sheet.WithExpendedUse(relentless.Id) with { CurrentHitPoints = 1 };
            return Sentences(line, LocalizedText.Create(l => l.Pick($"Acharnement : {Sheet.Name} reste à 1 point de vie.", $"Relentless Endurance: {Sheet.Name} stays at 1 Hit Point.")));
        }
        return Sentences(line, DropToZero(random));
    }

    /// <summary>At 0 Hit Points outside a fight: stabilized by a companion, or Death Saving Throws until Stable, revived or dead.</summary>
    private LocalizedText DropToZero(IRandomSource random)
    {
        Sheet = Sheet with { ActiveConditions = Sheet.ActiveConditions.Contains(Condition.Unconscious) ? Sheet.ActiveConditions : [.. Sheet.ActiveConditions, Condition.Unconscious] };
        var fall = LocalizedText.Create(l => l.Pick($"{Sheet.Name} tombe Inconscient à 0 point de vie.", $"{Sheet.Name} falls Unconscious at 0 Hit Points."));
        if (PartyMembers.FirstOrDefault(p => p != this && p.Sheet.CurrentHitPoints > 0) is { } helper)
            return Sentences(fall, Wake(LocalizedText.Create(l => l.Pick($"{helper.Name} le stabilise.", $"{helper.Name} stabilizes them."))));

        int successes = 0, failures = 0;
        var rolls = new List<int>();
        // Periapt of Wound Closure: a roll of 9 or lower becomes a 10 (always Stable).
        int floor = Stats().DeathSaveMinimum?.Minimum ?? 1;
        while (successes < 3 && failures < 3)
        {
            int d20 = Math.Max(floor, random.NextInt(1, 20));
            rolls.Add(d20);
            if (d20 == 20)
            {
                Sheet = Sheet with { CurrentHitPoints = 1, ActiveConditions = Sheet.ActiveConditions.Where(c => c != Condition.Unconscious).ToList() };
                return Sentences(fall, DeathSaves(rolls), LocalizedText.Create(l => l.Pick($"20 naturel : {Sheet.Name} reprend connaissance avec 1 PV.", $"Natural 20: {Sheet.Name} regains consciousness with 1 HP.")));
            }
            if (d20 >= 10)
                successes++;
            else
                failures += d20 == 1 ? 2 : 1;
        }
        if (failures >= 3)
        {
            Sheet = Sheet with { Dead = true };
            return Sentences(fall, DeathSaves(rolls), LocalizedText.Create(l => l.Pick($"{Sheet.Name} meurt.", $"{Sheet.Name} dies.")));
        }
        return Sentences(fall, DeathSaves(rolls), Wake(LocalizedText.Create(l => l.Pick($"{Sheet.Name} est Stabilisé.", $"{Sheet.Name} is Stable."))));

        static LocalizedText DeathSaves(List<int> rolls) => LocalizedText.Create(l =>
            l.Pick("Jets de sauvegarde contre la mort : ", "Death Saving Throws: ") + string.Join(", ", rolls.Select(r => $"[{r}]")) + ".");
    }

    /// <summary>A Stable character regains 1 HP after 1d4 hours: the story resumes when they wake up.</summary>
    private LocalizedText Wake(LocalizedText how)
    {
        Sheet = Sheet with { CurrentHitPoints = 1, ActiveConditions = Sheet.ActiveConditions.Where(c => c != Condition.Unconscious).ToList() };
        return LocalizedText.Create(l => how[l] + l.Pick(
            $" Il reprend connaissance 1d4 heures plus tard avec 1 PV (décide de ce qui s’est passé entre-temps).",
            $" They wake up 1d4 hours later with 1 HP (decide what happened in the meantime)."));
    }

    private static LocalizedText Sentences(params LocalizedText[] parts) =>
        LocalizedText.Create(l => string.Join(" ", parts.Select(p => p[l])));

    /// <summary>A condition to end, or (null) the Exhaustion levels gained from suffocating.</summary>
    private LocalizedText? ValidateEndCondition(GmAction action, out Condition? condition)
    {
        condition = null;
        var text = action.GetString("condition");
        if (text is not null && Curses.Names(text))
            return Curses.Of(Sheet).Count > 0 ? null
                : new($"{Sheet.Name} n’est sous le coup d’aucune malédiction.", $"{Sheet.Name} is under no curse.");
        if (text is not null && (SameName(text, SuffocationLabel.French) || SameName(text, SuffocationLabel.English)))
            return Sheet.SuffocationExhaustion > 0 ? null
                : new($"{Sheet.Name} n’a pas d’Épuisement dû à l’asphyxie.", $"{Sheet.Name} has no Exhaustion from suffocating.");
        if (text is not null && (SameName(text, DehydrationLabel.French) || SameName(text, DehydrationLabel.English)))
            return Sheet.DehydrationExhaustion > 0 ? null
                : new($"{Sheet.Name} n’a pas d’Épuisement dû à la déshydratation.", $"{Sheet.Name} has no Exhaustion from dehydration.");
        if (RulesText.TryParseCondition(text, out var unconscious) && unconscious == Condition.Unconscious)
        {
            condition = unconscious;
            if (Sheet.Slumbers)
                return null;
            return Poisons.SleepingFrom(Sheet, catalog) switch
            {
                null => new($"{Sheet.Name} ne dort pas du sommeil d’un poison ni d’un monstre (un personnage à 0 point de vie se soigne ou se stabilise).",
                    $"{Sheet.Name} is not asleep from a poison nor a monster (a character at 0 Hit Points is healed or stabilized)."),
                { Use.ShakenAwake: false } sleep => LocalizedText.Create(l => l.Pick($"Seuls des dégâts tirent {Sheet.Name} du sommeil de {sleep.Item.Name[l]}.",
                    $"Only damage wakes {Sheet.Name} from the sleep of {sleep.Item.Name[l]}.")),
                _ => null,
            };
        }
        if (!RulesText.TryParseCondition(text, out var parsed) || !HazardConditions.Contains(parsed))
            return Invalid("condition", text);
        condition = parsed;
        if (Sheet.ActiveConditions.Contains(parsed))
            return null;
        // Midnight Tears: any effect that ends the Poisoned condition neutralizes it.
        if (parsed == Condition.Poisoned && Poisons.Delayed(Sheet, catalog).Count > 0)
            return null;
        var active = Sheet.ActiveConditions.Where(HazardConditions.Contains).ToList();
        var name = RulesText.Name(parsed);
        return LocalizedText.Create(l => l.Pick(
            $"{Sheet.Name} n’a pas l’état {name[l]} (états : {(active.Count == 0 ? "aucun" : string.Join(", ", active.Select(c => RulesText.Name(c)[l])))}).",
            $"{Sheet.Name} does not have the {name[l]} condition (conditions: {(active.Count == 0 ? "none" : string.Join(", ", active.Select(c => RulesText.Name(c)[l])))})."));
    }

    private GmActionResult ApplyEndCondition(GmAction action)
    {
        if (action.GetString("condition") is { } named && Curses.Names(named))
        {
            var (lifted, liftedText) = Curses.Lift(Sheet);
            Sheet = lifted;
            return new GmActionApplied(LocalizedText.Create(l => $"{Sheet.Name} — {liftedText![l]}"));
        }
        ValidateEndCondition(action, out var ended);
        if (ended is null && action.GetString("condition") is { } water && (SameName(water, DehydrationLabel.French) || SameName(water, DehydrationLabel.English)))
            return new GmActionApplied(Quench());
        if (ended == Condition.Unconscious)
        {
            bool poisoned = !Sheet.Slumbers || Sheet.ActiveConditions.Contains(Condition.Poisoned);
            Sheet = Poisons.Wake(Sheet);
            return new GmActionApplied(LocalizedText.Create(l => poisoned
                ? l.Pick($"{Sheet.Name} est secoué et se réveille (toujours Empoisonné).", $"{Sheet.Name} is shaken awake (still Poisoned).")
                : l.Pick($"{Sheet.Name} est secoué et se réveille.", $"{Sheet.Name} is shaken awake.")));
        }
        if (ended is not { } condition)
        {
            int before = Sheet.ExhaustionLevel;
            Sheet = Sheet with { ExhaustionLevel = Math.Max(0, before - Sheet.SuffocationExhaustion), SuffocationExhaustion = 0 };
            return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{Sheet.Name} respire à nouveau : ", $"{Sheet.Name} can breathe again: ")
                + RulesText.Exhaustion[l] + $" {before} → {Sheet.ExhaustionLevel}."));
        }
        bool neutralized = condition == Condition.Poisoned && Poisons.Delayed(Sheet, catalog).Count > 0;
        var curedPoisons = condition == Condition.Poisoned ? Poisons.Active(Sheet, catalog).Select(p => p.Item.Name).ToList() : [];
        bool had = Sheet.ActiveConditions.Contains(condition);
        Sheet = Sheet.WithoutCondition(condition);
        if (neutralized)
            Sheet = Poisons.Neutralize(Sheet);
        return new GmActionApplied(LocalizedText.Create(l => (had ? l.Pick($"{Sheet.Name} : fin de l’état {RulesText.Name(condition)[l]}.", $"{Sheet.Name}: the {RulesText.Name(condition)[l]} condition ends.") : $"{Sheet.Name} —")
            + (curedPoisons.Count > 0 ? l.Pick(" Poison dissipé : ", " Poison gone: ") + string.Join(", ", curedPoisons.Select(n => n[l])) + "." : "")
            + (neutralized ? l.Pick(" Les larmes de minuit sont neutralisées.", " The Midnight Tears are neutralized.") : "")));
    }

    /// <summary>An NPC's care (a temple priest, a healer, a sacred spring): dice of Hit Points regained, or all of them.</summary>
    private LocalizedText? ValidateHeal(GmAction action, out DiceExpression? dice, out bool all)
    {
        dice = null;
        var text = action.GetString("hit_points");
        all = text is not null && HealAll.Any(h => SameName(text, h.French) || SameName(text, h.English));
        if (Sheet.Dead)
            return new($"{Sheet.Name} est mort.", $"{Sheet.Name} is dead.");
        if (!all)
        {
            if (ParseDice(text, "hit_points", out dice) is { } error)
                return error;
            if (dice is null)
                return Invalid("hit_points", text);
        }
        if (Sheet.CannotRegainHitPoints)
            return new($"{Sheet.Name} est maudit et ne peut pas récupérer de points de vie tant que la malédiction n’est pas levée (Délivrance des malédictions, ou end_condition « malédiction »).",
                $"{Sheet.Name} is cursed and can’t regain Hit Points until the curse is lifted (Remove Curse, or end_condition \"curse\").");
        return Sheet.CurrentHitPoints >= Stats().MaxHitPoints
            ? new($"{Sheet.Name} a déjà tous ses points de vie.", $"{Sheet.Name} already has all their Hit Points.")
            : null;
    }

    private GmActionResult ApplyHeal(GmAction action)
    {
        ValidateHeal(action, out var dice, out bool all);
        var reason = action.GetText("reason");
        if (!all)
            return new GmRollRequired(LocalizedText.Create(l => l.Pick("Soins : ", "Healing: ") + dice + (reason is null ? "" : $" — {reason}")));
        int healed = ReceiveHealing(Stats().MaxHitPoints);
        return new GmActionApplied(LocalizedText.Create(l => l.Pick("Soins", "Healing") + (reason is null ? "" : $" ({reason})") + HealedText(this, healed)[l]));
    }

    private GmRollResolution RollHeal(GmAction action, IRandomSource random)
    {
        ValidateHeal(action, out var dice, out _);
        var roll = new HealEffect(dice!.ToString()).Roll(random);
        int healed = ReceiveHealing(HealEffect.Amount(roll.Total));
        var values = string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value));
        var reason = action.GetText("reason");
        var detail = LocalizedText.Create(l => l.Pick("Soins", "Healing") + (reason is null ? "" : $" ({reason})") + l.Pick(" : ", ": ") + $"{dice} [{values}] = {roll.Total}" + HealedText(this, healed)[l]);
        return new GmRollResolution(detail, detail, null);
    }
}
