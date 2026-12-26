using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>
/// A file to exchange the player's content between installations: worlds, campaigns and adventures of one rule system,
/// as players write them (one language, texts as plain strings). A campaign can travel without its world (the other
/// player already has it): its <see cref="CampaignDefinition.WorldVersion"/> tells which version it expects.
/// </summary>
public sealed record ContentPackage
{
    public const string FormatName = "rpg-content";
    public const int CurrentFormatVersion = 1;

    /// <summary>Always <see cref="FormatName"/>: tells a package from a single content file.</summary>
    public string Format { get; init; } = FormatName;
    public int FormatVersion { get; init; } = CurrentFormatVersion;
    /// <summary>Id of the rule system (<see cref="Rpg.Core.Systems.IRuleSystem.Id"/>).</summary>
    public required string System { get; init; }
    public IReadOnlyList<WorldDefinition> Worlds { get; init; } = [];
    public IReadOnlyList<CampaignDefinition> Campaigns { get; init; } = [];
    public IReadOnlyList<Adventure> Adventures { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public int Count => Worlds.Count + Campaigns.Count + Adventures.Count;

    public string ToJson() => JsonSerializer.Serialize(this, Adventure.PlayerJsonOptions);
}

/// <summary>A package read by <see cref="ContentPackages.Import"/>: each piece of content checked, in the order it would be saved.</summary>
public sealed class ContentPackageImport
{
    /// <summary>Worlds first, then adventures, then campaigns (each may refer to the ones before).</summary>
    public required IReadOnlyList<ContentImport> Items { get; init; }
    /// <summary>Problems with the file itself (not JSON, another rule system, a newer format…).</summary>
    public required IReadOnlyList<LocalizedText> Errors { get; init; }

    /// <summary>Everything can be saved: nothing is saved otherwise.</summary>
    public bool IsValid => Errors.Count == 0 && Items.Count > 0 && Items.All(i => i.IsValid);
}

public static class ContentPackages
{
    /// <summary>
    /// A piece of the player's content to give to someone else: a world; a campaign with the player's adventures it
    /// lists (its open world's quests included) (the game's adventures are in every installation) and, with <paramref name="withWorld"/>, its world when it
    /// is the player's; an adventure, with its world likewise.
    /// </summary>
    /// <exception cref="LocalizedException">Unknown content, or the game's own (it is not exported).</exception>
    public static ContentPackage Export(SettingLibrary library, string systemId, ContentKind kind, string id, bool withWorld = false)
    {
        if (!library.IsPlayerContent(kind, id))
            throw new LocalizedException(
                $"Aucun contenu à vous de type {ContentKinds.Name(kind).French} avec l'id « {id} » (le contenu du jeu n'a pas à être exporté : il est livré avec le jeu).",
                $"No {ContentKinds.Name(kind).English} of yours with the id \"{id}\" (the game's own content needs no export: it ships with the game).");
        WorldDefinition? World(string? worldId) =>
            withWorld && worldId is not null && library.IsPlayerContent(ContentKind.World, worldId) ? library.Worlds.First(w => w.Id == worldId) : null;
        switch (kind)
        {
            case ContentKind.World:
                return new ContentPackage { System = systemId, Worlds = [library.Worlds.First(w => w.Id == id)] };
            case ContentKind.Campaign:
            {
                var campaign = library.Campaigns.First(c => c.Id == id);
                return new ContentPackage
                {
                    System = systemId,
                    Worlds = World(campaign.World) is { } world ? [world] : [],
                    Campaigns = [campaign],
                    Adventures = [.. campaign.AllAdventures().Distinct()
                        .Where(a => library.IsPlayerContent(ContentKind.Adventure, a))
                        .Select(a => library.Adventures.First(x => x.Id == a))],
                };
            }
            default:
            {
                var adventure = library.Adventures.First(a => a.Id == id);
                return new ContentPackage { System = systemId, Worlds = World(adventure.World) is { } world ? [world] : [], Adventures = [adventure] };
            }
        }
    }

    /// <summary>All of the player's content of the rule system.</summary>
    public static ContentPackage ExportAll(SettingLibrary library, string systemId) => new()
    {
        System = systemId,
        Worlds = [.. library.Worlds.Where(w => library.IsPlayerContent(ContentKind.World, w.Id))],
        Campaigns = [.. library.Campaigns.Where(c => library.IsPlayerContent(ContentKind.Campaign, c.Id))],
        Adventures = [.. library.Adventures.Where(a => library.IsPlayerContent(ContentKind.Adventure, a.Id))],
    };

    /// <summary>The text is a package (its "format" is <see cref="ContentPackage.FormatName"/>), not a single content.</summary>
    public static bool IsPackage(string text)
    {
        try
        {
            return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) is JsonObject root
                && root.ContainsKey("format");
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Name of the file of an exported content: its id, then its version ("val-de-veyre-v1.2.json").</summary>
    public static string FileName(ContentPackage package, ContentKind kind, string id)
    {
        var version = kind switch
        {
            ContentKind.World => package.Worlds.FirstOrDefault(w => w.Id == id)?.Version,
            ContentKind.Campaign => package.Campaigns.FirstOrDefault(c => c.Id == id)?.Version,
            _ => null,
        };
        return id + (version is null ? "" : "-v" + version) + ".json";
    }

    /// <summary>
    /// Reads a package (or a single content file, as saved in the player's directories) and checks every piece of
    /// content as if the ones before it were saved: a campaign may come with its world and adventures, or rely on the
    /// ones installed. Nothing is saved (<see cref="Save"/>).
    /// </summary>
    /// <param name="language">For content that does not declare its language.</param>
    public static ContentPackageImport Import(string text, string systemId, Language language, IGameRules rules, SettingLibrary library)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
                ?? throw new JsonException("not an object");
        }
        catch (JsonException ex)
        {
            return Failed(new($"Ce fichier n'est pas un fichier de contenu JSON valide ({ex.Message}).", $"This file is not a valid JSON content file ({ex.Message})."));
        }

        var entries = new List<(ContentKind Kind, JsonNode Node)>();
        if (root.ContainsKey("format"))
        {
            if (root["format"]?.GetValueKind() != JsonValueKind.String || root["format"]!.GetValue<string>() != ContentPackage.FormatName)
                return Failed(new($"Format de fichier inconnu (« {ContentPackage.FormatName} » attendu).", $"Unknown file format (\"{ContentPackage.FormatName}\" expected)."));
            if (root["formatVersion"] is JsonValue v && v.TryGetValue<int>(out var formatVersion) && formatVersion > ContentPackage.CurrentFormatVersion)
                return Failed(new("Ce fichier vient d'une version plus récente du jeu : mettez le jeu à jour pour l'importer.",
                    "This file comes from a newer version of the game: update the game to import it."));
            var system = root["system"]?.GetValueKind() == JsonValueKind.String ? root["system"]!.GetValue<string>() : null;
            if (system != systemId)
                return Failed(new($"Ce fichier est pour le système de règles « {system} », pas « {systemId} ».",
                    $"This file is for the rule system \"{system}\", not \"{systemId}\"."));
            foreach (var (property, kind) in new[] { ("worlds", ContentKind.World), ("adventures", ContentKind.Adventure), ("campaigns", ContentKind.Campaign) })
            {
                if (root[property] is JsonArray array)
                    entries.AddRange(array.OfType<JsonNode>().Select(n => (kind, n)));
            }
            var unknown = root.Select(p => p.Key).Except(["format", "formatVersion", "system", "worlds", "campaigns", "adventures"]).ToList();
            if (unknown.Count > 0)
                return Failed(new($"Propriétés inconnues dans le fichier : {string.Join(", ", unknown)}.", $"Unknown properties in the file: {string.Join(", ", unknown)}."));
        }
        else if (ContentAuthoring.GuessKind(text) is { } single)
            entries.Add((single, root));
        if (entries.Count == 0)
            return Failed(new("Ce fichier ne contient aucun monde, aucune campagne ni aucune aventure.", "This file holds no world, campaign or adventure."));

        var errors = new List<LocalizedText>();
        foreach (var group in entries.GroupBy(e => (e.Kind, Id: (e.Node as JsonObject)?["id"]?.ToString())).Where(g => g.Count() > 1 && g.Key.Id is not null))
            errors.Add(new($"{ContentKinds.Name(group.Key.Kind).French} « {group.Key.Id} » présent deux fois dans le fichier.",
                $"{ContentKinds.Name(group.Key.Kind).English} \"{group.Key.Id}\" twice in the file."));

        var preview = library.DryRun();
        var items = new List<ContentImport>();
        foreach (var (kind, node) in entries)
        {
            var itemLanguage = (node as JsonObject)?["language"] is JsonValue code && code.TryGetValue<string>(out var c) && Languages.TryParse(c, out var parsed)
                ? parsed : language;
            var import = ContentAuthoring.Import(kind, node.ToJsonString(), itemLanguage, rules, preview);
            if (import.IsValid)
                ContentAuthoring.Save(import, preview);
            items.Add(import);
        }
        return new ContentPackageImport { Items = items, Errors = errors };
    }

    /// <summary>Saves every piece of content of a valid package, in order.</summary>
    public static void Save(ContentPackageImport import, SettingLibrary library)
    {
        if (!import.IsValid)
            throw new LocalizedException("Ce fichier a des erreurs : rien n'a été importé.", "This file has errors: nothing was imported.");
        foreach (var item in import.Items)
            ContentAuthoring.Save(item, library);
    }

    private static ContentPackageImport Failed(LocalizedText error) => new() { Items = [], Errors = [error] };
}
