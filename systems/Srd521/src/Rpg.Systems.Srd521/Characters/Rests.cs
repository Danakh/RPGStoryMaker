using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Characters;

public enum RestKind { Short, Long }

/// <summary>Outcome of a rest: the updated sheet and what happened, line by line.</summary>
public sealed record RestResult(CharacterSheet Sheet, IReadOnlyList<LocalizedText> Lines)
{
    public LocalizedText Text => LocalizedText.Create(l => string.Join("\n", Lines.Select(line => line[l])));
}

/// <summary>
/// Short and Long Rests (SRD 5.2.1, Rules Glossary). Interruptions and the 16 hours between Long Rests are left to the GM.
/// </summary>
public static class Rests
{
    public static LocalizedText Name(this RestKind kind) => kind == RestKind.Short
        ? new("Repos court", "Short Rest")
        : new("Repos long", "Long Rest");

    /// <summary>Why the character cannot start this rest, or null.</summary>
    /// <remarks>
    /// Both rests need at least 1 Hit Point. A Long Rest is still allowed at 0 HP: outside a fight the character
    /// is Stable and regains 1 HP after 1d4 hours, which the rest covers (simplification).
    /// </remarks>
    public static LocalizedText? CannotRest(CharacterSheet sheet, RestKind kind) =>
        kind == RestKind.Short && sheet.CurrentHitPoints < 1
            ? new($"{sheet.Name} est à 0 point de vie : il faut au moins 1 point de vie pour un Repos court (un Repos long reste possible).",
                $"{sheet.Name} is at 0 Hit Points: a Short Rest requires at least 1 Hit Point (a Long Rest remains possible).")
            : null;

    /// <summary>The item effects only time ends (a Potion of Water Breathing's 24 hours): a rest does not end them, the clock does.</summary>
    private static List<string> TimedItemEffects(CharacterSheet sheet) =>
        sheet.ItemEffects.Where(e => sheet.Effects.Any(t => t.Id == TimedEffect.OfItem(e) && t.EndsWith == EffectEnd.Timer)).ToList();

    /// <summary>
    /// Short Rest: spends Hit Point Dice one at a time while Hit Points are missing (at most <paramref name="maxHitDice"/>),
    /// each healing the die + Constitution modifier (minimum 1); then limited-use features recharge.
    /// </summary>
    public static RestResult ShortRest(CharacterStats stats, IRandomSource random, int? maxHitDice = null)
    {
        var sheet = stats.Sheet;
        if (CannotRest(sheet, RestKind.Short) is { } error)
            throw new LocalizedException(error);

        var lines = new List<LocalizedText>();
        int con = stats.AbilityModifier(Ability.Constitution);
        int hp = sheet.CurrentHitPoints;
        int spent = 0;
        int available = Math.Min(stats.RemainingHitDice, maxHitDice ?? int.MaxValue);
        if (sheet.CannotRegainHitPoints && hp < stats.MaxHitPoints)
            lines.Add(LocalizedText.Create(l => l.Pick($"{sheet.Name} ne peut pas récupérer de points de vie ({Curses.Name(Curses.MummyRot)[l]}).",
                $"{sheet.Name} can’t regain Hit Points ({Curses.Name(Curses.MummyRot)[l]}).")));
        while (spent < available && hp < stats.MaxHitPoints && !sheet.CannotRegainHitPoints)
        {
            int roll = random.NextInt(1, stats.HitDie);
            // Periapt of Wound Closure: the die restores twice as many Hit Points.
            int factor = stats.DoubleHitDieHealingSource is null ? 1 : 2;
            int healed = Math.Min(Math.Max(1, roll + con) * factor, stats.MaxHitPoints - hp);
            hp += healed;
            spent++;
            int current = hp;
            lines.Add(LocalizedText.Create(l => l.Pick("Dé de vie : ", "Hit Point Die: ")
                + $"1d{stats.HitDie} [{roll}]{(con != 0 ? " " + RulesText.Signed(con) : "")}"
                + (factor == 2 ? $" × 2 ({stats.DoubleHitDieHealingSource![l]})" : "")
                + l.Pick($" → +{healed} PV ({current}/{stats.MaxHitPoints}).", $" → +{healed} HP ({current}/{stats.MaxHitPoints}).")));
        }

        sheet = sheet with { CurrentHitPoints = hp, ExpendedHitDice = sheet.ExpendedHitDice + spent };
        int left = stats.RemainingHitDice - spent;
        lines.Add(spent == 0
            ? LocalizedText.Create(l => l.Pick(
                $"Aucun dé de vie dépensé ({left}/{stats.MaxHitDice} restants, PV {hp}/{stats.MaxHitPoints}).",
                $"No Hit Point Die spent ({left}/{stats.MaxHitDice} left, HP {hp}/{stats.MaxHitPoints})."))
            : LocalizedText.Create(l => l.Pick(
                $"Dés de vie restants : {left}/{stats.MaxHitDice}.",
                $"Hit Point Dice left: {left}/{stats.MaxHitDice}.")));

        foreach (var feature in stats.LimitedUses)
        {
            int expended = sheet.ExpendedUses.GetValueOrDefault(feature.Id);
            int regained = Math.Min(expended, feature.ShortRestRecovery);
            if (regained == 0)
                continue;
            sheet = sheet.WithExpendedUse(feature.Id, -regained);
            lines.Add(Recharged(feature, feature.Maximum - expended + regained));
        }

        // Tireless: the Exhaustion level decreases by 1.
        if (stats.TirelessSource is { } tirelessName && sheet.ExhaustionLevel > sheet.DehydrationExhaustion)
        {
            int before = sheet.ExhaustionLevel;
            sheet = sheet with { ExhaustionLevel = Math.Max(sheet.DehydrationExhaustion, before - 1), SuffocationExhaustion = Math.Min(sheet.SuffocationExhaustion, before - 1) };
            lines.Add(LocalizedText.Create(l => tirelessName[l] + l.Pick(" : ", ": ") + RulesText.Exhaustion[l] + $" {before} → {before - 1}."));
        }
        // Arcane Recovery: once per Long Rest, expended spell slots with a combined level up to half the level (rounded up).
        if (stats.ArcaneRecovery is { } recovery && sheet.ExpendedUses.GetValueOrDefault(recovery.Id) < recovery.Maximum)
        {
            int budget = (stats.ClassLevel("wizard") + 1) / 2;
            int recovered = 0;
            for (int level = Math.Min(budget, stats.SpellSlots.Count); level >= 1 && budget > 0; level--)
            {
                var slots = stats.SpellSlots[level - 1];
                while (budget >= level && sheet.ExpendedUses.GetValueOrDefault(slots.Id) > 0)
                {
                    sheet = sheet.WithExpendedUse(slots.Id, -1);
                    budget -= level;
                    recovered++;
                }
            }
            if (recovered > 0)
            {
                sheet = sheet.WithExpendedUse(recovery.Id);
                int count = recovered;
                lines.Add(LocalizedText.Create(l => l.Pick($"{recovery.Name[l]} : {count} emplacement(s) de sort récupéré(s).",
                    $"{recovery.Name[l]}: {count} spell slot(s) recovered.")));
            }
        }
        sheet = NaturalRecovery(stats, sheet, lines);
        // Sorcerous Restoration: once per Long Rest, up to half the level in Sorcery Points.
        if (stats.SorcerousRestoration is { } restoration && stats.SorceryPoints is { } points
            && sheet.ExpendedUses.GetValueOrDefault(restoration.Id) == 0 && sheet.ExpendedUses.GetValueOrDefault(points.Id) > 0)
        {
            int regained = Math.Min(sheet.ExpendedUses[points.Id], stats.ClassLevel("sorcerer") / 2);
            if (regained > 0)
            {
                sheet = sheet.WithExpendedUse(points.Id, -regained).WithExpendedUse(restoration.Id);
                lines.Add(LocalizedText.Create(l => l.Pick($"{restoration.Name[l]} : {regained} point(s) de Sorcellerie récupéré(s).", $"{restoration.Name[l]}: {regained} Sorcery Point(s) regained.")));
            }
        }
        if (stats.MemorizeSpellSource is { } memorize)
        {
            sheet = sheet with { MemorizeSpellReady = true };
            lines.Add(LocalizedText.Create(l => l.Pick($"{memorize[l]} : un sort préparé peut être remplacé par un autre sort du grimoire (choix à faire).",
                $"{memorize[l]}: a prepared spell can be replaced by another spell of the spellbook (choice to make).")));
        }
        sheet = EndLastingConditions(sheet, RestKind.Short, lines);
        // An hour goes by: Antitoxin and a coated weapon's poison wear off.
        return new RestResult((Magic.Spellcasting.EndShortEffects(sheet) with { ItemEffects = TimedItemEffects(sheet) }).WithoutStaleEffects(), lines);
    }

    /// <summary>
    /// Circle of the Land Natural Recovery: once per Long Rest, expended spell slots with a combined level up to half the Druid
    /// level (rounded up), none of level 6+ — the highest first (the game's choice).
    /// </summary>
    private static CharacterSheet NaturalRecovery(CharacterStats stats, CharacterSheet sheet, List<LocalizedText> lines)
    {
        if (stats.NaturalRecoverySlots is not { } recovery || sheet.ExpendedUses.GetValueOrDefault(recovery.Id) >= recovery.Maximum)
            return sheet;
        int budget = (stats.ClassLevel("druid") + 1) / 2;
        int recovered = 0;
        for (int level = Math.Min(Math.Min(budget, 5), stats.SpellSlots.Count); level >= 1 && budget > 0; level--)
        {
            var slots = stats.SpellSlots[level - 1];
            while (budget >= level && sheet.ExpendedUses.GetValueOrDefault(slots.Id) > 0)
            {
                sheet = sheet.WithExpendedUse(slots.Id, -1);
                budget -= level;
                recovered++;
            }
        }
        if (recovered == 0)
            return sheet;
        lines.Add(LocalizedText.Create(l => l.Pick($"{recovery.Name[l]} : {recovered} emplacement(s) de sort récupéré(s).", $"{recovery.Name[l]}: {recovered} spell slot(s) recovered.")));
        return sheet.WithExpendedUse(recovery.Id);
    }

    /// <summary>
    /// Long Rest: all Hit Points and Hit Point Dice regained, Temporary Hit Points lost (they last until a Long Rest at most),
    /// Exhaustion reduced by 1, limited-use features fully recharged. A character at 0 HP wakes up.
    /// </summary>
    public static RestResult LongRest(CharacterStats stats)
    {
        var sheet = stats.Sheet;
        var lines = new List<LocalizedText>();

        // A mummy's curse keeps the character from regaining Hit Points: one at 0 stays down.
        bool cursed = sheet.CannotRegainHitPoints;
        if (sheet.CurrentHitPoints == 0 && !cursed)
            lines.Add(new($"{sheet.Name} reprend connaissance (Stabilisé, 1 PV après 1d4 heures).",
                $"{sheet.Name} regains consciousness (Stable, 1 HP after 1d4 hours)."));
        var conditions = sheet.ActiveConditions;
        if (sheet.CurrentHitPoints == 0 && !cursed)
            conditions = conditions.Where(c => c is not (Condition.Unconscious or Condition.Prone)).ToList();

        // Aid ends with the Long Rest (8 hours): its Hit Points go; a reduced maximum returns to normal — not under a mummy's
        // curse.
        int reduction = cursed ? sheet.HitPointMaximumReduction : 0;
        int max = stats.MaxHitPoints - stats.AidHitPoints + sheet.HitPointMaximumReduction - reduction;
        int current = cursed ? Math.Min(sheet.CurrentHitPoints, max) : max;
        int healed = current - sheet.CurrentHitPoints;
        lines.Add(LocalizedText.Create(l => l.Pick(
            $"Points de vie : {current}/{max}" + (healed > 0 ? $" (+{healed})." : "."),
            $"Hit Points: {current}/{max}" + (healed > 0 ? $" (+{healed})." : "."))));
        if (cursed)
            lines.Add(LocalizedText.Create(l => l.Pick($"{sheet.Name} ne récupère aucun point de vie et son maximum ne revient pas à la normale ({Curses.Name(Curses.MummyRot)[l]}).",
                $"{sheet.Name} regains no Hit Points and their maximum doesn’t return to normal ({Curses.Name(Curses.MummyRot)[l]}).")));
        lines.Add(LocalizedText.Create(l => l.Pick(
            $"Dés de vie : {stats.MaxHitDice}/{stats.MaxHitDice}.",
            $"Hit Point Dice: {stats.MaxHitDice}/{stats.MaxHitDice}.")));

        // Dehydration: its Exhaustion levels stay until the character drinks a full day's water.
        int exhaustion = Math.Max(Math.Min(sheet.DehydrationExhaustion, sheet.ExhaustionLevel), sheet.ExhaustionLevel - 1);
        if (exhaustion != sheet.ExhaustionLevel)
            lines.Add(LocalizedText.Create(l => RulesText.Exhaustion[l] + l.Pick(" : ", ": ") + $"{sheet.ExhaustionLevel} → {exhaustion}."));

        var expendedUses = new Dictionary<string, int>(sheet.ExpendedUses);
        foreach (var feature in stats.LimitedUses)
            if (expendedUses.Remove(feature.Id, out int expended) && expended > 0)
                lines.Add(Recharged(feature, feature.Maximum));

        sheet = sheet with
        {
            CurrentHitPoints = current,
            TemporaryHitPoints = 0,
            HitPointMaximumReduction = reduction,
            ExpendedHitDice = 0,
            OverchannelUses = 0,
            ExpendedUses = expendedUses,
            ActiveConditions = conditions,
            ExhaustionLevel = exhaustion,
            SuffocationExhaustion = Math.Min(sheet.SuffocationExhaustion, exhaustion),
            ActiveSpells = [],
            ReceivedSpells = new Dictionary<string, string>(),
            ConcentrationElsewhere = null,
            ItemEffects = TimedItemEffects(sheet),
            ActiveSpellSlots = new Dictionary<string, int>(),
            MemorizeSpellReady = false,
            D20Penalty = Math.Max(0, sheet.D20Penalty - 1),
        };
        // Wish's stress (Magic.Wish): ends with the next Long Rest (the weakness itself runs its own course on the clock).
        sheet = sheet.WithoutEffect(Magic.Wish.StressEffect);
        // Resourceful: Heroic Inspiration whenever the Long Rest is finished.
        if (stats.ResourcefulSource is { } resourceful && !sheet.HeroicInspiration)
        {
            sheet = sheet with { HeroicInspiration = true };
            lines.Add(LocalizedText.Create(l => l.Pick($"{resourceful[l]} : Inspiration héroïque.", $"{resourceful[l]}: Heroic Inspiration.")));
        }
        sheet = EndLastingConditions(sheet, RestKind.Long, lines);
        return new RestResult(sheet.WithoutStaleEffects(), lines);
    }

    /// <summary>
    /// Ends the conditions inflicted outside fights that this rest ends (a Long Rest those of both rests; a cure is needed for
    /// the others), and forgets those already ended otherwise (Lesser Restoration…).
    /// </summary>
    private static CharacterSheet EndLastingConditions(CharacterSheet sheet, RestKind kind, List<LocalizedText> lines)
    {
        sheet = sheet.WithoutStaleEffects();
        // A night's sleep ends at dawn at the latest.
        var ended = sheet.Effects.Where(e => e.Condition is not null
            && (e.EndsWith == EffectEnd.Short || kind == RestKind.Long && e.EndsWith is EffectEnd.Long or EffectEnd.Dawn)).ToList();
        if (ended.Count == 0)
            return sheet;
        var conditions = ended.Select(e => e.Condition!.Value).Distinct().ToList();
        if (conditions.Count > 0)
            lines.Add(LocalizedText.Create(l => l.Pick("Fin de l’état : ", "Condition ended: ")
                + string.Join(", ", conditions.Select(c => Text.RulesText.Name(c)[l])) + "."));
        return (sheet with
        {
            ActiveConditions = sheet.ActiveConditions.Where(c => !conditions.Contains(c)).ToList(),
            Effects = sheet.Effects.Except(ended).ToList(),
        }).WithoutUnheldConditions();
    }

    private static LocalizedText Recharged(LimitedUse feature, int remaining) => LocalizedText.Create(l =>
        l.Pick($"{feature.Name[l]} : {remaining}/{feature.Maximum} utilisation(s).", $"{feature.Name[l]}: {remaining}/{feature.Maximum} use(s)."));
}
