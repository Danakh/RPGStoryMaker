using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Quests;

/// <summary>Someone or somewhere of a <see cref="CampaignBrief"/>: the world's when it bears that name, else new.</summary>
public sealed record BriefSubject(LocalizedText Name, LocalizedText Description);

/// <summary>
/// A quest of a campaign, written with it as a brief: what the player is told, and the truth. Once in a game it is a <see cref="QuestBrief"/> like
/// those written in free play: posted as its outline (<see cref="TailoredQuest.Outline"/>), written in full by the author model when it is taken.
/// It is played once, unlike the system's frames. No figure in its texts: the engine sets the reward and announces it.
/// </summary>
public sealed record CampaignBrief
{
    private const int LongestName = 80, LongestText = 1000;

    /// <summary>Its name in the campaign's conditions (<see cref="WorldCondition.Quest"/>), beside those of the adventures.</summary>
    public required string Id { get; init; }
    public required LocalizedText Title { get; init; }
    /// <summary>Who asks for it and pays.</summary>
    public required BriefSubject Giver { get; init; }
    /// <summary>Where its objective is.</summary>
    public required BriefSubject Place { get; init; }
    /// <summary>For the GM, once it is taken: what is really going on.</summary>
    public required LocalizedText Truth { get; init; }
    /// <summary>What precisely is to be done.</summary>
    public required LocalizedText Objective { get; init; }
    /// <summary>What is announced: who asks, what, where.</summary>
    public required LocalizedText Summary { get; init; }

    /// <summary>The brief for a game as it stands; null when whoever asks cannot any more (dead, a companion), or is not in the world yet.</summary>
    /// <param name="hub">Id of the town it is offered in.</param>
    /// <param name="guild">Id of the place of that town where quests are taken: someone new waits there; null: anywhere.</param>
    /// <param name="background">What the campaign adds to the truth.</param>
    /// <param name="byEvent">An event gives it: it may bring in whoever asks.</param>
    internal QuestBrief? For(Language l, ResolvedSetting setting, WorldState world, string hub, string? guild, IReadOnlyList<int> levels, ulong seed, LocalizedText? background = null, bool byEvent = false)
    {
        var asking = GiverOf(setting);
        var live = asking is null ? null : world.Npcs.FirstOrDefault(n => n.SourceId == asking.Id);
        if (asking is not null && (live is null && !byEvent || live is { Status: not NpcStatus.Alive } or { Companion: true }))
            return null;
        var at = (live?.LocationId ?? asking?.Location) is { } home && setting.FindLocation(home) is not null ? home : guild ?? hub;
        return new QuestBrief(Text(Title), asking?.Name[l] ?? Text(Giver.Name), Text(Giver.Description), asking?.Id, at, Text(Objective), Text(Summary),
            Text(Place.Name), Text(Place.Description), string.Join(" ", new[] { Truth, background }.OfType<LocalizedText>().Select(t => TailoredQuest.Sentence(Text(t)))), hub, levels, seed);

        string Text(LocalizedText text) => Read(text, l);
    }

    /// <summary>A number standing alone is written in words, as in every quest the author model writes.</summary>
    private static string Read(LocalizedText text, Language l) => NumberWords.SpellOut(TailoredQuest.Clean(text[l]), l);

    private SettingNpc? GiverOf(ResolvedSetting setting) => setting.Npcs.FirstOrDefault(n => Languages.All.Any(l => WorldState.SameName(n.Name[l], Giver.Name[l])));

    /// <summary>Errors (developer-facing, in English): its texts, and the quest it gives as it stands.</summary>
    public IEnumerable<string> Errors(string owner, ResolvedSetting setting, IGameRules? rules)
    {
        var where = $"{owner}, brief \"{Id}\"";
        if (!SettingIds.IsSlug(Id))
            yield return $"{where}: the id must be a lowercase slug.";
        if (rules is { Quests.Tailored: null } or { Quests: null })
        {
            yield return $"{where}: this rule system has no quests written from a brief.";
            yield break;
        }
        foreach (var l in Languages.All.Where(l => (setting.Campaign?.Language ?? setting.World.Language) is not { } written || written == l))
        {
            bool sound = true;
            foreach (var (name, text, longest) in new[] { ("title", Title, LongestName), ("giver.name", Giver.Name, LongestName), ("giver.description", Giver.Description, LongestText),
                ("place.name", Place.Name, LongestName), ("place.description", Place.Description, LongestText), ("truth", Truth, LongestText), ("objective", Objective, LongestText), ("summary", Summary, LongestText) })
            {
                var said = Read(text, l);
                var wrong = said.Length == 0 ? "empty text" : said.Any(char.IsDigit) ? "no figure, write numbers in words and no sum: the engine sets the reward and announces it"
                    : said.Length > longest ? $"too long, {said.Length} characters for {longest} at most" : null;
                if (wrong is null)
                    continue;
                sound = false;
                yield return $"{where}: {name}: {wrong}.";
            }
            var giver = GiverOf(setting)?.Name[l] ?? Read(Giver.Name, l);
            if (sound && !Read(Summary, l).Contains(giver, StringComparison.OrdinalIgnoreCase))
            {
                sound = false;
                yield return $"{where}: summary: name who asks, \"{giver}\".";
            }
            if (sound && rules is not null && Invalid(setting, rules, l) is { } invalid)
                yield return $"{where}: {invalid}";
        }
    }

    /// <summary>Why the quest it gives alone could not be played; null when it can, or when the campaign has no hub to begin from (said elsewhere).</summary>
    private string? Invalid(ResolvedSetting setting, IGameRules rules, Language l)
    {
        if (setting.Campaign is not { OpenWorld: { } open } campaign || setting.FindLocation(open.Hub) is null || open.Guild is { } guild && setting.FindLocation(guild) is null)
            return null;
        var world = WorldState.From(setting, l);
        var brief = For(l, setting, world, open.Hub, open.Guild, [.. Enumerable.Repeat(Math.Max(1, campaign.Level), Math.Max(1, campaign.PartySize))], 1, byEvent: true)!;
        try
        {
            return TailoredQuest.Make("quest-tailored-1", brief, TailoredQuest.Outline(brief, l), rules, setting, world) is null ? "no quest for this party from the hub." : null;
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
    }
}
