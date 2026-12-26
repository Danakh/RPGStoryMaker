using System.Text.Json.Serialization;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>
/// What an open-world campaign leads to (<see cref="CampaignDefinition.Goals"/>): a milestone on the way, or the distant goal whose end
/// ends the campaign (<see cref="Final"/>). The engine reads its progress from the state of the world.
/// </summary>
public sealed record CampaignGoal
{
    public required string Id { get; init; }
    public required LocalizedText Title { get; init; }
    /// <summary>What it is about, as the player reads it.</summary>
    public required LocalizedText Summary { get; init; }
    /// <summary>The campaign ends with it, reached or lost: an epilogue, then the game goes on freely.</summary>
    public bool Final { get; init; }
    /// <summary>The player does not see it before it is reached.</summary>
    public bool Hidden { get; init; }
    /// <summary>What must be true of the world (all of it) for it to be reached, or for its <see cref="Quest"/> to be offered.</summary>
    public IReadOnlyList<WorldCondition> When { get; init; } = [];
    /// <summary>Id of the adventure that reaches it (the finale), offered in town as soon as <see cref="When"/> holds, never on the board. Failed, the goal is lost.</summary>
    public string? Quest { get; init; }
    /// <summary>What makes it harder or impossible, each one once: a threat that reached its end…</summary>
    public IReadOnlyList<GoalSetback> Setbacks { get; init; } = [];
    /// <summary>Applied when it is reached.</summary>
    public IReadOnlyList<WorldEffect> OnReached { get; init; } = [];
    /// <summary>For the GM, for the <see cref="Final"/> one: what the epilogue tells once it is reached.</summary>
    public LocalizedText? Epilogue { get; init; }

    /// <summary>The adventures it may offer.</summary>
    [JsonIgnore]
    public IEnumerable<string> Quests => Setbacks.Select(s => s.Quest).Prepend(Quest).OfType<string>().Distinct();

    /// <summary>Errors (developer-facing, in English) of the goal in <paramref name="campaign"/>.</summary>
    public IEnumerable<string> Errors(CampaignDefinition campaign, ResolvedSetting setting)
    {
        var where = $"{campaign.Id}: goal \"{Id}\"";
        if (!SettingIds.IsSlug(Id))
            yield return $"{where}: the id must be a lowercase slug.";
        if (Quest is null && When.Count == 0)
            yield return $"{where}: needs \"when\" or a \"quest\".";
        if (Epilogue is not null && !Final)
            yield return $"{where}: only the \"final\" goal has an \"epilogue\".";
        foreach (var quest in Quests)
        {
            if (campaign.OpenWorld?.Quests?.Contains(quest) != true)
                yield return $"{where}: the quest \"{quest}\" is not one of the open world's \"quests\".";
            if (campaign.Events.Any(e => e.Quests.Contains(quest)))
                yield return $"{where}: the quest \"{quest}\" is also given by an event.";
        }
        foreach (var error in When.SelectMany(c => c.Errors(where, setting)).Concat(OnReached.SelectMany(e => e.Errors(where, setting))))
            yield return error;
        if (When.Any(c => c.Goal == Id))
            yield return $"{where}: it cannot wait for itself.";
        foreach (var (index, setback) in Setbacks.Index())
        {
            var at = $"{where}, setback {index + 1}";
            if (setback.When.Count == 0)
                yield return $"{at}: needs \"when\".";
            if (setback.Lost ? setback.Quest is not null || setback.Require.Count > 0 : setback.Quest is null && setback.Require.Count == 0)
                yield return $"{at}: either the goal is \"lost\", or it is harder: another \"quest\", or more to \"require\".";
            if (setback.Quest is not null && Quest is null)
                yield return $"{at}: a \"quest\" takes the place of the goal's, which has none.";
            foreach (var error in setback.When.Concat(setback.Require).SelectMany(c => c.Errors(at, setting)))
                yield return error;
        }
    }
}

/// <summary>What sets a goal back once <paramref name="When"/> holds, for good: it is lost, or harder.</summary>
/// <param name="Text">What happened, told to the player.</param>
/// <param name="Lost">The goal cannot be reached any more.</param>
/// <param name="Quest">Id of the adventure that takes the place of the goal's: a harder finale.</param>
/// <param name="Require">What must be true of the world from now on, on top of the goal's conditions.</param>
public sealed record GoalSetback(IReadOnlyList<WorldCondition> When, LocalizedText Text, bool Lost = false, string? Quest = null, IReadOnlyList<WorldCondition>? Require = null)
{
    public IReadOnlyList<WorldCondition> Require { get; init; } = Require ?? [];
}

/// <summary>Where a hero alone gets a first companion from (<see cref="FirstCompanion"/>).</summary>
public enum FirstCompanionFrom
{
    /// <summary>The events of purpose "companion", within a number of adventures.</summary>
    Events,
    /// <summary>Someone goes with them from the start of the game.</summary>
    Start,
    /// <summary>Nobody: those events do not happen (the player may still recruit).</summary>
    Nobody,
}

/// <summary>What a campaign decides of the hero's first companion; without it, the events of purpose "companion", in the first adventures.</summary>
/// <param name="Within">With <see cref="FirstCompanionFrom.Events"/>: adventures over which one comes, the last of them at the latest.</param>
/// <param name="Npc">With <see cref="FirstCompanionFrom.Start"/>: id of the NPC, who needs a "recruit" class; they ask no price.</param>
public sealed record FirstCompanion(FirstCompanionFrom From = FirstCompanionFrom.Events, int Within = FirstCompanion.DefaultWithin, string? Npc = null)
{
    public const int DefaultWithin = 4;

    public IEnumerable<string> Errors(CampaignDefinition campaign, ResolvedSetting setting, IGameRules? rules)
    {
        var where = $"{campaign.Id}: firstCompanion";
        if (Within < 1)
            yield return $"{where}: within {Within} must be 1 or more.";
        if (From == FirstCompanionFrom.Events && !setting.Events.Any(e => e.Purpose == EventPurpose.Companion))
            yield return $"{where}: no event has the purpose \"companion\".";
        if ((From == FirstCompanionFrom.Start) != (Npc is not null))
            yield return $"{where}: an \"npc\" goes with \"from\": \"start\", and only with it.";
        else if (Npc is not null && setting.FindNpc(Npc) is not { Recruit: not null })
            yield return $"{where}: \"{Npc}\" is not an NPC with a \"recruit\" class.";
        if (From == FirstCompanionFrom.Start && rules is { CompanionTactics.Count: 0 })
            yield return $"{where}: this rule system has no companions.";
    }
}
