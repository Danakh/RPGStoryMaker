using Rpg.Core.Dice;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Conditions;
using Rpg.Systems.Srd521.Text;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// Game time for an SRD character and their party: timed effects counted down (spells by their duration, consumables'
/// effects, conditions inflicted outside fights), and journeys (a Long Rest each night on the way, the fatigue of a forced
/// march: "Extended Travel").
/// </summary>
public sealed partial class Srd521PlayerCharacter
{
    /// <summary>Hours on the road per day past which each hour asks a Constitution saving throw ("Extended Travel").</summary>
    public const int TravelHoursBeforeFatigue = 8;

    public LocalizedText TimePasses(int minutes, bool uncertain = false)
    {
        if (minutes <= 0)
            return LocalizedText.Empty;
        var members = PartyMembers.ToList();
        var lines = new List<LocalizedText>();
        foreach (var member in members)
            if (member.CountDown(minutes, uncertain) is { Count: > 0 } ended)
            {
                var names = ended;
                lines.Add(LocalizedText.Create(l => (members.Count > 1 ? $"{member.Name} — " : "")
                    + l.Pick("Fin de : ", "Ended: ") + string.Join(", ", names.Select(n => n[l])) + "."));
            }
        return lines.Count == 0 ? LocalizedText.Empty : Lines(lines);
    }

    /// <summary>Key of a lasting condition in <see cref="CharacterSheet.StartedEffects"/>.</summary>
    internal static string ConditionKey(Condition condition) => "condition:" + condition;

    /// <summary>
    /// Counts <paramref name="minutes"/> down on this character's timed effects — half of them, when <paramref name="uncertain"/>,
    /// for the effects started since time last passed —; returns those that ran out.
    /// </summary>
    private List<LocalizedText> CountDown(int minutes, bool uncertain)
    {
        var started = Sheet.StartedEffects;
        int For(string key) => uncertain && started.Contains(key) ? minutes / 2 : minutes;
        var ended = new List<LocalizedText>();
        var timers = new Dictionary<string, int>();
        var spells = Sheet.ActiveSpells.ToList();
        var slots = new Dictionary<string, int>(Sheet.ActiveSpellSlots);
        var items = Sheet.ItemEffects.ToList();
        foreach (var (key, left) in Sheet.EffectMinutes)
        {
            bool item = key.StartsWith("item:", StringComparison.Ordinal);
            var id = item ? key["item:".Length..] : key;
            // An effect ended otherwise (a rest, a fight) is forgotten.
            if (item ? !items.Contains(id) : !spells.Contains(id))
                continue;
            if (left > For(key))
            {
                timers[key] = left - For(key);
                continue;
            }
            if (item)
            {
                items.Remove(id);
                ended.Add(ItemEffectName(id));
            }
            else
            {
                spells.Remove(id);
                slots.Remove(id);
                ended.Add(catalog.Spells.TryGetValue(id, out var spell) ? spell.Name : LocalizedText.Invariant(id));
            }
        }

        var conditions = Sheet.ActiveConditions.ToList();
        var lasting = new List<LastingCondition>();
        foreach (var condition in Sheet.LastingConditions.Where(c => Sheet.ActiveConditions.Contains(c.Condition)))
        {
            if (condition.Minutes is not { } left)
                lasting.Add(condition);
            else if (left > For(ConditionKey(condition.Condition)))
                lasting.Add(condition with { Minutes = left - For(ConditionKey(condition.Condition)) });
            else
            {
                conditions.Remove(condition.Condition);
                ended.Add(RulesText.Name(condition.Condition));
            }
        }

        bool hadAid = Sheet.ActiveSpells.Contains("aid");
        Sheet = Sheet with
        {
            ActiveSpells = spells,
            ActiveSpellSlots = slots,
            ItemEffects = items,
            EffectMinutes = timers,
            ActiveConditions = conditions,
            LastingConditions = lasting,
            StartedEffects = [],
        };
        // Aid's Hit Points go with it.
        if (hadAid && !spells.Contains("aid"))
            Sheet = Sheet with { CurrentHitPoints = Math.Min(Sheet.CurrentHitPoints, Stats().MaxHitPoints) };
        return ended;
    }

    /// <summary>
    /// "Effets en cours : Armure du mage (7 h), Antidote (45 min)." for the GM's sheet: the timed effects and what is left of
    /// them; null when none.
    /// </summary>
    private string? TimedEffectsText(Language l)
    {
        var effects = Sheet.EffectMinutes
            .Select(e => (Key: e.Key, Minutes: e.Value, Item: e.Key.StartsWith("item:", StringComparison.Ordinal)))
            .Where(e => e.Item ? Sheet.ItemEffects.Contains(e.Key[5..]) : Sheet.ActiveSpells.Contains(e.Key))
            .Select(e => (e.Item ? ShortItemEffectName(e.Key[5..]) : catalog.Spells.TryGetValue(e.Key, out var spell) ? spell.Name : LocalizedText.Invariant(e.Key))[l]
                + $" ({GameTime.Duration(e.Minutes)[l]})")
            .Concat(Sheet.LastingConditions.Where(c => c.Minutes is not null && Sheet.ActiveConditions.Contains(c.Condition))
                .Select(c => RulesText.Name(c.Condition)[l] + $" ({GameTime.Duration(c.Minutes!.Value)[l]})"))
            .ToList();
        return effects.Count == 0 ? null : l.Pick("Effets en cours (temps restant) : ", "Ongoing effects (time left): ") + string.Join(", ", effects) + ".";
    }

    private static LocalizedText ShortItemEffectName(string effect) => effect switch
    {
        Consumables.AntitoxinEffect => new("Antidote", "Antitoxin"),
        Consumables.WeaponPoisonEffect => new("Arme enduite de poison", "Weapon coated with poison"),
        _ => LocalizedText.Invariant(effect),
    };

    /// <summary>
    /// A journey: each day past <see cref="TravelHoursBeforeFatigue"/> hours on the road, every living member of the party makes
    /// a Constitution saving throw per extra hour (DC 10 + 1 per hour past 8) or gains 1 Exhaustion level; each night on the way
    /// is a Long Rest for the party.
    /// </summary>
    public LocalizedText Travel(Journey journey, IRandomSource random)
    {
        var lines = new List<LocalizedText>();
        for (int day = 0; day < journey.Days.Count && !Sheet.Dead; day++)
        {
            int extra = journey.Days[day] / 60 - TravelHoursBeforeFatigue;
            for (int hour = 1; hour <= extra; hour++)
            {
                int dc = 10 + hour;
                var members = PartyMembers.ToList();
                foreach (var member in members)
                {
                    var line = member.TravelFatigue(dc, random);
                    lines.Add(LocalizedText.Create(l => (members.Count > 1 ? $"{member.Name} — " : "")
                        + l.Pick($"Voyage prolongé, heure {TravelHoursBeforeFatigue + hour} : ", $"Extended travel, hour {TravelHoursBeforeFatigue + hour}: ") + line[l]));
                }
                if (Sheet.Dead)
                    break;
            }
            if (day < journey.Days.Count - 1 && !Sheet.Dead)
            {
                var result = Rests.LongRest(Stats());
                Sheet = result.Sheet;
                int night = day + 1;
                var rest = Join(RestText(RestKind.Long, result), CompanionsRest(RestKind.Long, null));
                lines.Add(LocalizedText.Create(l => l.Pick($"Nuit {night} en chemin : ", $"Night {night} on the way: ") + rest[l]));
            }
        }
        return lines.Count == 0 ? LocalizedText.Empty : Lines(lines);
    }

    /// <summary>One hour of extended travel for this member: the Constitution saving throw, and 1 Exhaustion level on a failure.</summary>
    private LocalizedText TravelFatigue(int dc, IRandomSource random)
    {
        var spec = D20TestSpec.Save(Ability.Constitution, dc);
        var setup = Stats().BuildTest(spec);
        AddSaveEffects(setup, spec, random);
        var result = D20TestResolver.Resolve(setup, random);
        var inspired = Inspire(ref result, random);
        var described = D20TestText.Describe(result, LocalizedText.Create(l => l.Pick($"Jet de sauvegarde {RulesText.OfAbility(Ability.Constitution)}",
            $"{RulesText.Name(Ability.Constitution)[l]} saving throw")));
        if (inspired is not null)
        {
            var save = described;
            described = LocalizedText.Create(l => save[l] + inspired[l]);
        }
        if (result.Success == true)
            return described;
        int level = Math.Min(ConditionState.MaxExhaustion, Sheet.ExhaustionLevel + 1);
        Sheet = Sheet with { ExhaustionLevel = level, Dead = level >= ConditionState.MaxExhaustion };
        bool dead = Sheet.Dead;
        return Join(described, LocalizedText.Create(l => RulesText.Exhaustion[l] + l.Pick(" : ", ": ") + $"{level - 1} → {level}"
            + (dead ? l.Pick($". {Sheet.Name} meurt d’épuisement.", $". {Sheet.Name} dies of exhaustion.") : ".")));
    }
}
