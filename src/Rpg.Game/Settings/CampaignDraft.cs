using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>The steps an open campaign is written in (<see cref="CampaignAssistant"/>), in order: each one only refers to the ones before.</summary>
public enum CampaignStep
{
    /// <summary>What it is about, where it starts, the town the hero lives in.</summary>
    Concept,
    /// <summary>The factions, and what they are after.</summary>
    Powers,
    /// <summary>What the hero may become known for.</summary>
    Standings,
    /// <summary>The milestones, the final goal and what sets it back.</summary>
    Goals,
    /// <summary>Where the first companion comes from.</summary>
    Companions,
    /// <summary>The events, and the quests they impose.</summary>
    Events,
    /// <summary>The quests the town offers, and what they change in the world.</summary>
    Quests,
}

/// <summary>Who wrote a step: what the model wrote stays hidden from the player, who will play it.</summary>
public enum StepAuthor
{
    Player,
    Model,
}

/// <summary>A step once written and checked.</summary>
/// <param name="Json">Its part of the campaign (<see cref="CampaignSteps.TypeOf"/>).</param>
public sealed record DraftStep(CampaignStep Step, StepAuthor Author, string Json);

/// <summary>An open campaign being written step by step, kept in the player's space until it is finished.</summary>
public sealed record CampaignDraft
{
    public required string Id { get; init; }
    [JsonConverter(typeof(LanguageCodeJsonConverter))]
    public required Language? Language { get; init; }
    /// <summary>Id of the world it is played in.</summary>
    public required string World { get; init; }
    public IReadOnlyList<DraftStep> Steps { get; init; } = [];

    [JsonIgnore]
    public Language Written => Language ?? Rpg.Localization.Language.English;

    public DraftStep? Find(CampaignStep step) => Steps.FirstOrDefault(s => s.Step == step);

    /// <summary>The first step not written yet; null when they all are.</summary>
    [JsonIgnore]
    public CampaignStep? Next => CampaignSteps.All.Where(s => Find(s) is null).Select(s => (CampaignStep?)s).FirstOrDefault();

    public CampaignDraft With(DraftStep step) => this with { Steps = [.. Steps.Where(s => s.Step != step.Step).Append(step).OrderBy(s => s.Step)] };
}

// What each step holds: the campaign's own fields (CampaignDefinition), so that a step is checked as the campaign will be.

public sealed record ConceptPart(LocalizedText Title, LocalizedText Summary, LocalizedText Hook, LocalizedText Background, string Hub, string? Guild = null,
    string? Start = null, LocalizedText? Life = null, int Level = 1, int PartySize = 1, IReadOnlyList<SettingLocation>? Locations = null,
    IReadOnlyList<string>? Quests = null, IReadOnlyList<string>? Options = null);

public sealed record PowersPart(IReadOnlyList<SettingFaction> Factions);

/// <param name="Pursuits">Threats of the step before that a standing drives.</param>
public sealed record StandingsPart(IReadOnlyList<SettingStanding> Standings, IReadOnlyList<Pursuit>? Pursuits = null);

/// <summary>The threat of <paramref name="Faction"/> runs the faster the higher <paramref name="Standing"/> is (<see cref="SettingThreat.DrivenBy"/>).</summary>
public sealed record Pursuit(string Faction, string Standing);

public sealed record GoalsPart(IReadOnlyList<CampaignGoal> Goals);

public sealed record CompanionsPart(FirstCompanion FirstCompanion, IReadOnlyList<SettingNpc>? Npcs = null, IReadOnlyList<SettingEvent>? Events = null);

public sealed record EventsPart(IReadOnlyList<SettingEvent> Events, IReadOnlyList<SettingNpc>? Npcs = null);

/// <param name="Briefs">The campaign's own quests (<see cref="GenericQuestRule.Brief"/>), and what each one changes in the world.</param>
/// <param name="Frames">The generic quests that come back beside them.</param>
/// <param name="QuestRules">What the adventures picked with the concept change.</param>
public sealed record QuestsPart(IReadOnlyList<GenericQuestRule> Briefs, IReadOnlyList<GenericQuestRule>? Frames = null, IReadOnlyList<QuestRule>? QuestRules = null);

/// <summary>The steps' parts, put together into a campaign and checked.</summary>
public static class CampaignSteps
{
    /// <summary>Quests on the board of a campaign written this way.</summary>
    private const int Board = 4;

    /// <summary>Quests of its own a campaign needs at least: the system's frames say nothing of its story.</summary>
    private const int LeastBriefs = 3;

    public static IReadOnlyList<CampaignStep> All { get; } = Enum.GetValues<CampaignStep>();

    public static LocalizedText Name(CampaignStep step) => step switch
    {
        CampaignStep.Concept => new("Le concept", "The concept"),
        CampaignStep.Powers => new("Les puissances", "The powers"),
        CampaignStep.Standings => new("Les notoriétés", "The standings"),
        CampaignStep.Goals => new("Les buts", "The goals"),
        CampaignStep.Companions => new("Le premier compagnon", "The first companion"),
        CampaignStep.Events => new("Les événements et les quêtes imposées", "The events and imposed quests"),
        _ => new("Les quêtes de la ville", "The town's quests"),
    };

    public static LocalizedText Description(CampaignStep step) => step switch
    {
        CampaignStep.Concept => new("De quoi parle la campagne, où elle commence, la ville où vit le héros.", "What the campaign is about, where it starts, the town the hero lives in."),
        CampaignStep.Powers => new("Les factions en présence, ce qu'elles veulent, et ce qui avance sans le héros.", "The factions at work, what they want, and what moves on without the hero."),
        CampaignStep.Standings => new("Ce pour quoi le héros peut devenir connu, et qui s'en mêle.", "What the hero may become known for, and who takes an interest."),
        CampaignStep.Goals => new("Les étapes, le grand but de la campagne et ce qui peut le compliquer.", "The milestones, the campaign's great goal and what may make it harder."),
        CampaignStep.Companions => new("D'où vient le premier compagnon : un événement, dès le départ, ou personne.", "Where the first companion comes from: an event, the very start, or nobody."),
        CampaignStep.Events => new("Ce qui arrive au héros, et ce qu'on lui impose.", "What befalls the hero, and what is forced on them."),
        _ => new("Ce que la ville propose au héros, chaque quête en résumé, et ce qu'elles changent dans le monde.", "What the town offers the hero, each quest as a brief, and what they change in the world."),
    };

    public static bool TryParse(string? text, out CampaignStep step) => Enum.TryParse(text, ignoreCase: true, out step) && Enum.IsDefined(step);

    public static Type TypeOf(CampaignStep step) => step switch
    {
        CampaignStep.Concept => typeof(ConceptPart),
        CampaignStep.Powers => typeof(PowersPart),
        CampaignStep.Standings => typeof(StandingsPart),
        CampaignStep.Goals => typeof(GoalsPart),
        CampaignStep.Companions => typeof(CompanionsPart),
        CampaignStep.Events => typeof(EventsPart),
        _ => typeof(QuestsPart),
    };

    private static T? Read<T>(CampaignDraft draft, CampaignStep step) where T : class =>
        draft.Find(step) is { } written ? JsonSerializer.Deserialize<T>(written.Json, ContentAuthoring.ImportJsonOptions) : null;

    /// <summary>The campaign as written so far; null before its concept.</summary>
    public static CampaignDefinition? Assemble(CampaignDraft draft, IGameRules rules, SettingLibrary library)
    {
        if (Read<ConceptPart>(draft, CampaignStep.Concept) is not { } concept)
            return null;
        var l = draft.Written;
        var world = library.FindWorld(draft.World);
        var standings = Read<StandingsPart>(draft, CampaignStep.Standings);
        var companions = Read<CompanionsPart>(draft, CampaignStep.Companions);
        var events = Read<EventsPart>(draft, CampaignStep.Events);
        var posted = Read<QuestsPart>(draft, CampaignStep.Quests);
        var factions = (Read<PowersPart>(draft, CampaignStep.Powers)?.Factions ?? []).Select(f =>
            f.Threat is { } threat && standings?.Pursuits?.FirstOrDefault(p => p.Faction == f.Id) is { } pursuit ? f with { Threat = threat with { DrivenBy = pursuit.Standing } } : f);
        var quests = concept.Quests ?? [];
        return new CampaignDefinition
        {
            Id = FreeId(concept.Title[l], library),
            Language = l,
            Title = concept.Title,
            Summary = concept.Summary,
            World = draft.World,
            WorldVersion = world.Version,
            Level = concept.Level,
            PartySize = concept.PartySize,
            Hook = concept.Hook,
            Background = concept.Background,
            Start = concept.Start ?? concept.Hub,
            Options = [.. new[] { GameOptions.StoryEventsId, GameOptions.ThreatsId }.Concat(concept.Options ?? []).Distinct()],
            Locations = concept.Locations ?? [],
            Known = [.. new[] { concept.Hub, concept.Guild, concept.Start }.OfType<string>().Distinct()],
            Factions = [.. factions],
            Standings = standings?.Standings ?? [],
            Goals = Read<GoalsPart>(draft, CampaignStep.Goals)?.Goals ?? [],
            FirstCompanion = companions?.FirstCompanion,
            Npcs = [.. companions?.Npcs ?? [], .. events?.Npcs ?? []],
            Events = [.. companions?.Events ?? [], .. events?.Events ?? []],
            QuestRules = posted?.QuestRules ?? [],
            OpenWorld = new OpenWorldDefinition(concept.Hub, concept.Guild, Board: Board, Life: concept.Life, Quests: quests,
                Generic: rules.Quests is null ? null : new GenericQuests { Posted = quests.Count == 0 ? Board : Board / 2, Briefs = posted?.Briefs ?? [], Frames = posted?.Frames ?? [] }),
        };
    }

    /// <summary>An id made from the title, that no other campaign has.</summary>
    private static string FreeId(string title, SettingLibrary library)
    {
        var plain = new StringBuilder();
        foreach (var c in string.Join('-', TextKeys.Words(title)).Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && (char.IsAsciiLetterOrDigit(c) || c == '-'))
                plain.Append(char.ToLowerInvariant(c));
        var id = string.Join('-', plain.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries).Take(8));
        if (id.Length == 0)
            id = "campaign";
        var taken = library.Campaigns.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        return Enumerable.Range(1, int.MaxValue).Select(n => n == 1 ? id : $"{id}-{n}").First(i => !taken.Contains(i));
    }

    /// <summary>
    /// What is wrong with a step (in English, for a model as well), beyond what the steps before it already had wrong: an earlier step
    /// written again may leave a later one behind.
    /// </summary>
    public static IReadOnlyList<string> Problems(CampaignDraft draft, CampaignStep step, IGameRules rules, SettingLibrary library)
    {
        var upTo = draft with { Steps = [.. draft.Steps.Where(s => s.Step <= step)] };
        var before = upTo with { Steps = [.. upTo.Steps.Where(s => s.Step < step)] };
        var campaign = Assemble(upTo, rules, library);
        if (campaign is null)
            return ["The concept comes first."];
        var known = Assemble(before, rules, library) is { } earlier ? Errors(earlier, rules, library).ToHashSet(StringComparer.Ordinal) : [];
        return [.. Errors(campaign, rules, library).Where(e => !known.Contains(e)).Concat(Expected(campaign, step, rules, library)).Distinct()];
    }

    private static IReadOnlyList<string> Errors(CampaignDefinition campaign, IGameRules rules, SettingLibrary library) =>
        campaign.Validate(library.Worlds.FirstOrDefault(w => w.Id == campaign.World), id => library.Adventures.FirstOrDefault(a => a.Id == id), rules);

    /// <summary>What a step must bring, on top of being valid.</summary>
    private static IEnumerable<string> Expected(CampaignDefinition campaign, CampaignStep step, IGameRules rules, SettingLibrary library)
    {
        var l = campaign.Language ?? Language.English;
        switch (step)
        {
            case CampaignStep.Concept when library.Campaigns.Any(c => c.Supports(l) && TextKeys.Normalize(c.Title[l]) == TextKeys.Normalize(campaign.Title[l])):
                yield return $"Another campaign is already titled \"{campaign.Title[l]}\": choose another title.";
                break;
            case CampaignStep.Concept when new[] { campaign.OpenWorld?.Hub, campaign.OpenWorld?.Guild, campaign.Start }.OfType<string>().Distinct()
                .Where(id => new ResolvedSetting(library.FindWorld(campaign.World), campaign).FindLocation(id) is null).ToList() is { Count: > 0 } missing:
                yield return $"{string.Join(", ", missing.Select(id => $"\"{id}\""))}: not in the world. Write each one in full in \"locations\" with this id (the town with \"kind\": \"settlement\", the others with the town as \"parent\"), or take a place of the world by its id.";
                break;
            case CampaignStep.Powers when campaign.Factions.Count == 0:
                yield return "The campaign needs at least one faction.";
                break;
            case CampaignStep.Standings when campaign.Standings.Count == 0:
                yield return "The campaign needs at least one standing.";
                break;
            case CampaignStep.Goals:
                if (campaign.Goals.Count(g => g.Final) != 1)
                    yield return "The campaign needs exactly one \"final\" goal.";
                else if (campaign.Goals.Single(g => g.Final).Epilogue is null)
                    yield return "The final goal needs an \"epilogue\".";
                break;
            case CampaignStep.Quests:
                if (rules.Quests?.Tailored is not null && campaign.OpenWorld!.Generic!.Briefs.Count is < LeastBriefs and var written)
                    yield return $"The campaign needs at least {LeastBriefs} quests of its own in \"briefs\" ({written} written).";
                foreach (var problem in CampaignCoherence.Problems(campaign))
                    yield return problem;
                break;
        }
    }

    /// <summary>What the player may read of a step the model wrote: nothing that play is there to reveal.</summary>
    public static IReadOnlyList<LocalizedText> Outline(CampaignDefinition campaign, CampaignStep step, ResolvedSetting setting)
    {
        var l = campaign.Language ?? Language.English;
        LocalizedText Line(string fr, string en) => new(fr, en);
        switch (step)
        {
            case CampaignStep.Concept:
                var hub = setting.FindLocation(campaign.OpenWorld!.Hub)?.Name[l] ?? campaign.OpenWorld.Hub;
                return [LocalizedText.Invariant(campaign.Title[l]), LocalizedText.Invariant(campaign.Summary[l]),
                    Line($"Port d'attache : {hub} — niveau {campaign.Level}, groupe de {campaign.PartySize}", $"Home base: {hub} — level {campaign.Level}, party of {campaign.PartySize}")];
            case CampaignStep.Powers:
                int threats = campaign.Factions.Count(f => f.Threat is not null);
                return [Line($"Factions : {campaign.Factions.Count}, dont {threats} qui avancent leurs pions sans vous.", $"Factions: {campaign.Factions.Count}, {threats} of them moving on without you.")];
            case CampaignStep.Standings:
                return [.. campaign.Standings.Select(s => LocalizedText.Invariant($"{s.Name[l]}: {string.Join(" → ", s.Levels.Select(v => v.Name[l]))}"))];
            case CampaignStep.Goals:
                int hidden = campaign.Goals.Count(g => g.Hidden);
                return [.. campaign.Goals.Where(g => !g.Hidden).Select(g => LocalizedText.Invariant($"{(g.Final ? "★ " : "")}{g.Title[l]} — {g.Summary[l]}")),
                    .. hidden > 0 ? new[] { Line($"Buts encore cachés : {hidden}", $"Goals still hidden: {hidden}") } : []];
            case CampaignStep.Companions:
                return [campaign.FirstCompanion switch
                {
                    { From: FirstCompanionFrom.Start, Npc: { } id } when setting.FindNpc(id) is { } npc => Line($"Dès le départ : {npc.Name[l]}", $"From the start: {npc.Name[l]}"),
                    { From: FirstCompanionFrom.Nobody } => Line("Personne ne vous attend.", "Nobody is waiting for you."),
                    var first => Line($"Quelqu'un croisera votre route au cours des {first?.Within ?? FirstCompanion.DefaultWithin} premières aventures.",
                        $"Someone will cross your path within the first {first?.Within ?? FirstCompanion.DefaultWithin} adventures."),
                }];
            case CampaignStep.Events:
                return [Line($"Événements : {campaign.Events.Count}, dont {campaign.Events.Count(e => e.Imposes)} qui imposent une quête.",
                    $"Events: {campaign.Events.Count}, {campaign.Events.Count(e => e.Imposes)} of them imposing a quest.")];
            default:
                var (own, frames) = (campaign.OpenWorld!.Generic?.Briefs.Count ?? 0, campaign.OpenWorld.Generic?.Frames.Count ?? 0);
                return [Line($"Quêtes propres à la campagne : {own}, chacune écrite en entier quand vous la prendrez ; quêtes génériques qui reviennent : {frames}.",
                    $"Quests of the campaign's own: {own}, each written in full once you take it; generic quests that come back: {frames}.")];
        }
    }
}

/// <summary>What makes the state of the world of a campaign mean something: every standing moves and matters, the final goal can be reached.</summary>
public static class CampaignCoherence
{
    /// <summary>Problems (developer-facing, in English, sent back to the author model).</summary>
    public static IReadOnlyList<string> Problems(CampaignDefinition campaign)
    {
        var problems = new List<string>();
        var generic = campaign.OpenWorld?.Generic?.Frames ?? [];
        var briefs = campaign.OpenWorld?.Generic?.Briefs ?? [];
        // Quests and events that come once, then those that come again as long as the game lasts.
        List<WorldEffect> once =
        [
            .. campaign.QuestRules.SelectMany(r => r.OnSuccess.Concat(r.OnFailure)),
            .. briefs.SelectMany(b => b.OnSuccess.Concat(b.OnFailure)),
            .. campaign.Goals.SelectMany(g => g.OnReached),
            .. campaign.StateRules.SelectMany(r => r.OnGained.Concat(r.OnLost)),
            .. campaign.Events.Where(e => e.RepeatDays is null).SelectMany(Effects),
            .. campaign.Factions.Where(f => f.Threat is { Repeats: false }).SelectMany(f => f.Threat!.Effects).SelectMany(e => e.Effects),
        ];
        List<WorldEffect> again =
        [
            .. generic.SelectMany(g => g.OnSuccess.Concat(g.OnFailure)),
            .. campaign.Events.Where(e => e.RepeatDays is not null).SelectMany(Effects),
            .. campaign.Factions.Where(f => f.Threat is { Repeats: true }).SelectMany(f => f.Threat!.Effects).SelectMany(e => e.Effects),
        ];
        var read = campaign.Conditions().ToList();
        foreach (var standing in campaign.Standings)
        {
            if (!once.Concat(again).Any(e => e.Standing == standing.Id && e.Add > 0))
                problems.Add($"Nothing raises the standing \"{standing.Id}\": give it a source (the \"onSuccess\" of a brief or of a generic frame, an event's \"effects\").");
            if (!read.Any(c => c.Standing == standing.Id) && !campaign.Factions.Any(f => f.Threat?.DrivenBy == standing.Id))
                problems.Add($"Nothing depends on the standing \"{standing.Id}\": give it a consequence, in a field the engine reads and not in a text: add {{ \"standing\": \"{standing.Id}\", \"min\": {standing.Levels.Skip(1).FirstOrDefault()?.At ?? 1} }} to the \"when\" list of one of the \"briefs\" or \"frames\", which is then posted only from that level on.");
        }
        // A quest that waits for another: the first ones must wait for none.
        var played = campaign.Briefs().Select(b => b.Id).Except(briefs.Select(b => b.Brief?.Id)).Concat(campaign.AllAdventures()).ToHashSet();
        var waiting = briefs.Where(b => b.Brief is not null).ToList();
        while (waiting.RemoveAll(b => b.When.All(c => c.Quest is null || !c.Failed && !c.Done || played.Contains(c.Quest)) && played.Add(b.Brief!.Id)) > 0) { }
        foreach (var never in waiting)
            problems.Add($"The brief \"{never.Brief!.Id}\" is never posted: the quests its \"when\" names wait for one another.");
        // Whatever befell the hero, the final goal must stay possible: what it asks for, setbacks included, must be within reach.
        foreach (var condition in campaign.Goals.Where(g => g.Final).SelectMany(g => g.When.Concat(g.Setbacks.SelectMany(s => s.Require))))
        {
            if ((condition.Standing ?? condition.Faction) is not { } subject || condition.Min is not > 0)
                continue;
            bool Raises(WorldEffect e) => e.Add > 0 && (condition.Standing is not null ? e.Standing == subject : e.Faction == subject);
            if (!again.Any(Raises) && once.Where(Raises).Sum(e => e.Add) is var most && most < condition.Min)
                problems.Add($"The final goal asks for \"{subject}\" at {condition.Min}, but the campaign can only raise it by {most}: raise it more in the \"onSuccess\" of the \"briefs\", or from a generic frame's, which comes back.");
        }
        return problems;
    }

    private static IEnumerable<WorldEffect> Effects(SettingEvent written) =>
        written.Steps.SelectMany(s => s.Outcomes).SelectMany(o => (o.Effects ?? []).Concat(o.Generic?.OnSuccess ?? []).Concat(o.Generic?.OnFailure ?? []));
}

/// <summary>The drafts of one player for one rule system.</summary>
public sealed class CampaignDrafts(IDocumentStore store)
{
    /// <summary>Drafts kept at once.</summary>
    public const int Most = 10;

    public IReadOnlyList<CampaignDraft> List() => [.. store.List(Collections.Drafts).OrderByDescending(d => d.Updated).Select(d => Read(d.Id)).OfType<CampaignDraft>()];

    /// <exception cref="LocalizedException">Unknown draft.</exception>
    public CampaignDraft Find(string id) => Read(id) ?? throw new LocalizedException($"Brouillon inconnu : « {id} ».", $"Unknown draft: \"{id}\".");

    private CampaignDraft? Read(string id) => store.Read(Collections.Drafts, id) is { } json && JsonSerializer.Deserialize<CampaignDraft>(json, Adventure.PlayerJsonOptions) is { } draft
        ? draft with { Steps = [.. draft.Steps.Select(WithoutQuests)] } : null;

    /// <summary>The events of a draft begun before the quests had a step of their own (2026-12-31) held them: they are to be written again, there.</summary>
    private static DraftStep WithoutQuests(DraftStep step)
    {
        if (step.Step != CampaignStep.Events || JsonNode.Parse(step.Json) is not JsonObject events)
            return step;
        bool older = events.Remove("frames") | events.Remove("questRules");
        return older ? step with { Json = events.ToJsonString(Adventure.PlayerJsonOptions) } : step;
    }

    /// <exception cref="LocalizedException">The world is unknown or in another language; too many drafts.</exception>
    public CampaignDraft Create(string world, Language language, SettingLibrary library)
    {
        var played = library.FindWorld(world);
        if (!played.Supports(language))
            throw new LocalizedException($"« {played.Title[language]} » n'est pas écrit dans cette langue.", $"\"{played.Title[language]}\" is not written in this language.");
        var ids = store.List(Collections.Drafts).Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        if (ids.Count >= Most)
            throw new LocalizedException($"{Most} brouillons au plus : terminez-en ou supprimez-en un.", $"At most {Most} drafts: finish or delete one.");
        var draft = new CampaignDraft { Id = Enumerable.Range(1, Most + 1).Select(n => $"draft-{n}").First(i => !ids.Contains(i)), Language = language, World = world };
        Save(draft);
        return draft;
    }

    public void Save(CampaignDraft draft) => store.Write(Collections.Drafts, draft.Id, JsonSerializer.Serialize(draft, Adventure.PlayerJsonOptions));

    public void Delete(string id) => store.Delete(Collections.Drafts, id);
}
