using System.Text.Json.Serialization;
using Rpg.Game.Quests;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>
/// How widely the hero is known for something (option <see cref="GameOptions.Threats"/>): a public gauge from 0 with named levels
/// ("unknown", "wanted", "legend"), unlike a faction's own opinion of them (<see cref="Faction.Reputation"/>). Only the content's
/// effects move it (<see cref="WorldEffect"/>); events and threats read it.
/// </summary>
public sealed record SettingStanding
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    /// <summary>For the GM: what it is about, and how people react to it.</summary>
    public LocalizedText? Description { get; init; }
    /// <summary>The levels in order, the first one at 0; the gauge stops at the last one.</summary>
    public required IReadOnlyList<SettingStandingLevel> Levels { get; init; }

    public int Max => Levels.Count == 0 ? 0 : Levels[^1].At;

    /// <summary>Errors (developer-facing, in English) of the standing.</summary>
    public IEnumerable<string> Errors(string owner)
    {
        if (Levels.Count < 2 || Levels[0].At != 0 || Levels.Zip(Levels.Skip(1)).Any(p => p.Second.At <= p.First.At))
            yield return $"{owner}: standing \"{Id}\" needs at least 2 levels, the first at 0 and each one above the one before.";
    }
}

/// <param name="At">The value the level starts at.</param>
public sealed record SettingStandingLevel(int At, LocalizedText Name);

/// <summary>What a condition measures besides the world's forces (<see cref="WorldCondition.Measure"/>).</summary>
public enum WorldMeasure
{
    /// <summary>The hero's level.</summary>
    Level,
    /// <summary>The hero's living companions.</summary>
    Companions,
    /// <summary>The day of the game, the first one being 1.</summary>
    Day,
}

/// <summary>
/// Something true of the game as it stands: one subject, and the bounds its value keeps to. A list of conditions holds when all of them do.
/// </summary>
public sealed record WorldCondition
{
    /// <summary>Id of a standing: its value.</summary>
    public string? Standing { get; init; }
    /// <summary>Id of a faction: the hero's reputation with it.</summary>
    public string? Faction { get; init; }
    /// <summary>Id of a faction: how many steps of its threat are reached.</summary>
    public string? Threat { get; init; }
    /// <summary>Id of an adventure of the campaign, or of one of its briefs (<see cref="CampaignBrief"/>): completed, not completed when <see cref="Done"/> is false, or failed (<see cref="Failed"/>).</summary>
    public string? Quest { get; init; }
    /// <summary>Id of a goal of the campaign: reached, or not when <see cref="Done"/> is false.</summary>
    public string? Goal { get; init; }
    public WorldMeasure? Measure { get; init; }
    /// <summary>Id of a state of the rule system (<see cref="IGameRules.HeroStates"/>): the hero is in it, or not when <see cref="Done"/> is false.</summary>
    public string? State { get; init; }
    public int? Min { get; init; }
    public int? Max { get; init; }
    public bool Done { get; init; } = true;
    /// <summary>The <see cref="Quest"/> was failed, refused or left, whatever <see cref="Done"/> says.</summary>
    public bool Failed { get; init; }

    /// <summary>Whether <paramref name="value"/> is within the bounds.</summary>
    public bool Allows(int value) => value >= (Min ?? int.MinValue) && value <= (Max ?? int.MaxValue);

    /// <summary>Errors (developer-facing, in English): one known subject, bounds it can reach.</summary>
    public IEnumerable<string> Errors(string where, ResolvedSetting setting)
    {
        if (new object?[] { Standing, Faction, Threat, Quest, Goal, Measure, State }.Count(s => s is not null) != 1)
        {
            yield return $"{where}: a condition is about one of \"standing\", \"faction\", \"threat\", \"quest\", \"goal\", \"measure\" or \"state\".";
            yield break;
        }
        if (Quest is not null)
        {
            if (setting.Campaign is { } campaign && !campaign.AllAdventures().Contains(Quest) && !campaign.Briefs().Any(b => b.Id == Quest))
                yield return $"{where}: the quest \"{Quest}\" is not one of the campaign's adventures nor briefs.";
            yield break;
        }
        if (Goal is not null)
        {
            if (setting.Campaign is { } campaign && !campaign.Goals.Any(g => g.Id == Goal))
                yield return $"{where}: the goal \"{Goal}\" is not one of the campaign's.";
            yield break;
        }
        // Whether the state exists is the rule system's to say: checked with the whole setting (ResolvedSetting.Validate).
        if (State is not null)
            yield break;
        if (Min is null && Max is null)
            yield return $"{where}: a condition needs \"min\" or \"max\".";
        (int Low, int High) range = (0, int.MaxValue);
        if (Standing is not null)
        {
            if (setting.FindStanding(Standing) is not { } standing)
            {
                yield return $"{where}: unknown standing \"{Standing}\".";
                yield break;
            }
            range = (0, standing.Max);
        }
        else if ((Faction ?? Threat) is { } id)
        {
            if (setting.Factions.FirstOrDefault(f => f.Id == id) is not { } faction)
            {
                yield return $"{where}: unknown faction \"{id}\".";
                yield break;
            }
            range = (World.Threat.MinReputation, World.Threat.MaxReputation);
            if (Threat is not null)
            {
                if (faction.Threat is not { } threat)
                {
                    yield return $"{where}: the faction \"{id}\" has no threat.";
                    yield break;
                }
                // A threat that repeats starts over as soon as its last step is reached.
                range = (0, threat.Steps.Count - (threat.Repeats ? 1 : 0));
            }
        }
        if (Math.Max(Min ?? range.Low, range.Low) > Math.Min(Max ?? range.High, range.High))
            yield return $"{where}: a condition from {Min?.ToString() ?? "any"} to {Max?.ToString() ?? "any"} can never hold: {(Threat is not null ? $"the threat of \"{Threat}\"" : Faction is not null ? $"the reputation with \"{Faction}\"" : Standing is not null ? $"the standing \"{Standing}\"" : "it")} goes from {range.Low} to {(range.High == int.MaxValue ? "any" : range.High)}.";
    }
}

/// <summary>A change to the world's forces written in the content, applied by the engine: one subject, and how much it moves.</summary>
public sealed record WorldEffect
{
    /// <summary>Id of a standing.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Standing { get; init; }
    /// <summary>Id of a faction: the hero's reputation with it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Faction { get; init; }
    /// <summary>Id of a faction: steps its threat gains, or loses when <see cref="Add"/> is negative.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Threat { get; init; }
    /// <summary>Id of a place of the open world: the hero comes back there from now on (<see cref="OpenWorldDefinition.OtherHubs"/>). No <see cref="Add"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Hub { get; init; }
    public int Add { get; init; }

    /// <param name="ofThreat">The effect of a threat's step: it may not move a threat, or two of them could drive each other forever.</param>
    public IEnumerable<string> Errors(string where, ResolvedSetting setting, bool ofThreat = false)
    {
        if (new[] { Standing, Faction, Threat, Hub }.Count(s => s is not null) != 1)
            yield return $"{where}: an effect is about one of \"standing\", \"faction\", \"threat\" or \"hub\".";
        else if (Hub is not null)
        {
            if (setting.Campaign?.OpenWorld is not { } open || open.Hub != Hub && open.OtherHubs?.Any(h => h.Place == Hub) != true)
                yield return $"{where}: \"{Hub}\" is neither the hub of the open world nor one of its \"otherHubs\".";
            yield break;
        }
        else if (Standing is not null && setting.FindStanding(Standing) is null)
            yield return $"{where}: unknown standing \"{Standing}\".";
        else if ((Faction ?? Threat) is { } id && setting.Factions.FirstOrDefault(f => f.Id == id) is var faction && (faction is null || Threat is not null && faction.Threat is null))
            yield return faction is null ? $"{where}: unknown faction \"{id}\"." : $"{where}: the faction \"{id}\" has no threat.";
        else if (ofThreat && Threat is not null)
            yield return $"{where}: a threat's step cannot move a threat.";
        if (Add == 0)
            yield return $"{where}: an effect's \"add\" cannot be 0.";
    }
}

/// <summary>What reaching a step of a threat changes.</summary>
/// <param name="Step">The step's number, from 1.</param>
/// <param name="Rumor">What the hero hears of it then, wherever they are; null: nothing, the player does not know of the threat through the engine.</param>
public sealed record ThreatStepEffects(int Step, IReadOnlyList<WorldEffect>? Effects = null, LocalizedText? Rumor = null)
{
    public IReadOnlyList<WorldEffect> Effects { get; init; } = Effects ?? [];
}

/// <summary>What a campaign says of one of its adventures, beside the adventure itself: when it is offered, how long it may take, what it changes in the world.</summary>
public sealed record QuestRule
{
    /// <summary>Id of the adventure.</summary>
    public required string Quest { get; init; }
    /// <summary>What must be true of the world for the board of an open world to post it (all of it).</summary>
    public IReadOnlyList<WorldCondition> When { get; init; } = [];
    /// <summary>Days of the game to reach its final scene, from the moment it is taken; past them it is failed. Null: no deadline.</summary>
    public int? Days { get; init; }
    /// <summary>Applied when it is completed.</summary>
    public IReadOnlyList<WorldEffect> OnSuccess { get; init; } = [];
    /// <summary>Applied when it is failed: badly ended, too late, given up, or refused when it was imposed.</summary>
    public IReadOnlyList<WorldEffect> OnFailure { get; init; } = [];

    /// <summary>Errors (developer-facing, in English) of the rule in <paramref name="campaign"/>.</summary>
    public IEnumerable<string> Errors(CampaignDefinition campaign, ResolvedSetting setting)
    {
        var where = $"{campaign.Id}: rule of the quest \"{Quest}\"";
        if (!campaign.AllAdventures().Contains(Quest))
            yield return $"{where}: it is not one of the campaign's adventures.";
        if (Days < 1)
            yield return $"{where}: days {Days} must be 1 or more.";
        if (When.Count > 0 && (campaign.OpenWorld is not { } open || !open.BoardQuests(campaign).Contains(Quest)))
            yield return $"{where}: \"when\" is for the quests an open world posts on its board.";
        if (campaign.OpenWorld?.Floors.Contains(Quest) == true && (Days is not null || OnFailure.Count > 0))
            yield return $"{where}: a floor of the dungeon cannot be failed (no \"days\", no \"onFailure\").";
        foreach (var error in When.SelectMany(c => c.Errors(where, setting)).Concat(OnSuccess.Concat(OnFailure).SelectMany(e => e.Errors(where, setting))))
            yield return error;
    }
}

/// <summary>
/// What a state the rules put the hero in changes in the world (an outlaw becomes wanted, a pardon brings the price down): the engine applies it
/// when it sees the state come or go.
/// </summary>
public sealed record StateRule
{
    /// <summary>Id of the state (<see cref="IGameRules.HeroStates"/>).</summary>
    public required string State { get; init; }
    public IReadOnlyList<WorldEffect> OnGained { get; init; } = [];
    public IReadOnlyList<WorldEffect> OnLost { get; init; } = [];

    /// <summary>Errors (developer-facing, in English) of the rule in <paramref name="campaign"/>.</summary>
    public IEnumerable<string> Errors(CampaignDefinition campaign, ResolvedSetting setting, IGameRules? rules)
    {
        var where = $"{campaign.Id}: rule of the state \"{State}\"";
        if (rules is not null && rules.HeroStates.All(s => s.Id != State))
            yield return $"{where}: unknown (known: {(rules.HeroStates.Count == 0 ? "none" : string.Join(", ", rules.HeroStates.Select(s => s.Id)))}).";
        if (OnGained.Count + OnLost.Count == 0)
            yield return $"{where}: needs \"onGained\" or \"onLost\".";
        foreach (var error in OnGained.Concat(OnLost).SelectMany(e => e.Errors(where, setting)))
            yield return error;
    }
}

/// <summary>
/// The quests an open world posts beside the adventures written for it: the campaign's own, written as briefs, then the generic ones of the
/// rule system (<see cref="QuestFrame"/>), filled anew each time the board is drawn, so that it never runs dry.
/// </summary>
public sealed record GenericQuests
{
    /// <summary>How many of the <see cref="OpenWorldDefinition.Board"/>'s places are theirs; they also take those the written quests leave empty.</summary>
    public required int Posted { get; init; }
    /// <summary>The frames posted, and what each one changes in the world; none: every frame of the system, without effects.</summary>
    public IReadOnlyList<GenericQuestRule> Frames { get; init; } = [];
    /// <summary>The campaign's own quests, each one a <see cref="GenericQuestRule.Brief"/> played once: posted in this order, before the frames.</summary>
    public IReadOnlyList<GenericQuestRule> Briefs { get; init; } = [];

    public IEnumerable<string> Errors(string owner, OpenWorldDefinition open, ResolvedSetting setting, IGameRules? rules)
    {
        var where = $"{owner}: generic quests";
        if (Posted < 1 || Posted > open.Board)
            yield return $"{where}: posted {Posted} must be between 1 and the board's {open.Board}.";
        foreach (var hub in open.Hubs.Where(h => setting.FindLocation(h) is { Kind: not LocationKind.Settlement }))
            yield return $"{where}: the hub \"{hub}\" must be a settlement.";
        if (rules is { Quests: null })
            yield return $"{where}: this rule system has none.";
        foreach (var twice in Frames.GroupBy(f => f.Frame).Where(g => g.Count() > 1))
            yield return $"{where}: the frame \"{twice.Key}\" is listed twice.";
        if (Frames.Any(f => f.Brief is not null))
            yield return $"{where}: a \"brief\" goes in \"briefs\", not in \"frames\".";
        if (Briefs.Any(b => b.Brief is null))
            yield return $"{where}: each of the \"briefs\" needs a \"brief\".";
        foreach (var error in Frames.Concat(Briefs).SelectMany(q => q.Errors(where, setting, rules)))
            yield return error;
    }
}

/// <summary>
/// A quest the engine makes for a campaign: one of its own written as a <see cref="Brief"/>, or a <see cref="Frame"/> of the system and what the
/// campaign makes of it, whom it serves and against whom, which gives its effects.
/// </summary>
public sealed record GenericQuestRule
{
    /// <summary>The campaign's own quest; null: the <see cref="Frame"/>'s.</summary>
    public CampaignBrief? Brief { get; init; }
    /// <summary>Id of the frame; not read beside a <see cref="Brief"/>.</summary>
    public string? Frame { get; init; }
    /// <summary>What must be true of the world for it to be posted.</summary>
    public IReadOnlyList<WorldCondition> When { get; init; } = [];
    /// <summary>For the GM: who is behind it in this campaign ("the smugglers pay, the navy wants the cargo"), added to the quest's background.</summary>
    public LocalizedText? Background { get; init; }
    public IReadOnlyList<WorldEffect> OnSuccess { get; init; } = [];
    public IReadOnlyList<WorldEffect> OnFailure { get; init; } = [];

    public IEnumerable<string> Errors(string owner, ResolvedSetting setting, IGameRules? rules)
    {
        var where = Brief is { } own ? $"{owner}, brief \"{own.Id}\"" : $"{owner}, frame \"{Frame}\"";
        if (Brief is not null)
            foreach (var error in Brief.Errors(owner, setting, rules))
                yield return error;
        else if (Frame is null)
            yield return $"{owner}: a quest needs a \"brief\" or a \"frame\".";
        else if (rules is not null && rules.Quests?.Frames.Any(f => f.Id == Frame) != true)
            yield return $"{where}: unknown.";
        foreach (var error in When.SelectMany(c => c.Errors(where, setting)).Concat(OnSuccess.Concat(OnFailure).SelectMany(e => e.Errors(where, setting))))
            yield return error;
    }
}

/// <summary>A quest an event forces on the hero (<see cref="SettingEventOutcome.Imposed"/>). One at a time, with a respite after it (<see cref="OpenWorldDefinition.Respite"/>).</summary>
/// <param name="AtOnce">It starts then and there, without a choice (an ambush, an arrest); false: it waits in town, and may be refused at the price of its
/// rule's <see cref="QuestRule.OnFailure"/>.</param>
/// <param name="Days">Days of the game to reach its final scene, from the event on; past them it is failed, taken or not. Required unless <paramref name="AtOnce"/>.</param>
public sealed record ImposedQuest(bool AtOnce = false, int? Days = null);
