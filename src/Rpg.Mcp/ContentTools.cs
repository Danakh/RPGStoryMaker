using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Localization;

namespace Rpg.Mcp;

/// <summary>
/// MCP tools to write worlds, campaigns and adventures with a chatbot that can call tools (Claude Desktop, Claude Code…):
/// the same functions as the copy-and-paste flow (<see cref="ContentAuthoring"/>, <see cref="SettingLibrary"/>). Writing is
/// limited to the player's own content; nothing touches games or the system's content, and nothing is deleted.
/// The library is read again on every call, so files changed meanwhile are seen.
/// </summary>
public sealed class ContentTools(IGameRules rules, string systemSavesDirectory)
{
    private static readonly JsonSerializerOptions Output = new(Adventure.PlayerJsonOptions) { WriteIndented = false };

    private SettingLibrary Library => new(rules, systemSavesDirectory);

    [McpServerTool(Name = "content_guide", Title = "Guide", ReadOnly = true, Idempotent = true)]
    [Description("Call this first. Complete instructions to write a world, a campaign or an adventure for this solo roleplaying game: what it is, the rules, the rule system's creatures and rolls, the JSON schema and an example. Follow them, then check your file with validate_content.")]
    public string ContentGuide(
        [Description("\"world\", \"campaign\" or \"adventure\".")] string kind,
        [Description("Language of the content: \"fr\" or \"en\". Every text of the content is written in it.")] string language,
        [Description("The user's wishes, in their words (theme, tone, size…).")] string? request = null,
        [Description("Id of the world: required for a campaign, optional for an adventure (its places are reused). See list_content.")] string? world = null,
        [Description("Id of a campaign an adventure belongs to (optional).")] string? campaign = null,
        [Description("Include a complete example of the format (longer).")] bool example = true,
        [Description("Id of an existing content of this kind to change (\"add five villages to this region\", \"flesh out this NPC\") instead of writing a new one: the guide holds it; send it back complete. The user's own keeps its id; the game's own needs a new id.")] string? revise = null) =>
        Run(() => ContentAuthoring.Prompt(new AuthoringRequest(Kind(kind), Language(language), request, world, campaign, example, revise), rules, Library));

    [McpServerTool(Name = "list_content", Title = "List content", ReadOnly = true, Idempotent = true)]
    [Description("Lists the worlds, campaigns and adventures available: the game's own (bilingual) and the user's (one language). Use the ids with get_content, or to refer to a world from a campaign.")]
    public string ListContent([Description("Only this kind: \"world\", \"campaign\" or \"adventure\"; all when omitted.")] string? kind = null) => Run(() =>
    {
        var only = kind is { Length: > 0 } ? Kind(kind) : (ContentKind?)null;
        var library = Library;
        var player = library.PlayerContent.Select(c => (c.Kind, c.Id)).ToHashSet();
        var items = new JsonArray();
        void Add(ContentKind itemKind, string id, LocalizedText title, LocalizedText summary, Language? itemLanguage)
        {
            if (only is { } wanted && wanted != itemKind)
                return;
            var shown = itemLanguage ?? Localization.Language.English;
            items.Add(new JsonObject
            {
                ["kind"] = itemKind.ToString().ToLowerInvariant(),
                ["id"] = id,
                ["title"] = title[shown],
                ["summary"] = summary[shown],
                ["languages"] = itemLanguage is { } one ? one.Code() : "fr+en",
                ["owner"] = player.Contains((itemKind, id)) ? "user" : "game",
            });
        }
        foreach (var world in library.Worlds)
            Add(ContentKind.World, world.Id, world.Title, world.Summary, world.Language);
        foreach (var campaign in library.Campaigns)
            Add(ContentKind.Campaign, campaign.Id, campaign.Title, campaign.Summary, campaign.Language);
        foreach (var adventure in library.Adventures)
            Add(ContentKind.Adventure, adventure.Id, adventure.Title, adventure.Summary, adventure.Language);
        return items.ToJsonString(Output);
    });

    [McpServerTool(Name = "get_content", Title = "Read content", ReadOnly = true, Idempotent = true)]
    [Description("The complete JSON of a world, campaign or adventure (see list_content), in one language: to build on it (a campaign in a world, an adventure in a world) or to revise the user's own content before saving it again.")]
    public string GetContent(
        [Description("\"world\", \"campaign\" or \"adventure\".")] string kind,
        [Description("Its id.")] string id,
        [Description("\"fr\" or \"en\". The user's content exists only in its own language.")] string language) => Run(() =>
    {
        var library = Library;
        var wanted = Language(language);
        object content = Kind(kind) switch
        {
            ContentKind.World => library.FindWorld(id),
            ContentKind.Campaign => library.FindCampaign(id),
            _ => library.FindAdventure(id),
        };
        var written = content switch { SettingLayer layer => layer.Language, Adventure adventure => adventure.Language, _ => null };
        if (written is { } only && only != wanted)
            throw new McpException($"\"{id}\" exists only in \"{only.Code()}\".");
        var node = ContentAuthoring.ToLanguage(JsonSerializer.SerializeToNode(content, content.GetType(), Adventure.JsonOptions)!, wanted);
        node["language"] = wanted.Code();
        return node.ToJsonString(Adventure.PlayerJsonOptions);
    });

    [McpServerTool(Name = "validate_content", Title = "Check content", ReadOnly = true, Idempotent = true)]
    [Description("Checks a world, campaign or adventure with the game engine, without saving it. Returns \"valid\" and the list of \"errors\" to fix; call it again after fixing them, until it is valid.")]
    public string ValidateContent(
        [Description("The complete JSON of the content.")] string content,
        [Description("Its language: \"fr\" or \"en\".")] string language,
        [Description("\"world\", \"campaign\" or \"adventure\"; guessed from the content when omitted.")] string? kind = null) =>
        Run(() => Report(Import(content, language, kind), saved: false));

    [McpServerTool(Name = "save_content", Title = "Save content", Destructive = true, Idempotent = true)]
    [Description("Saves a valid world, campaign or adventure into the user's content (it replaces the user's own content with the same id; the game's content cannot be replaced). Only when the user wants it saved. Returns the errors instead when it is not valid.")]
    public string SaveContent(
        [Description("The complete JSON of the content.")] string content,
        [Description("Its language: \"fr\" or \"en\".")] string language,
        [Description("\"world\", \"campaign\" or \"adventure\"; guessed from the content when omitted.")] string? kind = null) => Run(() =>
    {
        var import = Import(content, language, kind);
        if (import.IsValid)
            ContentAuthoring.Save(import, Library);
        return Report(import, saved: import.IsValid);
    });

    private ContentImport Import(string content, string language, string? kind)
    {
        var contentKind = kind is { Length: > 0 } ? Kind(kind) : ContentAuthoring.GuessKind(content) ?? ContentKind.World;
        return ContentAuthoring.Import(contentKind, content, Language(language), rules, Library);
    }

    private static string Report(ContentImport import, bool saved) => new JsonObject
    {
        ["valid"] = import.IsValid,
        ["saved"] = saved,
        ["kind"] = import.Kind.ToString().ToLowerInvariant(),
        ["id"] = import.Id,
        ["title"] = import.Title,
        ["summary"] = import.Summary?[import.Language],
        ["replaces"] = import.Replaces,
        ["changes"] = new JsonArray([.. import.Changes.Select(c => (JsonNode)JsonValue.Create(c.English))]),
        ["errors"] = new JsonArray([.. import.Errors.Select(e => (JsonNode)JsonValue.Create(e))]),
    }.ToJsonString(Output);

    private static ContentKind Kind(string text) => ContentKinds.TryParse(text, out var kind)
        ? kind
        : throw new McpException($"Unknown kind \"{text}\": use \"world\", \"campaign\" or \"adventure\".");

    private static Language Language(string text) => Languages.TryParse(text, out var language)
        ? language
        : throw new McpException($"Unknown language \"{text}\": use \"fr\" or \"en\".");

    /// <summary>Errors meant for the user reach the chatbot (in English); others stay generic.</summary>
    private static string Run(Func<string> action)
    {
        try
        {
            return action();
        }
        catch (LocalizedException ex)
        {
            throw new McpException(ex.Text.English, ex);
        }
    }
}
