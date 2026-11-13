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
        {
            var ended = member.CountDown(minutes, uncertain);
            lines.AddRange(member.TakeLightNotes());
            if (ended.Count > 0)
                lines.Add(LocalizedText.Create(l => (members.Count > 1 ? $"{member.Name} — " : "")
                    + l.Pick("Fin de : ", "Ended: ") + string.Join(", ", ended.Select(n => n[l])) + "."));
        }
        return lines.Count == 0 ? LocalizedText.Empty : Lines(lines);
    }

    /// <summary>
    /// Counts <paramref name="minutes"/> down on this character's clock (<see cref="CharacterSheet.Effects"/>) — half of them,
    /// when <paramref name="uncertain"/>, for the effects started since time last passed —; ends those that ran out and
    /// returns their names.
    /// </summary>
    private List<LocalizedText> CountDown(int minutes, bool uncertain)
    {
        var (sheet, burnt) = LightSources.Burn(Sheet.WithoutStaleEffects(), catalog, minutes, uncertain);
        _lightNotes.AddRange(burnt);
        bool hadAid = sheet.ActiveSpells.Contains("aid");
        var ended = new List<LocalizedText>();
        var left = new List<TimedEffect>();
        foreach (var effect in sheet.Effects)
        {
            // Light sources burn only while lit: counted above.
            if (effect.Subject(TimedEffect.LightPrefix) is not null)
            {
                left.Add(effect);
                continue;
            }
            int passed = uncertain && effect.Started ? minutes / 2 : minutes;
            if (effect.Minutes is not { } remaining)
                left.Add(effect with { Started = false });
            else if (remaining > passed)
                left.Add(effect with { Minutes = remaining - passed, Started = false });
            else
            {
                ended.Add(EffectName(effect));
                sheet = EndOf(sheet, effect);
            }
        }
        Sheet = sheet with { Effects = left };
        // Aid's Hit Points go with it.
        if (hadAid && !Sheet.ActiveSpells.Contains("aid"))
            Sheet = Sheet with { CurrentHitPoints = Math.Min(Sheet.CurrentHitPoints, Stats().MaxHitPoints) };
        return ended;
    }

    /// <summary>The sheet once what <paramref name="effect"/> is about is over (the spell ends, the condition goes, the torch is burnt).</summary>
    private CharacterSheet EndOf(CharacterSheet sheet, TimedEffect effect)
    {
        if (effect.Subject(TimedEffect.SpellPrefix) is { } spell)
            return sheet with
            {
                ActiveSpells = sheet.ActiveSpells.Where(id => id != spell).ToList(),
                ActiveSpellSlots = sheet.ActiveSpellSlots.Where(s => s.Key != spell).ToDictionary(),
            };
        if (effect.Subject(TimedEffect.ItemPrefix) is { } item)
            return sheet with { ItemEffects = sheet.ItemEffects.Where(e => e != item).ToList() };
        if (effect.Condition is { } condition)
            return sheet with { ActiveConditions = sheet.ActiveConditions.Where(c => c != condition).ToList() };
        return sheet;
    }

    /// <summary>What happened to the light sources since last asked (a torch burnt out, a lamp refilled), for the player and the GM.</summary>
    private readonly List<LocalizedText> _lightNotes = [];

    private IReadOnlyList<LocalizedText> TakeLightNotes()
    {
        var notes = _lightNotes.ToList();
        _lightNotes.Clear();
        return notes;
    }

    /// <summary>Starts the sources just lit burning, refills an empty lamp from the pack or puts it out; the notes are added to <paramref name="note"/>.</summary>
    private LocalizedText TendLights(LocalizedText note)
    {
        var (sheet, notes) = LightSources.Tend(Sheet, catalog);
        Sheet = sheet;
        return notes.Count == 0 ? note : LocalizedText.Create(l => string.Join(" ", new[] { note[l] }.Concat(notes.Select(n => n[l])).Where(t => t.Length > 0)));
    }

    private LocalizedText EffectName(TimedEffect effect) =>
        effect.Subject(TimedEffect.SpellPrefix) is { } spell ? catalog.Spells.TryGetValue(spell, out var definition) ? definition.Name : LocalizedText.Invariant(spell)
        : effect.Subject(TimedEffect.ItemPrefix) is { } item ? ItemEffectName(item)
        : effect.Condition is { } condition ? RulesText.Name(condition)
        : effect.Subject(TimedEffect.LightPrefix) is { } light && catalog.Items.TryGetValue(light, out var source) ? source.Name
        : LocalizedText.Invariant(effect.Id);

    /// <summary>
    /// "Effets en cours : Armure du mage (7 h), Antidote (45 min)." for the GM's sheet: the timed effects and what is left of
    /// them; null when none.
    /// </summary>
    private string? TimedEffectsText(Language l)
    {
        var lit = LightSources.Lit(Sheet, catalog).Select(i => TimedEffect.OfLight(i.Id)).ToHashSet();
        var effects = Sheet.WithoutStaleEffects().Effects.Where(e => e.Minutes is not null && (e.Subject(TimedEffect.LightPrefix) is null || e.Minutes > 0 && lit.Contains(e.Id)))
            .Select(e => (e.Subject(TimedEffect.ItemPrefix) is { } item ? ShortItemEffectName(item) : EffectName(e))[l] + $" ({GameTime.Duration(e.Minutes!.Value)[l]})")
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

    /// <summary>What the way holds, from the tables of the lands crossed (<see cref="TravelEncounters"/>), fitted to the party.</summary>
    public IReadOnlyList<TravelEvent> TravelEvents(Journey journey, IRandomSource random)
    {
        var members = PartyMembers.ToList();
        return TravelEncounters.Draw(journey, new TravelParty([.. members.Select(m => m.Sheet.Level)], members.Max(m => m.Stats().PassivePerception),
            (dc, mode, dice) => GroupStealth(members, dc, mode, dice)), random);
    }

    /// <summary>
    /// The party's group Dexterity (Stealth) check against <paramref name="dc"/> (SRD "Group Ability Checks": success when at
    /// least half the members succeed); each member's roll, named when the party has several.
    /// </summary>
    private static (bool Success, LocalizedText Rolls) GroupStealth(List<Srd521PlayerCharacter> members, int dc, RollMode mode, IRandomSource random)
    {
        var lines = new List<LocalizedText>();
        int succeeded = 0;
        foreach (var member in members)
        {
            var result = D20TestResolver.Resolve(member.Stats().BuildTest(D20TestSpec.Check(Skill.Stealth, dc) with { Situational = mode }), random);
            if (result.Success == true)
                succeeded++;
            var described = D20TestText.Describe(result, RulesText.Name(Skill.Stealth));
            lines.Add(members.Count > 1 ? LocalizedText.Create(l => $"{member.Name} — {described[l]}") : described);
        }
        return (succeeded * 2 >= members.Count, LocalizedText.Create(l => string.Join(l.Pick(" ; ", "; "), lines.Select(t => t[l]))));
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
