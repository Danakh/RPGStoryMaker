using Rpg.Core.Dice;
using Rpg.Game.Rules;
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
        return effect.Subject(TimedEffect.AbilityPrefix) switch
        {
            "wild-shape" => sheet with { WildShapeForm = null },
            "rage" => sheet with { Raging = false },
            _ => sheet,
        };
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
        : effect.Subject(TimedEffect.AbilityPrefix) is "wild-shape" ? new("Forme sauvage", "Wild Shape")
        : effect.Subject(TimedEffect.AbilityPrefix) is "rage" ? new("Rage", "Rage")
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
        int days = Math.Max(journey.Days.Count, journey.Nights + 1);
        for (int day = 0; day < days && !Sheet.Dead; day++)
        {
            int extra = (day < journey.Days.Count ? journey.Days[day] : 0) / 60 - TravelHoursBeforeFatigue;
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
            if (day < journey.Nights && !Sheet.Dead)
            {
                int night = day + 1;
                var members = PartyMembers.ToList();
                var meal = Supper(journey, night, members, random);
                var exhausted = members.ToDictionary(m => m, m => m.Sheet.ExhaustionLevel);
                var result = Rests.LongRest(Stats());
                Sheet = result.Sheet;
                var rest = Join(RestText(RestKind.Long, result), CompanionsRest(RestKind.Long, null));
                lines.Add(LocalizedText.Create(l => l.Pick($"Nuit {night} en chemin : ", $"Night {night} on the way: ") + (meal[l].Length > 0 ? meal[l] + " " : "") + rest[l]));
                foreach (var starving in Starve(members, exhausted))
                    lines.Add(starving);
            }
        }
        return lines.Count == 0 ? LocalizedText.Empty : Lines(lines);
    }

    /// <summary>
    /// The evening meal of the night <paramref name="night"/> on the way. Aboard a vessel, the ship's fare. On land, at a
    /// Normal or Slow pace, the guide forages (the game's reading of the "Foraging DC" of "Travel Terrain": a Wisdom (Survival)
    /// check — Advantage at a Slow pace — against the land's DC; success: food and water for the whole party that day);
    /// otherwise each member eats one of their Rations (or one shared by another member). Who eats nothing counts a day
    /// without food (<see cref="CharacterSheet.DaysWithoutFood"/>).
    /// </summary>
    private LocalizedText Supper(Journey journey, int night, List<Srd521PlayerCharacter> members, IRandomSource random)
    {
        int evening = night * GameTime.MinutesPerDay;
        var stage = journey.Stages.LastOrDefault(s => s.Start < evening);
        if (stage is null || stage.Aboard)
        {
            foreach (var member in members)
                member.Sheet = member.Sheet with { DaysWithoutFood = 0 };
            return stage is null ? LocalizedText.Empty : new("Repas à bord.", "A meal aboard.");
        }
        var pace = journey.PaceOf(stage);
        if (pace.Id is "normal" or "slow" && stage.Terrain is { } terrain && TravelEncounters.TerrainTable.TryGetValue(terrain, out var land))
        {
            var guide = members.MaxBy(m => m.Stats().SkillModifier(Skill.Survival))!;
            var (found, roll) = guide.SurvivalCheck(land.ForagingDc, TravelEncounters.SurvivalMode(pace, dark: false), random, members.Count > 1);
            if (found)
            {
                foreach (var member in members)
                    member.Sheet = member.Sheet with { DaysWithoutFood = 0 };
                return LocalizedText.Create(l => l.Pick($"Le groupe vit de ce qu'il trouve en chemin (alimentation DD {land.ForagingDc} : {roll[l]}).",
                    $"The party lives off the land (Foraging DC {land.ForagingDc}: {roll[l]})."));
            }
        }
        var hungry = new List<string>();
        int eaten = 0;
        foreach (var member in members)
        {
            var giver = members.Prepend(member).FirstOrDefault(m => m.Sheet.Inventory.Any(e => e.ItemId == RationsId && !e.Equipped));
            if (giver is null)
            {
                member.Sheet = member.Sheet with { DaysWithoutFood = member.Sheet.DaysWithoutFood + 1 };
                hungry.Add(member.Sheet.Name);
                continue;
            }
            giver.Sheet = Equipment.Remove(giver.Sheet, RationsId);
            member.Sheet = member.Sheet with { DaysWithoutFood = 0 };
            eaten++;
        }
        var left = members.Sum(m => m.Sheet.Inventory.Where(e => e.ItemId == RationsId).Sum(e => e.Quantity));
        return LocalizedText.Create(l => (eaten == 0 ? "" : l.Pick($"{eaten} ration(s) mangée(s), {left} restante(s).", $"{eaten} ration(s) eaten, {left} left."))
            + (hungry.Count == 0 ? "" : (eaten == 0 ? "" : " ") + l.Pick($"Sans rien à manger : {string.Join(", ", hungry)}.", $"Nothing to eat: {string.Join(", ", hungry)}.")));
    }

    /// <summary>The catalog id of Rations, eaten on journeys.</summary>
    private const string RationsId = "rations";

    /// <summary>Days without food before Malnutrition gives Exhaustion (SRD: at the end of the fifth day).</summary>
    public const int DaysBeforeStarving = 5;

    /// <summary>
    /// SRD "Malnutrition": a member who has eaten nothing for <see cref="DaysBeforeStarving"/> days gains 1 Exhaustion level,
    /// which the night's rest does not remove (<paramref name="before"/>: the levels before it).
    /// </summary>
    private static IEnumerable<LocalizedText> Starve(List<Srd521PlayerCharacter> members, Dictionary<Srd521PlayerCharacter, int> before)
    {
        foreach (var member in members.Where(m => m.Sheet.DaysWithoutFood >= DaysBeforeStarving && !m.Sheet.Dead))
        {
            int level = Math.Min(ConditionState.MaxExhaustion, before[member] + 1);
            member.Sheet = member.Sheet with { ExhaustionLevel = level, Dead = level >= ConditionState.MaxExhaustion };
            bool dead = member.Sheet.Dead;
            int days = member.Sheet.DaysWithoutFood;
            yield return LocalizedText.Create(l => l.Pick($"{member.Sheet.Name} n'a rien mangé depuis {days} jours (malnutrition) : ", $"{member.Sheet.Name} has eaten nothing for {days} days (malnutrition): ")
                + RulesText.Exhaustion[l] + $" {before[member]} → {level}" + (dead ? l.Pick($". {member.Sheet.Name} meurt de faim.", $". {member.Sheet.Name} starves to death.") : "."));
        }
    }

    /// <summary>
    /// What the way holds, from the tables of the lands crossed (<see cref="TravelEncounters"/>), fitted to the party: who
    /// watches best in the light of the hour, whether a light gives the party away, and who finds the way.
    /// </summary>
    public IReadOnlyList<TravelEvent> TravelEvents(Journey journey, IRandomSource random)
    {
        var members = PartyMembers.ToList();
        var guide = members.MaxBy(m => m.Stats().SkillModifier(Skill.Survival))!;
        return TravelEncounters.Draw(journey, new TravelParty([.. members.Select(m => m.Sheet.Level)], members.Max(m => m.Stats().PassivePerception),
            (dc, mode, dice) => GroupStealth(members, dc, mode, dice))
        {
            WatchIn = light => members.Max(m => m.Stats().PassivePerception + SightPenalty(Vision.Seen(light, m.Stats().Darkvision, WatchFeet))),
            SeesIn = light => members.Any(m => Vision.CanSee(light, m.Stats().Darkvision, WatchFeet)),
            Lit = members.Any(m => Vision.Lights(m.Sheet, catalog).Count > 0),
            Survival = (dc, mode, dice) => guide.SurvivalCheck(dc, mode, dice, members.Count > 1),
        }, random);
    }

    /// <summary>How far the watch looks for what comes on the way (the fight's far band).</summary>
    private const int WatchFeet = 60;

    /// <summary>
    /// What the light takes from a Passive Perception (the game's reading of "Vision and Light"): Dim Light, Disadvantage
    /// (−5); Darkness, nothing seen — only what is heard (−10).
    /// </summary>
    private static int SightPenalty(LightLevel seen) => seen switch { LightLevel.Dim => -5, LightLevel.Darkness => -10, _ => 0 };

    /// <summary>This member's Wisdom (Survival) check (finding the way, foraging), with the roll for the GM, named in a party.</summary>
    private (bool Success, LocalizedText Roll) SurvivalCheck(int dc, RollMode mode, IRandomSource random, bool named)
    {
        var result = D20TestResolver.Resolve(Stats().BuildTest(D20TestSpec.Check(Skill.Survival, dc) with { Situational = mode }), random);
        var described = D20TestText.Describe(result, RulesText.Name(Skill.Survival));
        return (result.Success == true, named ? LocalizedText.Create(l => $"{Sheet.Name} — {described[l]}") : described);
    }

    /// <summary>
    /// Every living member owns a mount they can ride (a Mastiff only for a Small rider): twice the distance for the first
    /// hour of each day (SRD "Travel Pace": then the mounts need a rest — the night's). On foot otherwise; never at a forced
    /// march (the mounts rest when the riders do).
    /// </summary>
    public TravelPace Ride(TravelPace pace)
    {
        var members = PartyMembers.ToList();
        if (pace.GallopMinutes > 0 || pace.HoursPerDay > TravelHoursBeforeFatigue || !members.All(m => m.Mount() is not null))
            return pace;
        return pace with
        {
            GallopMinutes = 60,
            Name = LocalizedText.Create(l => pace.Name[l] + l.Pick(" sur des montures", " on mounts")),
        };
    }

    /// <summary>The mount this character owns and can ride, or null.</summary>
    internal GearDefinition? Mount() => Sheet.Inventory
        .Select(e => catalog.Items.GetValueOrDefault(e.ItemId))
        .OfType<GearDefinition>()
        .FirstOrDefault(g => g.MountCapacity is not null && (!g.SmallRiders || Stats().Size == Size.Small));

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
