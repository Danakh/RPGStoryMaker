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
/// Game time for the party: timed effects counted down on every member's clock, and journeys (a Long Rest each night on the
/// way, the evening meal, the fatigue of a forced march: "Extended Travel"; what the way holds; mounts).
/// </summary>
public sealed partial class Srd521Party
{
    /// <summary>Hours on the road per day past which each hour asks a Constitution saving throw ("Extended Travel").</summary>
    public const int TravelHoursBeforeFatigue = 8;

    /// <summary>Days without food before Malnutrition gives Exhaustion (SRD: at the end of the fifth day).</summary>
    public const int DaysBeforeStarving = 5;

    /// <summary>The catalog id of Rations, eaten on journeys.</summary>
    private const string RationsId = "rations";

    /// <summary>The Bead of Nourishment: as much nourishment as 1 day of Rations.</summary>
    private const string NourishmentId = "bead-of-nourishment";

    /// <summary>How far the watch looks for what comes on the way (the fight's far band).</summary>
    private const int WatchFeet = 60;

    public LocalizedText TimePasses(int minutes, bool uncertain = false, IRandomSource? random = null)
    {
        if (minutes <= 0)
            return LocalizedText.Empty;
        AgeTheDead(minutes);
        var members = Members.ToList();
        var lines = new List<LocalizedText>();
        foreach (var member in members)
        {
            var ended = member.CountDown(minutes, uncertain, random);
            lines.AddRange(member.TakeClockNotes());
            if (ended.Count > 0)
                lines.Add(LocalizedText.Create(l => (members.Count > 1 ? $"{member.Name} — " : "")
                    + l.Pick("Fin de : ", "Ended: ") + string.Join(", ", ended.Select(n => n[l])) + "."));
        }
        return lines.Count == 0 ? LocalizedText.Empty : Srd521PlayerCharacter.Lines(lines);
    }

    /// <summary>At dawn, every member's magic items regain their charges ("The Next Dawn").</summary>
    public LocalizedText Dawn(IRandomSource random)
    {
        var members = Members.ToList();
        var lines = new List<LocalizedText>();
        foreach (var member in members)
        {
            var (sheet, notes) = Characters.MagicItems.Dawn(member.Sheet, member.Catalog, random);
            member.Sheet = sheet;
            lines.AddRange(notes.Select(n => members.Count > 1 ? LocalizedText.Create(l => $"{member.Name} — {n[l]}") : n));
        }
        return lines.Count == 0 ? LocalizedText.Empty : Srd521PlayerCharacter.Lines(lines);
    }

    /// <summary>
    /// A journey: each day past <see cref="TravelHoursBeforeFatigue"/> hours on the road, every living member of the party makes
    /// a Constitution saving throw per extra hour (DC 10 + 1 per hour past 8) or gains 1 Exhaustion level; each night on the way
    /// is a Long Rest for the party.
    /// </summary>
    public LocalizedText Travel(Journey journey, IRandomSource random)
    {
        var lines = new List<LocalizedText>();
        int days = Math.Max(journey.Days.Count, journey.Nights + 1);
        // Pints drunk from the Waterskins, filled when the journey sets off.
        int drawn = 0;
        for (int day = 0; day < days && !Hero.Sheet.Dead; day++)
        {
            int extra = (day < journey.Days.Count ? journey.Days[day] : 0) / 60 - TravelHoursBeforeFatigue;
            for (int hour = 1; hour <= extra; hour++)
            {
                int dc = 10 + hour;
                var members = Members.ToList();
                foreach (var member in members)
                {
                    var line = member.TravelFatigue(dc, random);
                    lines.Add(LocalizedText.Create(l => (members.Count > 1 ? $"{member.Name} — " : "")
                        + l.Pick($"Voyage prolongé, heure {TravelHoursBeforeFatigue + hour} : ", $"Extended travel, hour {TravelHoursBeforeFatigue + hour}: ") + line[l]));
                }
                if (Hero.Sheet.Dead)
                    break;
            }
            if (day < journey.Nights && !Hero.Sheet.Dead)
            {
                int night = day + 1;
                var members = Members.ToList();
                var meal = Supper(journey, night, members, random, out bool supplied);
                var water = Drink(journey, night, members, supplied, ref drawn);
                var exhausted = members.ToDictionary(m => m, m => m.Sheet.ExhaustionLevel);
                var rest = Srd521PlayerCharacter.Join(Hero.LongRest(), Rest(RestKind.Long, null));
                lines.Add(LocalizedText.Create(l => l.Pick($"Nuit {night} en chemin : ", $"Night {night} on the way: ") + (meal[l].Length > 0 ? meal[l] + " " : "") + rest[l]));
                if (water[Language.French].Length > 0)
                    lines.Add(water);
                foreach (var starving in Starve(members, exhausted))
                    lines.Add(starving);
            }
        }
        return lines.Count == 0 ? LocalizedText.Empty : Srd521PlayerCharacter.Lines(lines);
    }

    /// <summary>
    /// The evening meal of the night <paramref name="night"/> on the way. Aboard a vessel, the ship's fare. On land, at a
    /// Normal or Slow pace, the guide forages (the game's reading of the "Foraging DC" of "Travel Terrain": a Wisdom (Survival)
    /// check — Advantage at a Slow pace — against the land's DC; success: food and water for the whole party that day);
    /// otherwise each member eats one of their Rations (or one shared by another member). Who eats nothing counts a day
    /// without food (<see cref="CharacterSheet.DaysWithoutFood"/>). <paramref name="supplied"/>: the party found water too
    /// (aboard, living off the land).
    /// </summary>
    private static LocalizedText Supper(Journey journey, int night, List<Srd521PlayerCharacter> members, IRandomSource random, out bool supplied)
    {
        int evening = night * GameTime.MinutesPerDay;
        var stage = journey.Stages.LastOrDefault(s => s.Start < evening);
        supplied = stage is null || stage.Aboard;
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
                supplied = true;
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
            // Rations first; a Bead of Nourishment counts as 1 day of Rations.
            var giver = members.Prepend(member).FirstOrDefault(m => m.Sheet.Inventory.Any(e => e.ItemId == RationsId && !e.Equipped));
            if (giver is null && members.Prepend(member).FirstOrDefault(m => m.Sheet.Inventory.Any(e => e.ItemId == NourishmentId)) is { } beadGiver)
            {
                beadGiver.Sheet = Equipment.Remove(beadGiver.Sheet, NourishmentId);
                member.Sheet = member.Sheet with { DaysWithoutFood = 0 };
                eaten++;
                continue;
            }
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

    /// <summary>
    /// SRD "Malnutrition": a member who has eaten nothing for <see cref="DaysBeforeStarving"/> days gains 1 Exhaustion level,
    /// which the night's rest does not remove (<paramref name="before"/>: the levels before it).
    /// </summary>
    private static IEnumerable<LocalizedText> Starve(List<Srd521PlayerCharacter> members, Dictionary<Srd521PlayerCharacter, int> before)
    {
        foreach (var member in members.Where(m => m.Sheet.DaysWithoutFood >= DaysBeforeStarving && !m.Sheet.Dead && m.Stats().SelfRestorationSource is null))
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
        var members = Members.ToList();
        var guide = members.MaxBy(m => m.Stats().SkillModifier(Skill.Survival))!;
        return TravelEncounters.Draw(journey, new TravelParty([.. members.Select(m => m.Sheet.Level)], members.Max(m => m.Stats().PassivePerception),
            (dc, mode, dice) => GroupStealth(members, dc, mode, dice))
        {
            WatchIn = light => members.Max(m => m.Stats().PassivePerception + SightPenalty(Vision.Seen(light, m.Stats().Darkvision, WatchFeet))),
            SeesIn = light => members.Any(m => Vision.CanSee(light, m.Stats().Darkvision, WatchFeet)),
            Lit = members.Any(m => Vision.Lights(m.Sheet, m.Catalog).Count > 0),
            Survival = (dc, mode, dice) => guide.SurvivalCheck(dc, mode, dice, members.Count > 1),
        }, random);
    }

    /// <summary>
    /// What the light takes from a Passive Perception (the game's reading of "Vision and Light"): Dim Light, Disadvantage
    /// (−5); Darkness, nothing seen — only what is heard (−10).
    /// </summary>
    private static int SightPenalty(LightLevel seen) => seen switch { LightLevel.Dim => -5, LightLevel.Darkness => -10, _ => 0 };

    /// <summary>
    /// Every living member owns a mount they can ride (a Mastiff only for a Small rider): twice the distance for the first
    /// hour of each day (SRD "Travel Pace": then the mounts need a rest — the night's). On foot otherwise; never at a forced
    /// march (the mounts rest when the riders do).
    /// </summary>
    public TravelPace Ride(TravelPace pace) => Sail(Gallop(pace));

    private TravelPace Gallop(TravelPace pace)
    {
        if (pace.GallopMinutes > 0 || pace.HoursPerDay > TravelHoursBeforeFatigue || !Members.All(m => m.Mount() is not null))
            return pace;
        return pace with
        {
            GallopMinutes = 60,
            Name = LocalizedText.Create(l => pace.Name[l] + l.Pick(" sur des montures", " on mounts")),
        };
    }

    /// <summary>
    /// The game's rule: the time written on a link crossed aboard is a passage aboard a <see cref="ReferenceVesselId"/> (2 mph).
    /// A party owning a faster or slower vessel that holds all its members (crew and passengers) sails it — its crew of hirelings
    /// is taken as paid — and the time aboard follows its speed (SRD "Vehicles": the vessel's speed sets the rate of travel).
    /// </summary>
    private TravelPace Sail(TravelPace pace) => Vessel() is { Vehicle.Speed: { } speed } vessel && Hero.Catalog.Items.GetValueOrDefault(ReferenceVesselId) is GearDefinition { Vehicle.Speed: { } reference }
        ? pace with { AboardFactor = (double)(reference / speed), Vessel = vessel.Name }
        : pace;

    /// <summary>The vessel whose speed the durations written on links crossed aboard assume (the game's rule).</summary>
    public const string ReferenceVesselId = "sailing-ship";

    /// <summary>The fastest large vehicle owned by a living member that holds every living member (crew + passengers); null when none.</summary>
    public GearDefinition? Vessel()
    {
        var members = Members.ToList();
        return members
            .SelectMany(m => m.Sheet.Inventory.Select(e => m.Catalog.Items.GetValueOrDefault(e.ItemId)))
            .OfType<GearDefinition>()
            .Where(g => g.Vehicle is { Speed: > 0 } v && (v.Crew ?? 0) + (v.Passengers ?? 0) >= members.Count)
            .MaxBy(g => g.Vehicle!.Speed);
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
}
