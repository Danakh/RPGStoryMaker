using System.Text.Json.Serialization;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>When a step of a written event may begin (<see cref="SettingEventStep.Moments"/>).</summary>
public enum EventMoment
{
    /// <summary>In the town of an open world, between two adventures.</summary>
    Town,
    /// <summary>A scene of an adventure begins, neither its first nor a final one; for an open world, one that is not a floor of its dungeon.</summary>
    Quest,
    /// <summary>The same on a floor of an open world's dungeon.</summary>
    Dungeon,
    /// <summary>A scene of free play begins: no adventure, no open world.</summary>
    Free,
}

/// <summary>What an event is there for: when the engine draws it, and how often.</summary>
public enum EventPurpose
{
    /// <summary>Drawn now and then, whoever the hero is with.</summary>
    Color,
    /// <summary>Gives a hero alone a first companion: drawn only for them, much more often while they are new to it.</summary>
    Companion,
}

/// <summary>
/// An event written in a world or a campaign (option <see cref="GameOptions.StoryEvents"/>): something that befalls the hero in
/// town, during a quest or in the dungeon, told in steps that may be days apart (a wounded stranger found on the road, who asks
/// for help once healed). The engine draws it and begins each step at its moment; the GM plays the step and says how it came
/// out; the engine applies the outcome (the next step, a quest offered, a companion who joins).
/// </summary>
public sealed record SettingEvent
{
    public required string Id { get; init; }
    public required LocalizedText Title { get; init; }
    public EventPurpose Purpose { get; init; }
    /// <summary>Chances against the other events that fit the moment.</summary>
    public int Weight { get; init; } = 1;
    /// <summary>The hero's level the event is for.</summary>
    public int MinLevel { get; init; } = 1;
    public int? MaxLevel { get; init; }
    /// <summary>What must be true of the world for the event to begin (all of it); its later steps do not look at it again.</summary>
    public IReadOnlyList<WorldCondition> When { get; init; } = [];
    /// <summary>It begins at the first moment that fits once <see cref="When"/> holds, without being drawn.</summary>
    public bool Due { get; init; }
    /// <summary>It may happen again this many days after it last began; null: once in a game.</summary>
    public int? RepeatDays { get; init; }
    /// <summary>The first one starts the event; the others are reached through the outcomes.</summary>
    public required IReadOnlyList<SettingEventStep> Steps { get; init; }

    /// <summary>Ids of the setting's NPCs the event brings in: the world does not have them before their step begins.</summary>
    public IEnumerable<string> Cast => Steps.SelectMany(s => s.Npcs).Distinct();

    /// <summary>Ids of the adventures the event offers: never on the board by themselves.</summary>
    public IEnumerable<string> Quests => Steps.SelectMany(s => s.Outcomes).Select(o => o.Quest).OfType<string>().Distinct();

    /// <summary>The quests the engine makes for the event: a new one each time from a frame, the campaign's own from a brief.</summary>
    [JsonIgnore]
    public IEnumerable<GenericQuestRule> GenericQuests => Steps.SelectMany(s => s.Outcomes).Select(o => o.Generic).OfType<GenericQuestRule>();

    /// <summary>One of its outcomes forces a quest on the hero.</summary>
    [JsonIgnore]
    public bool Imposes => Steps.SelectMany(s => s.Outcomes).Any(o => o.Imposed is not null);

    public SettingEventStep? FindStep(string? id) => Steps.FirstOrDefault(s => s.Id == id);

    /// <summary>Errors (developer-facing, in English) of the event in <paramref name="setting"/>.</summary>
    public IEnumerable<string> Errors(ResolvedSetting setting, IGameRules? rules)
    {
        var where = $"{setting.Campaign?.Id ?? setting.World.Id}: event \"{Id}\"";
        if (!SettingIds.IsSlug(Id))
            yield return $"{where}: the id must be a lowercase slug.";
        if (Weight < 1)
            yield return $"{where}: weight {Weight} must be 1 or more.";
        if (MinLevel < 1 || MaxLevel < MinLevel)
            yield return $"{where}: levels {MinLevel} to {MaxLevel} are not a range.";
        if (Steps.Count == 0)
            yield return $"{where}: an event needs steps.";
        if (Due && When.Count == 0)
            yield return $"{where}: an event that is \"due\" needs \"when\".";
        if (RepeatDays < 1)
            yield return $"{where}: repeatDays {RepeatDays} must be 1 or more.";
        foreach (var error in When.SelectMany(c => c.Errors(where, setting)))
            yield return error;
        foreach (var step in Steps.GroupBy(s => s.Id).Where(g => g.Count() > 1))
            yield return $"{where}: duplicate step \"{step.Key}\".";
        if (Purpose == EventPurpose.Companion && !Steps.SelectMany(s => s.Outcomes).Any(o => o.Joins is not null))
            yield return $"{where}: an event for a first companion needs an outcome with \"joins\".";
        var adventures = setting.Campaign?.AllAdventures().ToHashSet(StringComparer.Ordinal) ?? [];
        var reached = new HashSet<string>(StringComparer.Ordinal);
        foreach (var step in Steps)
        {
            var at = $"{where}, step \"{step.Id}\"";
            if (!SettingIds.IsSlug(step.Id))
                yield return $"{at}: the id must be a lowercase slug.";
            if (step.Moments.Count == 0)
                yield return $"{at}: needs \"moments\" (town, quest, dungeon, free).";
            if (step.Outcomes.Count == 0)
                yield return $"{at}: needs \"outcomes\".";
            foreach (var id in step.Npcs.Where(id => setting.FindNpc(id) is null))
                yield return $"{at}: unknown NPC \"{id}\".";
            // A world's event may name the adventures of any campaign played there: only those of the one under way count.
            if (setting.Campaign is not null && !setting.World.Events.Contains(this))
                foreach (var id in step.Adventures.Where(id => !adventures.Contains(id)))
                    yield return $"{at}: \"{id}\" is not one of the campaign's adventures.";
            foreach (var language in Languages.All)
                foreach (var label in step.Outcomes.GroupBy(o => TextKeys.Normalize(o.Label[language])).Where(g => g.Count() > 1))
                    yield return $"{at}: two outcomes read \"{label.First().Label[language]}\" ({language.Code()}).";
            foreach (var outcome in step.Outcomes)
            {
                var how = $"{at}, outcome \"{outcome.Label.English}\"";
                if (outcome.Next is { } next)
                {
                    if (FindStep(next) is null)
                        yield return $"{how}: unknown step \"{next}\".";
                    reached.Add(next);
                }
                if (outcome.Quest is { } quest)
                {
                    if (setting.Campaign?.OpenWorld is null)
                        yield return $"{how}: only an event of an open-world campaign offers a quest.";
                    else if (!adventures.Contains(quest))
                        yield return $"{how}: the quest \"{quest}\" is not one of the campaign's adventures.";
                    else if (setting.Campaign.OpenWorld.Floors.Contains(quest))
                        yield return $"{how}: the quest \"{quest}\" is a floor of the dungeon.";
                }
                if (outcome.Generic is { } generic)
                {
                    if (outcome.Quest is not null)
                        yield return $"{how}: \"quest\" or \"generic\", not both.";
                    if (generic.Brief is not null && RepeatDays is not null)
                        yield return $"{how}: a quest written as a \"brief\" is played once: an event with \"repeatDays\" gives a \"frame\".";
                    if (generic.When.Count > 0)
                        yield return $"{how}: a generic quest given by an event has no \"when\": write it on the event.";
                    if (setting.Campaign?.OpenWorld is not { } open)
                        yield return $"{how}: only an event of an open-world campaign offers a quest.";
                    else if (open.Hubs.FirstOrDefault(h => setting.FindLocation(h) is { Kind: not LocationKind.Settlement }) is { } wild)
                        yield return $"{how}: the hub \"{wild}\" must be a settlement to give generic quests.";
                    foreach (var error in generic.Errors(how, setting, rules))
                        yield return error;
                }
                if (outcome.Imposed is { } imposed)
                {
                    if (outcome.Quest is null && outcome.Generic is null)
                        yield return $"{how}: \"imposed\" needs a \"quest\".";
                    if (imposed.Days < 1 || imposed.Days is null && !imposed.AtOnce)
                        yield return $"{how}: an imposed quest that waits needs \"days\", 1 or more.";
                    if (imposed.AtOnce && step.Moments.Any(m => m != EventMoment.Town))
                        yield return $"{how}: a quest that starts \"atOnce\" needs a step whose only moment is \"town\".";
                    if (!imposed.AtOnce && outcome.Quest is { } price && setting.Campaign?.RuleOf(price) is not { OnFailure.Count: > 0 })
                        yield return $"{how}: refusing the imposed quest \"{price}\" costs nothing: its rule needs \"onFailure\".";
                    if (!imposed.AtOnce && outcome.Generic is { OnFailure.Count: 0 })
                        yield return $"{how}: refusing the imposed quest costs nothing: \"generic\" needs \"onFailure\".";
                }
                foreach (var id in new[] { outcome.Joins, outcome.Follows }.OfType<string>().Where(id => !step.Npcs.Contains(id)))
                    yield return $"{how}: \"{id}\" is not an NPC of the step.";
                if (outcome.Joins is { } joins && setting.FindNpc(joins) is { Recruit: null })
                    yield return $"{how}: \"{joins}\" joins the party, and needs a \"recruit\" class.";
                foreach (var error in (outcome.Effects ?? []).SelectMany(e => e.Errors(how, setting)))
                    yield return error;
                if (outcome.Joins is not null && outcome.Next is not null)
                    yield return $"{how}: \"joins\" ends the event, no \"next\" after it.";
                if (outcome.Joins is not null && rules is { CompanionTactics.Count: 0 })
                    yield return $"{how}: this rule system has no companions.";
            }
        }
        foreach (var lost in Steps.Skip(1).Where(s => !reached.Contains(s.Id)))
            yield return $"{where}: no outcome leads to the step \"{lost.Id}\".";
        foreach (var known in setting.Known.Where(Cast.Contains))
            yield return $"{where}: its NPC \"{known}\" cannot be known at the start.";
    }
}

/// <summary>A step of an event: a situation the GM plays until one of its outcomes is reached.</summary>
public sealed record SettingEventStep
{
    public required string Id { get; init; }
    /// <summary>When it may begin.</summary>
    public required IReadOnlyList<EventMoment> Moments { get; init; }
    /// <summary>During an adventure, only during these ones (ids); empty: any.</summary>
    public IReadOnlyList<string> Adventures { get; init; } = [];
    /// <summary>For the GM: what happens, what the people want, what the player may do about it.</summary>
    public required LocalizedText Text { get; init; }
    /// <summary>Ids of the setting's NPCs who are there: they enter the world when the step begins, where the hero is.</summary>
    public IReadOnlyList<string> Npcs { get; init; } = [];
    /// <summary>How it may come out, the one the event is written for first.</summary>
    public required IReadOnlyList<SettingEventOutcome> Outcomes { get; init; }
}

/// <summary>An outcome of a step, named by the GM (event_outcome) or chosen by the player's input.</summary>
/// <param name="Label">What happened ("the character brings her back to town"), as the GM names it.</param>
/// <param name="Input">What the player says to have it so ("carry her to safety"): suggested to them; the engine then holds the outcome
/// for true even if the GM forgets to name it. Null: not suggested.</param>
/// <param name="Next">Id of the step that comes later, at one of its moments (once the <paramref name="Quest"/> is done, if there is one); null: the event is over.</param>
/// <param name="Quest">Id of an adventure of the open world the player may take from now on.</param>
/// <param name="Follows">Id of an NPC of the step who goes along with the hero: during the <paramref name="Quest"/>, else at once.</param>
/// <param name="Joins">Id of an NPC of the step who joins the party for good, with the class of their <see cref="SettingNpc.Recruit"/>.</param>
/// <param name="Effects">What it changes in the world (option <see cref="GameOptions.Threats"/>).</param>
/// <param name="Generic">Instead of <paramref name="Quest"/>, a quest the engine makes then, with its own effects: a generic one (<see cref="Quests.QuestFrame"/>), another one
/// each time the event repeats, or one of the campaign's own written as a brief (<see cref="Quests.CampaignBrief"/>), which comes once.</param>
/// <param name="Imposed">The <paramref name="Quest"/> is forced on the hero; null: they are free to leave it.</param>
public sealed record SettingEventOutcome(LocalizedText Label, LocalizedText? Input = null, string? Next = null, string? Quest = null,
    string? Follows = null, string? Joins = null, IReadOnlyList<WorldEffect>? Effects = null, ImposedQuest? Imposed = null,
    GenericQuestRule? Generic = null);
