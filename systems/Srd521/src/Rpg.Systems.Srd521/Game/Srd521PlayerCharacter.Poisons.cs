using Rpg.Core.Dice;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The SRD's sample poisons on a party character (<see cref="Poisons"/>): the GM's hazard action naming a poison makes the
/// character save against it and suffer exactly what the poison says — damage, the Poisoned condition for its time, a
/// condition while Poisoned in this way (Paralyzed, Unconscious, Blinded), a halved Speed, repeated saves, damage that can't
/// be healed, or nothing until midnight. Time passing rolls the saves due later (Pale Tincture, Midnight Tears).
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    /// <summary>Most repeated saves rolled at once outside a fight (Burnt Othur Fumes, which ends only after three successes).</summary>
    private const int MaxRepeatedSaves = 100;

    /// <summary>Rounds in one minute: Crawler Mucus's Poisoned condition lasts 1 minute at most.</summary>
    private const int RoundsPerMinute = 10;

    /// <summary>A poison of the catalog named in either language (or by id), or null.</summary>
    internal static GearDefinition? FindPoison(RulesCatalog catalog, string? name) =>
        name is null ? null : Consumables.FindInCatalog(catalog, name) is GearDefinition { Use: PoisonItemUse } poison ? poison : null;

    /// <summary>This member is subjected to <paramref name="poisonId"/>: their saving throw, then what the poison does.</summary>
    private (bool? Success, LocalizedText? SaveText, LocalizedText Outcome) UndergoPoison(string poisonId, IRandomSource random)
    {
        var (item, use) = Poisons.Find(catalog, poisonId)!.Value;
        if (use.Midnight)
            return (null, null, DelayPoison(item));
        var immunity = use.Poisoned ? PoisonedImmunity() : null;
        if (immunity is not null && use.Damage is null)
            return (null, null, LocalizedText.Create(l => l.Pick($"{Sheet.Name} jouit de l’Immunité contre l’état Empoisonné ({immunity[l]}) : aucun effet.",
                $"{Sheet.Name} has Immunity to the Poisoned condition ({immunity[l]}): no effect.")));
        var (result, saveText) = PoisonSave(use, use.Dc, random);
        var lines = new List<LocalizedText>();
        if (result.Success == true)
        {
            if (use.Damage is not null && use.HalfOnSuccess)
                lines.Add(PoisonDamage(item, use, use.Damage, half: true, random));
        }
        else
        {
            if (use.Damage is not null)
                lines.Add(PoisonDamage(item, use, use.Damage, half: false, random));
            if (use.Poisoned && !Sheet.Dead)
            {
                if (immunity is not null)
                    lines.Add(LocalizedText.Create(l => l.Pick($"{Sheet.Name} jouit de l’Immunité contre l’état Empoisonné ({immunity[l]}).",
                        $"{Sheet.Name} has Immunity to the Poisoned condition ({immunity[l]}).")));
                else
                    lines.Add(BecomePoisoned(item, use, (use.Dc - result.Total), random));
            }
            if (use.Repeat is PoisonRepeat.TurnStart && !Sheet.Dead)
                lines.Add(RepeatEachTurn(item, use, random));
        }
        if (lines.Count == 0)
            lines.Add(LocalizedText.Create(l => l.Pick($"{Sheet.Name} n’est pas affecté.", $"{Sheet.Name} is unaffected.")));
        return (result.Success, saveText, Lines(lines));
    }

    /// <summary>What makes this member immune to the Poisoned condition (Nature's Ward, an aura), or null.</summary>
    private LocalizedText? PoisonedImmunity() =>
        Stats().ConditionImmunities.Contains(Condition.Poisoned) ? new LocalizedText("Immunité", "Immunity") : AuraImmunityName(Condition.Poisoned);

    /// <summary>The Constitution saving throw against a poison (Advantage against the Poisoned condition: a dwarf, Antitoxin).</summary>
    private (D20TestResult Result, LocalizedText Text) PoisonSave(PoisonItemUse use, int dc, IRandomSource random)
    {
        var spec = D20TestSpec.Save(Ability.Constitution, dc) with { Against = use.Poisoned || use.Midnight ? Condition.Poisoned : null };
        var setup = Stats().BuildTest(spec);
        AddSaveEffects(setup, spec, random);
        var result = D20TestResolver.Resolve(setup, random);
        var inspired = Inspire(ref result, random);
        var described = D20TestText.Describe(result, LocalizedText.Create(l => l.Pick($"Jet de sauvegarde {RulesText.OfAbility(Ability.Constitution)}",
            $"{RulesText.Name(Ability.Constitution)[l]} saving throw")));
        return (result, inspired is null ? described : LocalizedText.Create(l => described[l] + inspired[l]));
    }

    /// <summary>The poison's damage (halved after a successful save, then by a Resistance); kept as unhealable for Pale Tincture.</summary>
    private LocalizedText PoisonDamage(GearDefinition item, PoisonItemUse use, string dice, bool half, IRandomSource random)
    {
        var roll = new DiceRoller(random).Roll(DiceExpression.Parse(dice));
        int rolled = Math.Max(0, roll.Total);
        int taken = half ? rolled / 2 : rolled;
        bool resists = Stats().Resistances.Contains(DamageType.Poison);
        if (resists)
            taken /= 2;
        var values = string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value));
        var steps = LocalizedText.Create(l => $"{item.Name[l]} {dice} [{values}] = {rolled}" + (half ? l.Pick(", moitié", ", half") : "")
            + (resists ? l.Pick($", résistance ({RulesText.Name(DamageType.Poison)[l]})", $", resistance ({RulesText.Name(DamageType.Poison)[l]})") : ""));
        int before = Sheet.CurrentHitPoints;
        var text = TakeDamage(taken, DamageType.Poison, steps, random);
        // Pale Tincture: the Hit Points it took can't be regained while the character remains Poisoned.
        if (use.Unhealable && !Sheet.Dead)
            Sheet = Sheet with { UnhealablePoisonDamage = Sheet.UnhealablePoisonDamage + Math.Max(0, before - Sheet.CurrentHitPoints) };
        return text;
    }

    /// <summary>
    /// The Poisoned condition for the poison's time (rolled once for Torpor; until the repeated saves end it for Pale
    /// Tincture), with what the poison gives while Poisoned in this way. <paramref name="failedBy"/>: how much the save missed.
    /// </summary>
    private LocalizedText BecomePoisoned(GearDefinition item, PoisonItemUse use, int failedBy, IRandomSource random)
    {
        // Crawler Mucus: 1 minute at most, its save repeated at the end of each turn — rolled at once outside a fight.
        if (use.Repeat is PoisonRepeat.TurnEnd)
            return RepeatUntilFreed(item, use, random);
        int? minutes = use.PoisonedMinutes;
        LocalizedText rolledHours = LocalizedText.Empty;
        if (use.PoisonedHours is { } hours)
        {
            var roll = new DiceRoller(random).Roll(DiceExpression.Parse(hours));
            minutes = Math.Max(1, roll.Total) * 60;
            var values = string.Join(", ", roll.Terms.SelectMany(t => t.Dice).Select(d => d.Value));
            rolledHours = LocalizedText.Invariant($" ({hours} [{values}] = {Math.Max(1, roll.Total)})");
        }
        bool repeatsDaily = use.Repeat is PoisonRepeat.Day;
        var entry = Poisons.EntryOf(item.Id);
        var end = minutes is null ? EffectEnd.Cure : EffectEnd.Timer;
        Sheet = Sheet.WithEffect(new TimedEffect(entry, end, repeatsDaily ? GameTime.MinutesPerDay : minutes, Source: item.Id));
        // One Poisoned condition for every poison: it lasts as long as the longest (or until a cure).
        var poisoned = Sheet.Effect(TimedEffect.Of(Condition.Poisoned));
        bool already = Sheet.ActiveConditions.Contains(Condition.Poisoned);
        var poisonedEnd = end == EffectEnd.Cure || already && poisoned is { Minutes: null } ? EffectEnd.Cure : EffectEnd.Timer;
        int? poisonedMinutes = poisonedEnd == EffectEnd.Cure ? null : Math.Max(minutes!.Value, already ? poisoned?.Minutes ?? 0 : 0);
        Sheet = Sheet.WithLastingCondition(Condition.Poisoned, poisonedEnd, poisonedMinutes, entry);
        var duration = LocalizedText.Create(l => minutes is { } m ? l.Pick(" pendant ", " for ") + GameTime.Duration(m)[l] + rolledHours[l]
            : l.Pick($" (JS répété toutes les 24 heures, fin après {use.RepeatSuccesses} réussites)", $" (save repeated every 24 hours, ends after {use.RepeatSuccesses} successes)"));
        var lines = new List<LocalizedText>
        {
            LocalizedText.Create(l => l.Pick($"{Sheet.Name} subit l’état Empoisonné{duration[l]}.", $"{Sheet.Name} has the Poisoned condition{duration[l]}.")),
        };
        if (use.While is { } also && failedBy >= use.WhileFailedBy)
        {
            var aura = AuraImmunityName(also) ?? (Stats().ConditionImmunities.Contains(also) ? new LocalizedText("Immunité", "Immunity") : null);
            if (aura is not null)
                lines.Add(LocalizedText.Create(l => l.Pick($"{Sheet.Name} jouit de l’Immunité contre l’état {RulesText.Name(also)[l]} ({aura[l]}).",
                    $"{Sheet.Name} has Immunity to the {RulesText.Name(also)[l]} condition ({aura[l]}).")));
            else
            {
                Sheet = Sheet.WithLastingCondition(also, end, minutes, entry);
                lines.Add(LocalizedText.Create(l => l.Pick($"{Sheet.Name} subit aussi l’état {RulesText.Name(also)[l]} tant qu’il reste ainsi Empoisonné",
                        $"{Sheet.Name} also has the {RulesText.Name(also)[l]} condition while Poisoned in this way")
                    + (also != Condition.Unconscious ? "." : use.ShakenAwake
                        ? l.Pick(" : il se réveille s’il subit des dégâts ou si quelqu’un le secoue (end_condition « Inconscient »).", ": they wake up if they take damage or someone shakes them (end_condition \"Unconscious\").")
                        : l.Pick(" : seuls des dégâts le réveillent.", ": only damage wakes them up."))));
            }
        }
        if (use.HalfSpeed)
            lines.Add(LocalizedText.Create(l => l.Pick($"Sa Vitesse est réduite de moitié ({RulesText.Distance(Stats().Speed, l)}) tant qu’il reste ainsi Empoisonné.",
                $"Their Speed is halved ({RulesText.Distance(Stats().Speed, l)}) while Poisoned in this way.")));
        if (use.NoLies)
            lines.Add(new($"Ainsi Empoisonné, {Sheet.Name} est incapable de mentir sciemment (à toi de le jouer).",
                $"While Poisoned in this way, {Sheet.Name} can’t knowingly communicate a lie (yours to play)."));
        if (use.Unhealable)
            lines.Add(new("Les dégâts de ce poison ne peuvent être soignés tant qu’il reste Empoisonné.", "This poison’s damage can’t be healed while they remain Poisoned."));
        return Lines(lines);
    }

    /// <summary>Crawler Mucus outside a fight: the save at the end of each turn, for 1 minute at most — the effect ends at once.</summary>
    private LocalizedText RepeatUntilFreed(GearDefinition item, PoisonItemUse use, IRandomSource random)
    {
        var rolls = new List<string>();
        int rounds = 0;
        bool freed = false;
        while (rounds < RoundsPerMinute && !freed)
        {
            rounds++;
            var (result, _) = PoisonSave(use, use.Dc, random);
            rolls.Add($"{result.Total}{(result.Success == true ? "✓" : "✗")}");
            freed = result.Success == true;
        }
        var also = use.While is { } c ? c : (Condition?)null;
        int seconds = rounds * 6;
        return LocalizedText.Create(l => l.Pick($"{Sheet.Name} subit l’état Empoisonné", $"{Sheet.Name} has the Poisoned condition")
            + (also is { } w ? l.Pick($" et l’état {RulesText.Name(w)[l]}", $" and the {RulesText.Name(w)[l]} condition") : "")
            + l.Pick($" pendant {rounds} round(s) ({seconds} secondes) : JS répétés en fin de tour [{string.Join(" ", rolls)}]", $" for {rounds} round(s) ({seconds} seconds): saves repeated at the end of each turn [{string.Join(" ", rolls)}]")
            + (freed ? l.Pick(", puis l’effet prend fin.", ", then the effect ends.") : l.Pick(", puis la minute s’achève et l’effet prend fin.", ", then the minute is over and the effect ends.")));
    }

    /// <summary>Burnt Othur Fumes outside a fight: the save at the start of each turn, its damage on each failure, until three successes.</summary>
    private LocalizedText RepeatEachTurn(GearDefinition item, PoisonItemUse use, IRandomSource random)
    {
        var lines = new List<LocalizedText>();
        int successes = 0, rounds = 0;
        while (successes < use.RepeatSuccesses && rounds < MaxRepeatedSaves && !Sheet.Dead)
        {
            rounds++;
            var (result, saveText) = PoisonSave(use, use.Dc, random);
            int round = rounds;
            if (result.Success == true)
            {
                successes++;
                lines.Add(LocalizedText.Create(l => l.Pick($"Round {round} : ", $"Round {round}: ") + saveText[l]));
            }
            else
            {
                var hurt = use.RepeatDamage is { } dice ? PoisonDamage(item, use, dice, half: false, random) : LocalizedText.Empty;
                lines.Add(LocalizedText.Create(l => l.Pick($"Round {round} : ", $"Round {round}: ") + saveText[l] + " " + hurt[l]));
            }
        }
        if (!Sheet.Dead)
            lines.Add(LocalizedText.Create(l => l.Pick($"Après {use.RepeatSuccesses} réussites, le poison prend fin.", $"After {use.RepeatSuccesses} successes, the poison ends.")));
        return Lines(lines);
    }

    /// <summary>Midnight Tears: nothing until the stroke of midnight, unless an effect ending the Poisoned condition neutralizes it.</summary>
    private LocalizedText DelayPoison(GearDefinition item)
    {
        long now = _surroundings.Time ?? GameTime.StartMinutes;
        int untilMidnight = GameTime.MinutesPerDay - (int)(now % GameTime.MinutesPerDay);
        Sheet = Sheet.WithEffect(new TimedEffect(Poisons.DelayedEntryOf(item.Id), EffectEnd.Cure, untilMidnight, Source: item.Id));
        return LocalizedText.Create(l => l.Pick(
            $"{Sheet.Name} ne ressent rien pour l’instant : {item.Name[l]} agira aux douze coups de minuit (dans {GameTime.Duration(untilMidnight)[l]}), sauf si un effet qui met fin à l’état Empoisonné le neutralise avant (end_condition « Empoisonné »).",
            $"{Sheet.Name} feels nothing for now: {item.Name[l]} takes effect at the stroke of midnight (in {GameTime.Duration(untilMidnight)[l]}), unless an effect ending the Poisoned condition neutralizes it first (end_condition \"Poisoned\")."));
    }

    /// <summary>A poison whose time came, on the clock: a save every 24 hours (Pale Tincture), or midnight (Midnight Tears).</summary>
    private sealed record PoisonDue(string PoisonId, int Times, bool Delayed);

    /// <summary>The saves that time brought (<see cref="CountDown"/>), rolled once the clock is counted; notes for the player and the GM.</summary>
    private void RollDuePoisons(IReadOnlyList<PoisonDue> due, IRandomSource random)
    {
        foreach (var poison in due)
        {
            if (Poisons.Find(catalog, poison.PoisonId) is not { } found || Sheet.Dead)
                continue;
            var (item, use) = found;
            for (int i = 0; i < poison.Times && !Sheet.Dead; i++)
            {
                var (result, saveText) = PoisonSave(use, use.Dc, random);
                var lines = new List<LocalizedText> { saveText };
                if (poison.Delayed)
                {
                    if (result.Success != true || use.HalfOnSuccess)
                        lines.Add(PoisonDamage(item, use, use.Damage!, half: result.Success == true, random));
                }
                else if (result.Success == true)
                {
                    var entry = Sheet.Effect(Poisons.EntryOf(item.Id));
                    int count = (entry?.Count ?? 0) + 1;
                    if (count >= use.RepeatSuccesses)
                    {
                        EndPoison(item.Id);
                        lines.Add(LocalizedText.Create(l => l.Pick($"{use.RepeatSuccesses} réussites : {Sheet.Name} n’est plus empoisonné par {item.Name[l]}.",
                            $"{use.RepeatSuccesses} successes: {Sheet.Name} is no longer poisoned by {item.Name[l]}.")));
                        _clockNotes.Add(Named(item, lines));
                        break;
                    }
                    if (entry is not null)
                        Sheet = Sheet with { Effects = Sheet.Effects.Select(e => e.Id == entry.Id ? e with { Count = count } : e).ToList() };
                    lines.Add(LocalizedText.Create(l => l.Pick($"{count} réussite(s) sur {use.RepeatSuccesses}.", $"{count} success(es) of {use.RepeatSuccesses}.")));
                }
                else if (use.RepeatDamage is { } dice)
                    lines.Add(PoisonDamage(item, use, dice, half: false, random));
                _clockNotes.Add(Named(item, lines));
            }
        }

        LocalizedText Named(GearDefinition item, List<LocalizedText> lines) =>
            LocalizedText.Create(l => $"{Sheet.Name} — {item.Name[l]}{l.Pick(" : ", ": ")}" + string.Join(" ", lines.Select(t => t[l])));
    }

    /// <summary>One poison ends (its repeated saves succeeded): its conditions, and Poisoned when no other poison keeps it.</summary>
    private void EndPoison(string poisonId)
    {
        var entry = Poisons.EntryOf(poisonId);
        var given = Sheet.Effects.Where(e => e.Condition is not null && e.Source == entry && e.Condition != Condition.Poisoned).Select(e => e.Condition!.Value).ToList();
        Sheet = Sheet.WithoutEffect(entry);
        foreach (var condition in given)
            Sheet = (Sheet with { ActiveConditions = Sheet.ActiveConditions.Where(c => c != condition).ToList() }).WithoutEffect(TimedEffect.Of(condition));
        if (Poisons.Find(catalog, poisonId)?.Use.Unhealable == true)
            Sheet = Sheet with { UnhealablePoisonDamage = 0 };
        if (!Sheet.Effects.Any(e => e.Subject(TimedEffect.PoisonPrefix) is not null))
            Sheet = Sheet.WithoutCondition(Condition.Poisoned);
    }

    /// <summary>"Poisons : Teinture pâle (2 réussites sur 7, prochain JS dans 5 h), Larmes de minuit (à minuit)." for the GM's sheet; null when none.</summary>
    private string? PoisonsText(Language l)
    {
        var parts = Poisons.Active(Sheet, catalog).Select(p => p.Item.Name[l] + (p.Use.Repeat is PoisonRepeat.Day
                ? l.Pick($" ({p.Entry.Count} réussite(s) sur {p.Use.RepeatSuccesses}, prochain JS dans {GameTime.Duration(p.Entry.Minutes ?? 0)[l]})",
                    $" ({p.Entry.Count} success(es) of {p.Use.RepeatSuccesses}, next save in {GameTime.Duration(p.Entry.Minutes ?? 0)[l]})")
                : p.Use.NoLies ? l.Pick(" (ne peut mentir sciemment)", " (can’t knowingly lie)")
                : p.Use.HalfSpeed ? l.Pick(" (Vitesse réduite de moitié)", " (Speed halved)") : ""))
            .Concat(Poisons.Delayed(Sheet, catalog).Select(p => p.Item.Name[l] + l.Pick($" (agit à minuit, dans {GameTime.Duration(p.Entry.Minutes ?? 0)[l]})",
                $" (takes effect at midnight, in {GameTime.Duration(p.Entry.Minutes ?? 0)[l]})")))
            .ToList();
        return parts.Count == 0 ? null : l.Pick("Poisons : ", "Poisons: ") + string.Join(", ", parts) + "."
            + (Sheet.UnhealablePoisonDamage > 0 ? l.Pick($" {Sheet.UnhealablePoisonDamage} PV perdus ne peuvent être soignés tant qu’il reste Empoisonné.",
                $" {Sheet.UnhealablePoisonDamage} HP lost can’t be healed while they remain Poisoned.") : "");
    }
}
