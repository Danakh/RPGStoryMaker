using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Game;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Hosting;

// Worlds, campaigns and adventures: lists, library views, the player's own content (authoring, import, export).
public sealed partial class GameHost
{
    private static void CheckContentSize(string? text)
    {
        if (text is { Length: > MaxContentLength })
            throw new LocalizedException($"Contenu trop long ({MaxContentLength:N0} caractères au plus).", $"Content too long ({MaxContentLength:N0} characters at most).");
    }

    private void CheckContentQuota(SettingLibrary library, int added)
    {
        if (added > 0 && library.PlayerContent.Count + added > Quotas.Contents)
            throw QuotaReached(Quotas.Contents, "mondes, campagnes et aventures", "worlds, campaigns and adventures");
    }

    /// <summary>The system's worlds, campaigns and adventures, then the player's own (in the system's saves directory).</summary>
    public SettingLibrary Library(string systemId) => new(Rules(systemId), Store(systemId));

    /// <summary>A title in a list, marked when the content is for adults (played only with the adult content option).</summary>
    private static string AdultMark(string title, bool adult) => adult ? $"{title} (18+)" : title;

    public IReadOnlyList<AdventureSummaryDto> Adventures(string systemId, Language l)
    {
        var library = Library(systemId);
        var campaigns = library.Campaigns;
        var inStory = campaigns.Where(c => c.OpenWorld is null).SelectMany(c => c.Adventures).ToHashSet();
        var openWorlds = campaigns.Where(c => c.OpenWorld is not null).SelectMany(c => c.AllAdventures().Select(a => (Adventure: a, c.World)))
            .GroupBy(a => a.Adventure).ToDictionary(g => g.Key, g => g.First().World);
        return library.Adventures
            .Select(a => new AdventureSummaryDto(a.Id, AdultMark(a.Title[l], a.Adult), a.Summary[l], a.Level, a.Scenes.Count, a.Language?.Code(), a.PartySize,
                a.World ?? openWorlds.GetValueOrDefault(a.Id), inStory.Contains(a.Id)))
            .ToList();
    }

    public IReadOnlyList<WorldSummaryDto> Worlds(string systemId, Language l) =>
        Library(systemId).Worlds
            .Select(w => new WorldSummaryDto(w.Id, AdultMark(w.Title[l], w.Adult), w.Summary[l], w.Language?.Code(), w.Locations.Count, w.Npcs.Count, w.Version))
            .ToList();

    public IReadOnlyList<CampaignSummaryDto> Campaigns(string systemId, Language l)
    {
        var library = Library(systemId);
        return library.Campaigns
            .Select(c => new CampaignSummaryDto(c.Id, AdultMark(c.Title[l], c.Adult), c.Summary[l], c.World, library.FindWorld(c.World).Title[l], c.Level, c.Language?.Code(),
                [.. c.Adventures.Select(a => library.FindAdventure(a).Title[l])], c.Version, c.WorldVersion, c.PartySize)
            {
                AdventureIds = c.Adventures,
                QuestIds = c.OpenWorld?.Quests ?? [],
                OpenWorld = c.OpenWorld is not null,
            })
            .ToList();
    }

    public WorldDetailDto World(string systemId, string id, Language l, bool spoilers) => ContentViews.World(Library(systemId), Rules(systemId), NpcPortraitsOf(systemId), id, l, spoilers);

    /// <summary>What a content may refer to, for the editor's lists: worlds, the places and NPCs of <paramref name="worldId"/>, creatures.</summary>
    public ContentReferencesDto ContentReferences(string systemId, string? worldId, Language l)
    {
        var library = Library(systemId);
        var rules = Rules(systemId);
        var world = worldId is { Length: > 0 } ? library.Worlds.FirstOrDefault(w => w.Id == worldId) : null;
        return new ContentReferencesDto(
            [.. library.Worlds.Select(w => new ContentReferenceDto(w.Id, w.Title[l]))],
            [.. (world?.Locations ?? []).Select(p => new ContentReferenceDto(p.Id, p.Name[l]))],
            [.. (world?.Npcs ?? []).Select(n => new ContentReferenceDto(n.Id, n.Name[l]))],
            [.. rules.Creatures.Select(c => new ContentReferenceDto(c, rules.DescribeCreature(c)[l]))]);
    }

    public CampaignDetailDto Campaign(string systemId, string id, Language l, bool spoilers) => ContentViews.Campaign(Library(systemId), Rules(systemId), NpcPortraitsOf(systemId), id, l, spoilers);

    public AdventureDetailDto Adventure(string systemId, string id, Language l, bool spoilers) => ContentViews.Adventure(Library(systemId), Rules(systemId), NpcPortraitsOf(systemId), id, l, spoilers);

    /// <summary>The system's glossary: its categories with their entries (no articles: one at a time through <see cref="GlossaryArticle"/>).</summary>
    public IReadOnlyList<GlossaryCategoryDto> Glossary(string systemId, Language l) =>
        Rules(systemId).Glossary
            .Select(c => new GlossaryCategoryDto(c.Id, c.Name[l],
                [.. c.Entries.Select(e => new GlossaryEntryDto(e.Id, e.Name[l], e.Summary[l], e.Group?[l], [.. (e.Tags ?? []).Select(t => t[l])]))]))
            .ToList();

    public GlossaryArticleDto GlossaryArticle(string systemId, string category, string id, Language l)
    {
        var article = Rules(systemId).GlossaryArticle(category, id)
            ?? throw new LocalizedException($"Entrée du glossaire inconnue : {category}/{id}.", $"Unknown glossary entry: {category}/{id}.");
        return new GlossaryArticleDto(category, id, article.Name[l], article.Subtitle[l], Entries(article.Facts, l, null), article.Description?[l],
            [.. article.Sections.Select(s => new GlossarySectionDto(s.Title[l], [.. s.Items.Select(i => new GlossaryItemDto(i.Name[l], i.Text[l]))]))]);
    }

    public PlayerContentListDto PlayerContent(string systemId, Language l)
    {
        var library = Library(systemId);
        return new PlayerContentListDto(
            [.. library.PlayerContent.Select(c => PlayerContentDto(library, c.Kind, c.Id, c.Title[l], c.Language))],
            library.Errors);
    }

    private static PlayerContentDto PlayerContentDto(SettingLibrary library, ContentKind kind, string id, string title, Language language)
    {
        var (version, world) = kind switch
        {
            ContentKind.World => (library.Worlds.First(w => w.Id == id).Version, null),
            ContentKind.Campaign => library.Campaigns.First(c => c.Id == id) is var c ? (c.Version, c.World) : default,
            _ => (null, library.Adventures.First(a => a.Id == id).World),
        };
        return new(kind.ToString().ToLowerInvariant(), id, title, language.Code(), version,
            world is not null && library.IsPlayerContent(ContentKind.World, world));
    }

    /// <summary>A piece of the player's content (with <paramref name="withWorld"/>: its world too, when it is the player's), or all of it: file name and JSON.</summary>
    public (string FileName, string Json) ExportContent(string systemId, string? kind, string? id, bool withWorld)
    {
        var library = Library(systemId);
        if (kind is null || id is null)
            return ($"{systemId}-content.json", ContentPackages.ExportAll(library, systemId).ToJson());
        var contentKind = Kind(kind);
        var package = ContentPackages.Export(library, systemId, contentKind, id, withWorld);
        return (ContentPackages.FileName(package, contentKind, id), package.ToJson());
    }

    /// <param name="save">Saves everything when every piece of content is valid (nothing otherwise).</param>
    public ContentPackageImportDto ImportPackage(string systemId, ContentPackageRequest request, Language l, bool save)
    {
        var library = Library(systemId);
        CheckContentSize(request.Text);
        var import = ContentPackages.Import(request.Text, systemId, ContentLanguage(request.Language, l), Rules(systemId), library);
        if (save && import.IsValid)
            CheckContentQuota(library, import.Items.Count(i => !i.Replaces));
        var saved = save && import.IsValid;
        if (saved)
            ContentPackages.Save(import, library);
        return new ContentPackageImportDto(import.IsValid, saved, [.. import.Errors.Select(e => e[l])], [.. import.Items.Select(i => ImportDto(i, saved, l))]);
    }

    public AuthoringPromptDto AuthoringPrompt(string systemId, AuthoringPromptRequest request, Language l) =>
        new(ContentAuthoring.Prompt(
            new AuthoringRequest(Kind(request.Kind), ContentLanguage(request.Language, l), request.Request, request.WorldId, request.CampaignId, request.Example, request.ReviseId),
            Rules(systemId), Library(systemId)));

    /// <param name="save">Saves the content when it is valid.</param>
    public ContentImportDto ImportContent(string systemId, ContentImportRequest request, Language l, bool save)
    {
        var library = Library(systemId);
        CheckContentSize(request.Text);
        var kind = request.Kind is { Length: > 0 } given ? Kind(given) : ContentAuthoring.GuessKind(request.Text) ?? ContentKind.World;
        var import = ContentAuthoring.Import(kind, request.Text, ContentLanguage(request.Language, l), Rules(systemId), library, request.CampaignId);
        if (save && import.IsValid)
            CheckContentQuota(library, (import.Replaces ? 0 : 1) + (import.Campaign is { } campaign && library.Campaigns.All(c => c.Id != campaign.Id) ? 1 : 0));
        var saved = save && import.IsValid;
        if (saved)
            ContentAuthoring.Save(import, library);
        return ImportDto(import, saved, l);
    }

    /// <summary>Adds an existing adventure to a campaign; the rule system's campaign is copied first. Returns the campaign changed.</summary>
    public ContentRefDto AddToCampaign(string systemId, string campaignId, CampaignAdventureRequest request, Language l)
    {
        var library = Library(systemId);
        if (!library.IsPlayerContent(ContentKind.Campaign, campaignId))
            CheckContentQuota(library, 1);
        var campaign = ContentAuthoring.AddToCampaign(campaignId, request.AdventureId, l, library);
        return new ContentRefDto(campaign.Id, campaign.Title[campaign.Language ?? l]);
    }

    /// <summary>The author model writes the content (errors sent back to it); nothing is saved.</summary>
    public async Task<ContentGenerationDto> GenerateContentAsync(string systemId, AuthoringPromptRequest request, Language l, CancellationToken ct)
    {
        var authoring = new AuthoringRequest(Kind(request.Kind), ContentLanguage(request.Language, l), request.Request, request.WorldId, request.CampaignId, request.Example, request.ReviseId);
        var generation = await ContentGenerator.GenerateAsync(models.For(ModelRole.Author), authoring, Rules(systemId), Library(systemId), cancellationToken: ct);
        return new ContentGenerationDto(generation.Text, generation.Attempts, ImportDto(generation.Import, saved: false, l));
    }

    private static ContentImportDto ImportDto(ContentImport import, bool saved, Language l) =>
        new(import.Kind.ToString().ToLowerInvariant(), import.IsValid, import.Id, import.Title, import.Errors, import.Correction, import.Replaces,
            import.Summary?[l], saved, [.. import.Changes.Select(c => c[l])], [.. import.Warnings.Select(w => w[l])],
            import.Campaign is { } campaign ? new ContentRefDto(campaign.Id, campaign.Title[import.Language]) : null);

    public void DeleteContent(string systemId, string kind, string id)
    {
        Library(systemId).Delete(Kind(kind), id);
        PortraitsOf(systemId).DeleteContent(Kind(kind), id);
    }

    /// <summary>JSON schema of a kind of content (texts as plain strings, the system's terrains listed), for the form editor.</summary>
    public string ContentSchema(string systemId, string kind) => ContentAuthoring.Schema(Kind(kind), Rules(systemId)).ToJsonString();

    /// <summary>One of the player's own pieces of content as written in its file.</summary>
    public ContentFileDto ContentFile(string systemId, string kind, string id)
    {
        var library = Library(systemId);
        var contentKind = Kind(kind);
        var entry = library.PlayerContent.FirstOrDefault(c => c.Kind == contentKind && c.Id == id);
        if (entry.Id is null)
            throw new LocalizedException($"Aucun contenu à vous avec l'id « {id} ».", $"No content of yours with the id \"{id}\".");
        object content = contentKind switch
        {
            ContentKind.World => library.FindWorld(id),
            ContentKind.Campaign => library.FindCampaign(id),
            _ => library.FindAdventure(id),
        };
        return new ContentFileDto(kind, id, entry.Language.Code(),
            System.Text.Json.JsonSerializer.Serialize(content, content.GetType(), Rpg.Game.Adventures.Adventure.PlayerJsonOptions));
    }

    private static ContentKind Kind(string text) => ContentKinds.TryParse(text, out var kind)
        ? kind
        : throw new LocalizedException($"Type de contenu inconnu : {text}.", $"Unknown content type: {text}.");

    private static Language ContentLanguage(string? text, Language fallback) =>
        text is null ? fallback
        : Languages.TryParse(text, out var parsed) ? parsed
        : throw new LocalizedException($"Langue inconnue : {text}.", $"Unknown language: {text}.");
}
