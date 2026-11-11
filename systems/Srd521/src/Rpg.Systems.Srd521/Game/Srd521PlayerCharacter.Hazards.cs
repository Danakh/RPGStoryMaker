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
/// Dangers outside fights (SRD "Hazards" and traps): the GM's hazard action — damage dice of a type, an optional saving throw
/// (half damage or no effect on a success), a condition or a level of Exhaustion on a failure — and end_condition.
/// </summary>
/// <remarks>
/// Simplifications: a character dropped to 0 Hit Points outside a fight is stabilized by a conscious companion, else rolls
/// their Death Saving Throws at once; once Stable, they wake up with 1 HP (1d4 hours later, told to the GM). A hazard
/// without damage (extreme cold or heat) is automatically resisted by a character with Resistance to its damage type.
/// </remarks>
public sealed partial class Srd521PlayerCharacter
{
    /// <summary>Most dice a hazard may roll (a fall: 20d6 at most).</summary>
    internal const int MaxHazardDice = 20;

    /// <summary>The parsed parameters of a hazard action.</summary>
    private sealed record HazardSpec(DiceExpression? Damage, DamageType Type, Ability? Save, int Dc, bool HalfOnSuccess,
        Condition? Condition, bool Exhaustion, RestKind EndsWith, string? Reason);

    private LocalizedText? ValidateHazard(GmAction action, out HazardSpec? spec)
    {
        spec = null;
        if (Sheet.Dead)
            return new($"{Sheet.Name} est mort.", $"{Sheet.Name} is dead.");
        return ParseHazard(action, out spec);
    }

    /// <summary>A hazard written in an adventure (planned roll), checked without a character.</summary>
    internal static LocalizedText? ValidateHazardParameters(GmAction action) => ParseHazard(action, out _);

    private static LocalizedText? ParseHazard(GmAction action, out HazardSpec? spec)
    {
        spec = null;
        DiceExpression? damage = null;
        var damageText = action.GetString("damage");
        if (!IsNone(damageText))
        {
            if (!DiceExpression.TryParse(damageText, out damage) || damage.Terms.OfType<DiceTerm>().Sum(t => t.Count) is var count && (count == 0 || count > MaxHazardDice)
                || damage.Terms.OfType<DiceTerm>().Any(t => t.Keep is not null))
                return LocalizedText.Create(l => l.Pick(
                    $"Valeur invalide pour « damage » : « {damageText} » (des dés comme « 2d10 », {MaxHazardDice} dés au plus, ou « aucun »).",
                    $"Invalid value for \"damage\": \"{damageText}\" (dice such as \"2d10\", {MaxHazardDice} dice at most, or \"none\")."));
        }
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
            if (SaveOutcomes.FirstOrDefault(o => SameName(onSuccess, o.Label.French) || SameName(onSuccess, o.Label.English)).Label is null)
                return Invalid("on_success", onSuccess);
            half = SaveOutcomes.First(o => SameName(onSuccess, o.Label.French) || SameName(onSuccess, o.Label.English)).Half;
        }
        Condition? condition = null;
        bool exhaustion = false;
        var conditionText = action.GetString("condition");
        if (conditionText is not null && (SameName(conditionText, RulesText.Exhaustion.French) || SameName(conditionText, RulesText.Exhaustion.English)))
            exhaustion = true;
        else if (!TryParseAgainst(conditionText, out condition) || condition is { } parsed && !HazardConditions.Contains(parsed))
            return Invalid("condition", conditionText);
        var ends = RestKind.Long;
        if (action.GetString("until") is { } until)
        {
            if (ConditionEnds.FirstOrDefault(e => SameName(until, e.Label.French) || SameName(until, e.Label.English)).Label is not { } label)
                return Invalid("until", until);
            ends = ConditionEnds.First(e => e.Label == label).Kind;
        }
        if (damage is null && condition is null && !exhaustion)
            return new("Un danger inflige des dégâts (« damage »), un état ou de l'Épuisement (« condition ») ; sinon, raconte-le sans action.",
                "A hazard deals damage (\"damage\"), a condition or Exhaustion (\"condition\"); otherwise, narrate it without an action.");
        spec = new(damage, type, save, dc, half, condition, exhaustion, ends, action.GetText("reason"));
        return null;
    }

    private static bool IsNone(string? text) =>
        text is null || string.IsNullOrWhiteSpace(text) || SameName(text, NoCondition.French) || SameName(text, NoCondition.English)
        || RulesText.Normalize(text) is "0" or "aucune" or "rien" or "nothing";

    /// <summary>"Piège : 2d10 contondants, jet de sauvegarde de Dextérité DD 13 (réussite : moitié des dégâts) — reason".</summary>
    private static LocalizedText HazardLabel(HazardSpec spec) => LocalizedText.Create(l =>
    {
        var parts = new List<string>();
        if (spec.Damage is not null)
            parts.Add($"{spec.Damage} {RulesText.Name(spec.Type)[l]}");
        if (spec.Condition is { } condition)
            parts.Add(RulesText.Name(condition)[l]);
        if (spec.Exhaustion)
            parts.Add(l.Pick("1 niveau d’Épuisement", "1 Exhaustion level"));
        var text = l.Pick("Danger : ", "Hazard: ") + string.Join(", ", parts);
        if (spec.Save is { } save)
            text += l.Pick($", jet de sauvegarde {RulesText.OfAbility(save)} DD {spec.Dc}", $", DC {spec.Dc} {RulesText.Name(save)[l]} saving throw")
                + (spec.Damage is null ? "" : spec.HalfOnSuccess ? l.Pick(" (réussite : moitié des dégâts)", " (success: half damage)") : l.Pick(" (réussite : aucun effet)", " (success: no effect)"));
        return text + (spec.Reason is null ? "" : $" — {spec.Reason}");
    });

    /// <summary>A hazard with dice to roll waits for the player; a condition without save is applied at once.</summary>
    private GmActionResult ApplyHazard(GmAction action)
    {
        ValidateHazard(action, out var spec);
        if (spec!.Damage is not null || spec.Save is not null)
            return new GmRollRequired(HazardLabel(spec!));
        var outcome = Suffer(spec, failed: true, null);
        return new GmActionApplied(outcome, outcome);
    }

    /// <summary>Rolls a hazard: the saving throw, then the damage and the condition.</summary>
    private GmRollResolution RollHazard(GmAction action, IRandomSource random)
    {
        ValidateHazard(action, out var spec);
        var label = HazardLabel(spec!);
        bool? success = null;
        LocalizedText? saveText = null;
        if (spec!.Save is { } ability)
        {
            var resistedType = spec.Damage is null && Stats().Resistances.Contains(spec.Type);
            if (resistedType)
            {
                success = true;
                saveText = LocalizedText.Create(l => l.Pick($"Résistance ({RulesText.Name(spec.Type)[l]}) : réussite automatique.", $"Resistance ({RulesText.Name(spec.Type)[l]}): automatic success."));
            }
            else
            {
                var testSpec = D20TestSpec.Save(ability, spec.Dc) with { Against = spec.Condition };
                var setup = Stats().BuildTest(testSpec);
                AddSaveEffects(setup, testSpec, random);
                var result = D20TestResolver.Resolve(setup, random);
                success = result.Success;
                saveText = D20TestText.Describe(result, LocalizedText.Create(l => l.Pick($"Jet de sauvegarde {RulesText.OfAbility(ability)}", $"{RulesText.Name(ability)[l]} saving throw")));
            }
        }
        var outcome = Suffer(spec, success != true, random, halved: success == true);
        var detail = LocalizedText.Create(l => label[l] + "\n" + (saveText is null ? "" : saveText[l] + "\n") + outcome[l]);
        var report = LocalizedText.Create(l => label[l] + (success is null ? "" : success.Value ? l.Pick(" : RÉUSSITE.", ": SUCCESS.") : l.Pick(" : ÉCHEC.", ": FAILURE.")) + " " + outcome[l]);
        return new GmRollResolution(detail, report, success);
    }

    /// <summary>Damage (halved after a successful save, none when the save avoids it all), then the condition on a failure.</summary>
    private LocalizedText Suffer(HazardSpec spec, bool failed, IRandomSource? random, bool halved = false)
    {
        var lines = new List<LocalizedText>();
        if (spec.Damage is not null && (failed || spec.HalfOnSuccess))
        {
            var roll = new DiceRoller(random!).Roll(spec.Damage);
            int amount = Math.Max(0, roll.Total);
            int taken = halved ? amount / 2 : amount;
            bool resists = Stats().Resistances.Contains(spec.Type);
            if (resists)
                taken /= 2;
            var dice = string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value));
            var steps = LocalizedText.Create(l => $"{spec.Damage} [{dice}] = {amount}"
                + (halved ? l.Pick(", moitié", ", half") : "")
                + (resists ? l.Pick($", résistance ({RulesText.Name(spec.Type)[l]})", $", resistance ({RulesText.Name(spec.Type)[l]})") : ""));
            lines.Add(TakeDamage(taken, spec.Type, steps, random!));
        }
        if (failed && !Sheet.Dead)
        {
            if (spec.Condition is { } condition)
            {
                Sheet = Sheet with
                {
                    ActiveConditions = Sheet.ActiveConditions.Contains(condition) ? Sheet.ActiveConditions : [.. Sheet.ActiveConditions, condition],
                    LastingConditions = [.. Sheet.LastingConditions.Where(c => c.Condition != condition), new LastingCondition(condition, spec.EndsWith)],
                };
                lines.Add(LocalizedText.Create(l => l.Pick(
                    $"{Sheet.Name} subit l’état {RulesText.Name(condition)[l]} (au plus tard jusqu’au prochain {spec.EndsWith.Name()[l].ToLower(l.Culture())}).",
                    $"{Sheet.Name} has the {RulesText.Name(condition)[l]} condition (until the next {spec.EndsWith.Name()[l]} at the latest).")));
            }
            if (spec.Exhaustion)
            {
                int level = Math.Min(ConditionState.MaxExhaustion, Sheet.ExhaustionLevel + 1);
                Sheet = Sheet with { ExhaustionLevel = level, Dead = level >= ConditionState.MaxExhaustion };
                lines.Add(LocalizedText.Create(l => RulesText.Exhaustion[l] + l.Pick(" : ", ": ") + $"{level - 1} → {level}"
                    + (Sheet.Dead ? l.Pick($". {Sheet.Name} meurt d’épuisement.", $". {Sheet.Name} dies of exhaustion.") : ".")));
            }
        }
        if (lines.Count == 0)
            lines.Add(LocalizedText.Create(l => l.Pick($"{Sheet.Name} n’est pas affecté.", $"{Sheet.Name} is unaffected.")));
        return LocalizedText.Create(l => string.Join("\n", lines.Select(line => line[l])));
    }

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
        if (damage == 0 || hitPoints > 0)
            return line;
        // Massive damage: what is left after dropping to 0 equals the HP maximum (or any damage at 0 HP that does).
        if (damage - before >= max || before == 0 && damage >= max)
        {
            Sheet = Sheet with { Dead = true };
            return Sentences(line, LocalizedText.Create(l => l.Pick($"Dégâts massifs : {Sheet.Name} meurt sur le coup.", $"Massive damage: {Sheet.Name} dies instantly.")));
        }
        return Sentences(line, DropToZero(random));
    }

    /// <summary>At 0 Hit Points outside a fight: stabilized by a companion, or Death Saving Throws until Stable, revived or dead.</summary>
    private LocalizedText DropToZero(IRandomSource random)
    {
        Sheet = Sheet with { ActiveConditions = Sheet.ActiveConditions.Contains(Condition.Unconscious) ? Sheet.ActiveConditions : [.. Sheet.ActiveConditions, Condition.Unconscious] };
        var fall = LocalizedText.Create(l => l.Pick($"{Sheet.Name} tombe Inconscient à 0 point de vie.", $"{Sheet.Name} falls Unconscious at 0 Hit Points."));
        if (_party.FirstOrDefault(p => p != this && !p.Sheet.Dead && p.Sheet.CurrentHitPoints > 0) is { } helper)
            return Sentences(fall, Wake(LocalizedText.Create(l => l.Pick($"{helper.Name} le stabilise.", $"{helper.Name} stabilizes them."))));

        int successes = 0, failures = 0;
        var rolls = new List<int>();
        while (successes < 3 && failures < 3)
        {
            int d20 = random.NextInt(1, 20);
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

    private LocalizedText? ValidateEndCondition(GmAction action, out Condition condition)
    {
        if (!RulesText.TryParseCondition(action.GetString("condition"), out condition) || !HazardConditions.Contains(condition))
            return Invalid("condition", action.GetString("condition"));
        if (Sheet.ActiveConditions.Contains(condition))
            return null;
        var active = Sheet.ActiveConditions.Where(HazardConditions.Contains).ToList();
        var name = RulesText.Name(condition);
        return LocalizedText.Create(l => l.Pick(
            $"{Sheet.Name} n’a pas l’état {name[l]} (états : {(active.Count == 0 ? "aucun" : string.Join(", ", active.Select(c => RulesText.Name(c)[l])))}).",
            $"{Sheet.Name} does not have the {name[l]} condition (conditions: {(active.Count == 0 ? "none" : string.Join(", ", active.Select(c => RulesText.Name(c)[l])))})."));
    }

    private GmActionResult ApplyEndCondition(GmAction action)
    {
        ValidateEndCondition(action, out var condition);
        Sheet = Sheet with
        {
            ActiveConditions = Sheet.ActiveConditions.Where(c => c != condition).ToList(),
            LastingConditions = Sheet.LastingConditions.Where(c => c.Condition != condition).ToList(),
        };
        return new GmActionApplied(LocalizedText.Create(l => l.Pick($"{Sheet.Name} : fin de l’état {RulesText.Name(condition)[l]}.", $"{Sheet.Name}: the {RulesText.Name(condition)[l]} condition ends.")));
    }
}
