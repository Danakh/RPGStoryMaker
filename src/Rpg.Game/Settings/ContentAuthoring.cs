using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>The kinds of content a player can write (or have a chatbot write).</summary>
public enum ContentKind
{
    World,
    Campaign,
    Adventure,
}

public static class ContentKinds
{
    public static IReadOnlyList<ContentKind> All { get; } = Enum.GetValues<ContentKind>();

    public static LocalizedText Name(ContentKind kind) => kind switch
    {
        ContentKind.World => new("monde", "world"),
        ContentKind.Campaign => new("campagne", "campaign"),
        _ => new("aventure", "adventure"),
    };

    /// <summary>Accepts "world", "monde", "campaign", "campagne", "adventure", "aventure", "scenario"… (either language).</summary>
    public static bool TryParse(string? text, out ContentKind kind)
    {
        kind = default;
        var key = TextKeys.Normalize(text ?? "");
        foreach (var candidate in All)
        {
            if (key == TextKeys.Normalize(Name(candidate).French) || key == TextKeys.Normalize(Name(candidate).English) || key == candidate.ToString().ToLowerInvariant())
            {
                kind = candidate;
                return true;
            }
        }
        if (key is "scenario" or "scenarios")
        {
            kind = ContentKind.Adventure;
            return true;
        }
        return false;
    }

    public static Type TypeOf(ContentKind kind) => kind switch
    {
        ContentKind.World => typeof(WorldDefinition),
        ContentKind.Campaign => typeof(CampaignDefinition),
        _ => typeof(Adventure),
    };
}

/// <summary>What a player asks the chatbot for.</summary>
/// <param name="Request">The player's wishes ("a northern world, grim, three towns"); null: free.</param>
/// <param name="World">For a campaign (required) or an adventure (optional): the world it is played in.</param>
/// <param name="Campaign">For an adventure (optional): the campaign it belongs to (its world is used).</param>
/// <param name="Example">Include a real example of the format (the system's first content of this kind).</param>
/// <param name="Revise">
/// Id of an existing content of this kind to change rather than write from scratch ("add five villages to this region",
/// "flesh out this NPC"): the instructions hold it and ask for it back, complete. The player's own keeps its id (saving
/// replaces it); the game's own gets a new id (a variant). Its world is used when <paramref name="World"/> is not given.
/// </param>
public sealed record AuthoringRequest(ContentKind Kind, Language Language, string? Request = null, string? World = null, string? Campaign = null, bool Example = true,
    string? Revise = null);

/// <summary>A piece of content pasted back from a chatbot, checked by <see cref="ContentAuthoring.Import"/>.</summary>
public sealed class ContentImport
{
    public required ContentKind Kind { get; init; }
    public required Language Language { get; init; }
    /// <summary>The parsed content (<see cref="WorldDefinition"/>, <see cref="CampaignDefinition"/> or <see cref="Adventure"/>), null when it could not be read.</summary>
    public object? Content { get; init; }
    /// <summary>Problems found (developer-style English, also understood by the chatbot); empty when the content can be saved.</summary>
    public required IReadOnlyList<string> Errors { get; init; }
    /// <summary>A player's content with this id already exists: saving replaces it.</summary>
    public bool Replaces { get; init; }
    /// <summary>When it <see cref="Replaces"/> a content: what changed, one line per part (<see cref="ContentDiff"/>).</summary>
    public IReadOnlyList<LocalizedText> Changes { get; init; } = [];
    /// <summary>What does not prevent saving but deserves a look (a campaign written for another version of its world).</summary>
    public IReadOnlyList<LocalizedText> Warnings { get; init; } = [];
    /// <summary>For an adventure written for a campaign: the campaign with it (<see cref="ContentAuthoring.WithAdventure"/>), saved along.</summary>
    public CampaignDefinition? Campaign { get; init; }

    public bool IsValid => Content is not null && Errors.Count == 0;

    public string? Id => Content switch
    {
        SettingLayer layer => layer.Id,
        Adventure adventure => adventure.Id,
        _ => null,
    };

    public string? Title => Content switch
    {
        SettingLayer layer => layer.Title[Language],
        Adventure adventure => adventure.Title[Language],
        _ => null,
    };

    /// <summary>What the content holds, in one line ("12 places, 3 factions, 8 NPCs").</summary>
    public LocalizedText? Summary => Content switch
    {
        WorldDefinition w => LocalizedText.Create(l => l.Pick(
            $"{w.Locations.Count} lieux, {w.Factions.Count} factions, {w.Npcs.Count} PNJ, {w.Facts.Count} faits",
            $"{w.Locations.Count} places, {w.Factions.Count} factions, {w.Npcs.Count} NPCs, {w.Facts.Count} facts")),
        CampaignDefinition c => LocalizedText.Create(l => l.Pick(
            $"monde « {c.World} », niveau {c.Level}{(c.PartySize > 1 ? $", groupe de {c.PartySize}" : "")}, {c.AllAdventures().Count()} aventures, {c.Locations.Count} lieux et {c.Npcs.Count} PNJ propres",
            $"world \"{c.World}\", level {c.Level}{(c.PartySize > 1 ? $", party of {c.PartySize}" : "")}, {c.AllAdventures().Count()} adventures, {c.Locations.Count} places and {c.Npcs.Count} NPCs of its own")),
        Adventure a => LocalizedText.Create(l => l.Pick(
            $"niveau {a.Level}{(a.PartySize > 1 ? $", groupe de {a.PartySize}" : "")}, {a.Scenes.Count} scènes, {a.Npcs.Count} PNJ, {a.Scenes.Sum(s => s.Checks.Count)} tests prévus, {a.Scenes.Sum(s => s.Encounters.Count)} rencontres",
            $"level {a.Level}{(a.PartySize > 1 ? $", party of {a.PartySize}" : "")}, {a.Scenes.Count} scenes, {a.Npcs.Count} NPCs, {a.Scenes.Sum(s => s.Checks.Count)} planned checks, {a.Scenes.Sum(s => s.Encounters.Count)} encounters")),
        _ => null,
    };

    /// <summary>The message to paste back to the chatbot so that it fixes its file; null when valid.</summary>
    public string? Correction => IsValid ? null : ContentAuthoring.Correction(Language, Errors);
}

/// <summary>
/// Content written by a chatbot (ChatGPT, Claude.ai…, or a configured model): the complete instructions to give it
/// (<see cref="Prompt"/>: rules, the rule system's part, context, JSON schema, example) and the tolerant import of its answer
/// (<see cref="Import"/>: JSON found in the text, every check of the engine, a correction message to paste back).
/// </summary>
public static class ContentAuthoring
{
    /// <summary>Like <see cref="Adventure.PlayerJsonOptions"/>, but unknown properties are errors (a misspelled field must not be silently lost).</summary>
    public static JsonSerializerOptions ImportJsonOptions { get; } = new(Adventure.PlayerJsonOptions)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>
    /// JSON schema of a kind of content, as written by players (texts are plain strings); with <paramref name="rules"/>, the
    /// "terrain" fields of places and links list the rule system's terrains.
    /// </summary>
    public static JsonNode Schema(ContentKind kind, IGameRules? rules = null)
    {
        var schema = Schema(kind);
        if (rules is { Terrains.Count: > 0 })
            ListTerrains(schema, [.. rules.Terrains.Select(t => t.Id)]);
        return schema;
    }

    /// <summary>Every "terrain" property (a place's, a link's) takes one of <paramref name="terrains"/>, or nothing.</summary>
    private static void ListTerrains(JsonNode? node, IReadOnlyList<string> terrains)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["properties"] is JsonObject properties && properties["terrain"] is JsonObject terrain)
                {
                    var values = new JsonArray([.. terrains.Select(t => (JsonNode)JsonValue.Create(t))]);
                    values.Add(null);
                    terrain["enum"] = values;
                }
                foreach (var (_, child) in obj.ToList())
                    ListTerrains(child, terrains);
                break;
            case JsonArray array:
                foreach (var child in array.ToList())
                    ListTerrains(child, terrains);
                break;
        }
    }

    /// <summary>JSON schema of a kind of content, as written by players (texts are plain strings).</summary>
    public static JsonNode Schema(ContentKind kind) => SchemaOf(ContentKinds.TypeOf(kind));

    /// <summary>JSON schema of a part of the content (an adventure scene…), as written by players; terrains listed with <paramref name="rules"/>.</summary>
    public static JsonNode SchemaOf(Type type, IGameRules? rules)
    {
        var schema = SchemaOf(type);
        if (rules is { Terrains.Count: > 0 })
            ListTerrains(schema, [.. rules.Terrains.Select(t => t.Id)]);
        return schema;
    }

    /// <summary>
    /// A content or a schema without the maps drawn for the fights: they are long, and mean nothing to a model that writes something else.
    /// The one given is changed.
    /// </summary>
    internal static JsonNode WithoutMaps(JsonNode node)
    {
        switch (node)
        {
            case JsonObject obj:
                // Content: a map has its rows; a schema: the property describing it has them among its own.
                if (obj["map"] is JsonObject map && (map.ContainsKey("rows") || map["properties"] is JsonObject described && described.ContainsKey("rows")))
                    obj.Remove("map");
                foreach (var (_, child) in obj.ToList())
                    if (child is not null)
                        WithoutMaps(child);
                break;
            case JsonArray array:
                foreach (var child in array.OfType<JsonNode>())
                    WithoutMaps(child);
                break;
        }
        return node;
    }

    private static JsonNode SchemaOf(Type type)
    {
        var options = new JsonSerializerOptions(ImportJsonOptions) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        return Complete(options.GetJsonSchemaAsNode(type, new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (context, node) =>
            {
                var type = context.TypeInfo.Type;
                if (type == typeof(LocalizedText))
                    return new JsonObject { ["type"] = "string" };
                if (type == typeof(Language) || type == typeof(Language?))
                    return new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("fr", "en") };
                if (type == typeof(JsonElement) || type == typeof(JsonElement?))
                    return new JsonObject { ["type"] = "object" };
                if (type == typeof(TacticalMapDefinition) && node is JsonObject map && map["properties"]?["theme"] is JsonObject theme)
                    theme["enum"] = new JsonArray([.. Rpg.Tactics.MapThemes.All.Select(t => (JsonNode)JsonValue.Create(t))]);
                return node;
            },
        }), type, options);
    }

    /// <summary>
    /// Fills what the exporter leaves out (it skips the transformation for optional constructor parameters and for the items
    /// of text lists, leaving "true" or { "default": null }): texts become strings, planned rolls objects, by walking the
    /// schema along the .NET types.
    /// </summary>
    private static JsonNode Complete(JsonNode? node, Type type, JsonSerializerOptions options)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        var schema = node as JsonObject ?? [];
        bool optional = schema.ContainsKey("default") && schema["default"] is null;
        if (type == typeof(LocalizedText) || type == typeof(JsonElement))
        {
            if (!schema.ContainsKey("type"))
            {
                var name = type == typeof(LocalizedText) ? "string" : "object";
                schema["type"] = optional ? new JsonArray(name, "null") : name;
            }
            return schema;
        }
        if (type != typeof(string) && type.GetInterfaces().Append(type).FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>)) is { } enumerable)
        {
            schema["items"] = Complete(schema["items"], enumerable.GetGenericArguments()[0], options);
            return schema;
        }
        if (schema["properties"] is JsonObject properties)
        {
            foreach (var property in options.GetTypeInfo(type).Properties)
            {
                if (properties.ContainsKey(property.Name))
                    properties[property.Name] = Complete(properties[property.Name]?.DeepClone(), property.PropertyType, options);
            }
        }
        return schema;
    }

    /// <summary>The complete instructions for a chatbot, in the request's language.</summary>
    /// <exception cref="LocalizedException">Unknown world or campaign; a campaign without a world.</exception>
    public static string Prompt(AuthoringRequest request, IGameRules rules, SettingLibrary library)
    {
        var l = request.Language;
        var kind = request.Kind;
        var revised = request.Revise is { Length: > 0 } reviseId ? Find(kind, reviseId, library) : null;
        var ownRevision = revised is not null && library.PlayerContent.Any(c => c.Kind == kind && c.Id == request.Revise);
        var revisedLanguage = revised switch { SettingLayer layer => layer.Language, Adventure adventure => adventure.Language, _ => null };
        if (revisedLanguage is { } other && other != l)
            throw new LocalizedException($"« {request.Revise} » est écrit dans une autre langue.", $"\"{request.Revise}\" is written in another language.");
        var campaign = request.Campaign is { Length: > 0 } campaignId ? library.FindCampaign(campaignId) : null;
        var worldOfRevised = revised switch { CampaignDefinition c => c.World, Adventure a => a.World, _ => null };
        var world = request.World is { Length: > 0 } worldId ? library.FindWorld(worldId)
            : campaign is not null ? library.FindWorld(campaign.World)
            : worldOfRevised is not null ? library.FindWorld(worldOfRevised)
            : null;
        if (kind == ContentKind.Campaign && world is null)
            throw new LocalizedException("Une campagne se joue dans un monde : choisissez-le.", "A campaign is played in a world: choose it.");
        foreach (var unsupported in new SettingLayer?[] { world, campaign }.OfType<SettingLayer>().Where(c => !c.Supports(l)))
            throw new LocalizedException(
                $"« {unsupported.Title[l]} » n'est pas écrit dans cette langue.", $"\"{unsupported.Title[l]}\" is not written in this language.");

        var name = ContentKinds.Name(kind)[l];
        var sb = new StringBuilder();
        sb.AppendLine(revised is null
            ? l.Pick(
                $"Tu écris du contenu pour un jeu de rôle en solo : un moteur de règles ({rules.Name[l]}) arbitre tout ce qui est mécanique et une IA joue le maître du jeu (MJ) en s'appuyant sur ce contenu. Écris {Article(kind, l)}{name} au format JSON décrit ci-dessous. Le moteur vérifiera ton fichier et te renverra les erreurs éventuelles à corriger.",
                $"You write content for a solo roleplaying game: a rules engine ({rules.Name[l]}) arbitrates everything mechanical and an AI plays the game master (GM) relying on this content. Write {Article(kind, l)}{name} in the JSON format described below. The engine will check your file and send you back any errors to fix.")
            : l.Pick(
                $"Tu modifies du contenu pour un jeu de rôle en solo : un moteur de règles ({rules.Name[l]}) arbitre tout ce qui est mécanique et une IA joue le maître du jeu (MJ) en s'appuyant sur ce contenu. Modifie {Article(kind, l)}{name} existant{(kind == ContentKind.World ? "" : "e")} (plus bas) selon la demande du joueur, au format JSON décrit ci-dessous. Le moteur vérifiera ton fichier et te renverra les erreurs éventuelles à corriger.",
                $"You change content for a solo roleplaying game: a rules engine ({rules.Name[l]}) arbitrates everything mechanical and an AI plays the game master (GM) relying on this content. Change an existing {name} (below) as the player asks, in the JSON format described below. The engine will check your file and send you back any errors to fix."));

        sb.AppendLine();
        sb.AppendLine(revised is null ? l.Pick("## Demande du joueur", "## The player's request") : l.Pick("## Modification demandée", "## The change requested"));
        sb.AppendLine(string.IsNullOrWhiteSpace(request.Request)
            ? revised is null
                ? l.Pick("Libre : propose quelque chose d'original et jouable.", "Free: suggest something original and playable.")
                : l.Pick("Complète et enrichis ce contenu là où il est mince (descriptions, secrets, liens, PNJ), sans changer ce qui existe.", "Complete and enrich this content where it is thin (descriptions, secrets, ties, NPCs), without changing what exists.")
            : request.Request.Trim());

        sb.AppendLine();
        sb.AppendLine(l.Pick($"## Ce qu'est {Article(kind, l)}{name}", $"## What {Article(kind, l)}{name} is"));
        sb.AppendLine(Description(kind, l));

        sb.AppendLine();
        sb.AppendLine(l.Pick("## Règles", "## Rules"));
        sb.AppendLine(Rules(kind, l));

        if (rules.AuthoringGuide[l] is { Length: > 0 } guide)
        {
            sb.AppendLine();
            sb.AppendLine(l.Pick("## Système de règles", "## Rule system"));
            sb.AppendLine(guide.TrimEnd());
        }

        if (world is not null && kind != ContentKind.World)
        {
            sb.AppendLine();
            sb.AppendLine(kind == ContentKind.Campaign
                ? l.Pick($"## Le monde de la campagne (\"world\": \"{world.Id}\")", $"## The campaign's world (\"world\": \"{world.Id}\")")
                : l.Pick($"## Le monde où se joue l'aventure (\"world\": \"{world.Id}\")", $"## The world the adventure is played in (\"world\": \"{world.Id}\")"));
            sb.AppendLine(kind == ContentKind.Campaign
                ? l.Pick(
                    "Réutilise ses ids pour y faire référence (lieu de départ, lieu ou faction d'un PNJ). Une entité de la campagne avec l'id d'une entité du monde la remplace : ne le fais que pour la changer vraiment."
                        + (world.Version is { } version ? $" Mets \"worldVersion\": \"{version}\" (la version du monde pour laquelle la campagne est écrite)." : ""),
                    "Reuse its ids to refer to it (starting place, an NPC's place or faction). A campaign entity with the id of a world entity replaces it: only do so to really change it."
                        + (world.Version is { } v ? $" Set \"worldVersion\": \"{v}\" (the version of the world the campaign is written for)." : ""))
                : l.Pick(
                    $"Mets \"world\": \"{world.Id}\" et fais référence au monde par ses ids au lieu de le recopier : une scène qui se passe dans un lieu du monde a \"place\" (id du lieu) au lieu de \"location\" (ses détails propres à la scène vont dans les notes) ; un PNJ du monde présent dans une scène est cité par son id dans les \"npcs\" de la scène, sans être redéfini dans les \"npcs\" de l'aventure (ni sous le même nom) ; un adversaire qui est un PNJ (du monde ou de l'aventure) porte \"npc\" (son id, \"count\" 1) : le combat le nomme et le moteur enregistre sa mort.",
                    $"Set \"world\": \"{world.Id}\" and refer to the world by its ids instead of copying it: a scene set in a place of the world has \"place\" (the place's id) instead of \"location\" (its scene-specific details go in the notes); a world NPC present in a scene is listed by id in the scene's \"npcs\", without being redefined in the adventure's \"npcs\" (nor under the same name); a foe that is an NPC (of the world or the adventure) has \"npc\" (its id, \"count\" 1): the fight names it and the engine records its death."));
            AppendJson(sb, ToLanguage(WithoutMaps(Serialize(world)), l));
            if (campaign is not null)
            {
                sb.AppendLine(l.Pick("La campagne :", "The campaign:"));
                AppendJson(sb, ToLanguage(WithoutMaps(Serialize(campaign)), l));
            }
        }

        if (kind == ContentKind.Campaign)
        {
            var adventures = library.Adventures.Where(a => a.Supports(l)).ToList();
            sb.AppendLine();
            sb.AppendLine(l.Pick("## Aventures disponibles (champ \"adventures\", dans l'ordre où elles se jouent)", "## Available adventures (\"adventures\" field, in the order they are played)"));
            if (adventures.Count == 0)
                sb.AppendLine(l.Pick("Aucune : laisse \"adventures\" vide (partie libre dans le monde).", "None: leave \"adventures\" empty (free play in the world)."));
            foreach (var adventure in adventures)
                sb.AppendLine(l.Pick($"- {adventure.Id} : {adventure.Title[l]} (niveau {adventure.Level}, groupe de {adventure.PartySize}) — {adventure.Summary[l]}", $"- {adventure.Id}: {adventure.Title[l]} (level {adventure.Level}, party of {adventure.PartySize}) — {adventure.Summary[l]}"));
        }

        if (revised is not null)
        {
            var id = request.Revise!;
            sb.AppendLine();
            sb.AppendLine(l.Pick($"## Contenu à modifier (\"{id}\")", $"## The content to change (\"{id}\")"));
            sb.AppendLine(l.Pick(
                "Renvoie-le complet avec la modification : garde tel quel tout ce que la demande ne touche pas (textes, valeurs, ordre), ne supprime rien qui ne soit demandé, garde les ids existants (d'autres contenus et des parties y renvoient), donne aux éléments nouveaux des ids nouveaux. "
                    + (ownRevision ? $"Garde l'id \"{id}\" : ton fichier remplacera celui-ci." : "C'est un contenu du jeu : donne au fichier un nouvel id et un titre qui le distingue de l'original (ce sera une variante, l'original reste)."),
                "Send it back complete with the change: keep as is everything the request does not touch (texts, values, order), remove nothing unless asked, keep the existing ids (other content and games refer to them), give new elements new ids. "
                    + (ownRevision ? $"Keep the id \"{id}\": your file will replace this one." : "It is the game's own content: give the file a new id and a title that tells it apart from the original (it will be a variant, the original stays).")));
            var node = ToLanguage(Serialize(revised), l);
            node["language"] = l.Code();
            AppendJson(sb, node);
        }

        sb.AppendLine();
        sb.AppendLine(l.Pick("## Format (schéma JSON)", "## Format (JSON schema)"));
        AppendJson(sb, Schema(kind), indented: false);

        if (revised is null && request.Example && Example(kind, rules) is { } example)
        {
            sb.AppendLine();
            sb.AppendLine(l.Pick(
                "## Exemple (contenu existant : ne le recopie pas, invente le tien avec d'autres ids)",
                "## Example (existing content: do not copy it, make up your own with other ids)"));
            var node = ToLanguage(WithoutMaps(example), l);
            node["language"] = l.Code();
            AppendJson(sb, node);
        }

        sb.AppendLine();
        sb.AppendLine(l.Pick(
            $"Réponds uniquement par le fichier complet, dans un seul bloc ```json, avec \"language\": \"{l.Code()}\".",
            $"Answer only with the complete file, in a single ```json block, with \"language\": \"{l.Code()}\"."));
        return sb.ToString();
    }

    /// <summary>
    /// What a model or a player wrote, read as <paramref name="type"/>. A field left empty ("epilogue": "") is one not written: small models fill in
    /// every field of the schema (Qwen4, 2026-12-31). A required one is then named by the error.
    /// </summary>
    internal static object? ReadWritten(string json, Type type)
    {
        var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        WithoutEmptyTexts(node);
        return node.Deserialize(type, ImportJsonOptions);
    }

    private static void WithoutEmptyTexts(JsonNode? node)
    {
        if (node is JsonArray items)
            foreach (var item in items)
                WithoutEmptyTexts(item);
        if (node is not JsonObject fields)
            return;
        foreach (var (name, value) in fields.ToList())
            if (value is JsonValue text && text.GetValueKind() == JsonValueKind.String && string.IsNullOrWhiteSpace(text.GetValue<string>()))
                fields.Remove(name);
            else
                WithoutEmptyTexts(value);
    }

    /// <summary>The error sent back for JSON that cannot be read, with where it is.</summary>
    internal static string Invalid(JsonException ex) =>
        $"Invalid JSON: {ex.Message}" + (ex.Path is { Length: > 0 } path && !ex.Message.Contains(path, StringComparison.Ordinal) ? $" (at {path})" : "");

    /// <summary>Reads and checks content pasted from a chatbot: the JSON is found in the text, then every check of the engine runs.</summary>
    /// <param name="campaign">For an adventure: id of the campaign it is added to, checked with it.</param>
    public static ContentImport Import(ContentKind kind, string text, Language language, IGameRules rules, SettingLibrary library, string? campaign = null)
    {
        if (ExtractJson(text) is not { } json)
            return Failed(kind, language, "No JSON object found: answer with the complete file in a single ```json block.");

        object? content;
        try
        {
            content = ReadWritten(json, ContentKinds.TypeOf(kind));
        }
        catch (JsonException ex)
        {
            return Failed(kind, language, Invalid(ex));
        }
        if (content is null)
            return Failed(kind, language, "Empty content.");

        var errors = new List<string>();
        var warnings = new List<LocalizedText>();
        Language? written = null;
        switch (content)
        {
            case WorldDefinition world:
                written = world.Language;
                content = world = world with { Language = language };
                errors.AddRange(world.Validate(rules));
                break;
            case CampaignDefinition definition:
                written = definition.Language;
                content = definition = definition with { Language = language };
                var campaignWorld = library.Worlds.FirstOrDefault(w => w.Id == definition.World);
                errors.AddRange(definition.Validate(campaignWorld, id => library.Adventures.FirstOrDefault(a => a.Id == id), rules));
                if (campaignWorld is not null && definition.WorldVersionWarning(campaignWorld) is { } warning)
                    warnings.Add(warning);
                break;
            case Adventure adventure:
                written = adventure.Language;
                content = adventure = adventure with { Language = language };
                errors.AddRange(adventure.Validate(rules, id => library.Worlds.FirstOrDefault(w => w.Id == id)));
                break;
        }
        if (written is { } other && other != language)
            errors.Insert(0, $"\"language\" must be \"{language.Code()}\" and every text written in that language, not \"{other.Code()}\".");

        var id = content switch { SettingLayer layer => layer.Id, Adventure adventure => adventure.Id, _ => "" };
        var (system, existing) = kind switch
        {
            ContentKind.World => (rules.Worlds.Select(w => w.Id), library.Worlds.Select(w => w.Id)),
            ContentKind.Campaign => (rules.Campaigns.Select(c => c.Id), library.Campaigns.Select(c => c.Id)),
            _ => (rules.Adventures.Select(a => a.Id), library.Adventures.Select(a => a.Id)),
        };
        if (system.Contains(id))
            errors.Add($"The id \"{id}\" is already used by the game's own content: choose another id.");
        var replaces = !system.Contains(id) && existing.Contains(id);
        var title = Title(content).Get(language);
        var others = kind switch
        {
            ContentKind.World => library.Worlds.Select(w => (w.Id, w.Language, w.Title)),
            ContentKind.Campaign => library.Campaigns.Select(c => (c.Id, c.Language, c.Title)),
            _ => library.Adventures.Select(a => (a.Id, a.Language, a.Title)),
        };
        if (others.Any(o => o.Id != id && (o.Language is null || o.Language == language) && TextKeys.Normalize(o.Title.Get(language)) == TextKeys.Normalize(title)))
            errors.Add($"Another {kind.ToString().ToLowerInvariant()} is already titled \"{title}\": choose a title that tells them apart.");
        if (errors.Count == 0)
            content = WithMap(content, replaces ? Find(kind, id, library) : null, library, warnings);
        CampaignDefinition? extended = null;
        if (errors.Count == 0 && content is Adventure added && campaign is { Length: > 0 })
        {
            var preview = library.DryRun();
            preview.Save(added);
            extended = WithAdventure(preview.FindCampaign(campaign), added, language, preview);
            errors.AddRange(CampaignErrors(extended, preview, rules));
        }
        return new ContentImport
        {
            Kind = kind,
            Language = language,
            Content = content,
            Errors = errors,
            Replaces = replaces,
            Warnings = warnings,
            Campaign = extended,
            Changes = replaces && Find(kind, id, library) is { } before ? ContentDiff.Compare(Serialize(before, Adventure.PlayerJsonOptions), Serialize(content, Adventure.PlayerJsonOptions)) : [],
        };
    }

    /// <summary>
    /// A valid world or campaign with its map drawn: the places without a position take the one they had in the version
    /// replaced, else the <see cref="WorldCartographer"/>'s; the author's positions the travel times contradict are told.
    /// </summary>
    private static object WithMap(object content, object? before, SettingLibrary library, List<LocalizedText> warnings)
    {
        if (content is not SettingLayer { Locations.Count: > 0 } layer)
            return content;
        var earlier = (before as SettingLayer)?.Locations.Where(l => l.MapPosition is not null).ToDictionary(l => l.Id, l => l.MapPosition, StringComparer.Ordinal);
        IReadOnlyList<SettingLocation> own = [.. layer.Locations.Select(l => l.MapPosition is null && earlier?.GetValueOrDefault(l.Id) is { } kept ? l with { MapPosition = kept } : l)];
        warnings.AddRange(WorldCartographer.Contradictions(own));
        own = WorldCartographer.Complete(own, content is CampaignDefinition campaign ? library.Worlds.FirstOrDefault(w => w.Id == campaign.World)?.Locations : null);
        return layer switch
        {
            WorldDefinition world => world with { Locations = own },
            CampaignDefinition c => c with { Locations = own },
            _ => content,
        };
    }

    private static LocalizedText Title(object content) => content switch
    {
        SettingLayer layer => layer.Title,
        Adventure adventure => adventure.Title,
        _ => LocalizedText.Invariant(""),
    };

    /// <summary>
    /// The campaign with <paramref name="adventure"/> played last, or among the quests of its open world. The player's own is changed; the rule system's cannot be: a
    /// copy in one language, theirs, with an id and a title of its own. Unchanged when it already plays the adventure.
    /// </summary>
    /// <param name="language">Language of the copy.</param>
    public static CampaignDefinition WithAdventure(CampaignDefinition campaign, Adventure adventure, Language language, SettingLibrary library)
    {
        if (campaign.AllAdventures().Contains(adventure.Id))
            return campaign;
        if (!library.IsPlayerContent(ContentKind.Campaign, campaign.Id))
        {
            var node = ToLanguage(Serialize(campaign), language);
            node["language"] = language.Code();
            var titles = library.Campaigns.Where(c => c.Supports(language)).Select(c => TextKeys.Normalize(c.Title[language])).ToHashSet();
            var number = Enumerable.Range(1, int.MaxValue).First(n =>
                library.Campaigns.All(c => c.Id != CopyId(campaign.Id, n)) && !titles.Contains(TextKeys.Normalize(CopyTitle(campaign.Title[language], n, language))));
            node["id"] = CopyId(campaign.Id, number);
            node["title"] = CopyTitle(campaign.Title[language], number, language);
            campaign = node.Deserialize<CampaignDefinition>(Adventure.PlayerJsonOptions)!;
        }
        return campaign.OpenWorld is { } open
            ? campaign with { OpenWorld = open with { Quests = [.. open.Quests ?? [], adventure.Id] } }
            : campaign with { Adventures = [.. campaign.Adventures, adventure.Id] };
    }

    private static string CopyId(string id, int number) => number == 1 ? $"{id}-mine" : $"{id}-mine-{number}";

    private static string CopyTitle(string title, int number, Language l) =>
        title + (number == 1 ? l.Pick(" (ma version)", " (my version)") : l.Pick($" (ma version {number})", $" (my version {number})"));

    /// <summary>Adds an existing adventure to a campaign (or to the player's copy of it: <see cref="WithAdventure"/>) and saves it.</summary>
    public static CampaignDefinition AddToCampaign(string campaignId, string adventureId, Language language, SettingLibrary library)
    {
        var campaign = (CampaignDefinition)Find(ContentKind.Campaign, campaignId, library);
        var adventure = (Adventure)Find(ContentKind.Adventure, adventureId, library);
        if (campaign.AllAdventures().Contains(adventure.Id))
            throw new LocalizedException("Cette aventure est déjà dans la campagne.", "This adventure is already in the campaign.");
        var extended = WithAdventure(campaign, adventure, adventure.Language ?? campaign.Language ?? language, library);
        library.Save(extended);
        return extended;
    }

    private static IReadOnlyList<string> CampaignErrors(CampaignDefinition campaign, SettingLibrary library, IGameRules rules) =>
        campaign.Validate(library.Worlds.FirstOrDefault(w => w.Id == campaign.World), id => library.Adventures.FirstOrDefault(a => a.Id == id), rules);

    /// <summary>Saves an import without errors into the player's content.</summary>
    public static void Save(ContentImport import, SettingLibrary library)
    {
        if (!import.IsValid)
            throw new LocalizedException("Ce contenu a des erreurs : corrigez-les avant de l'enregistrer.", "This content has errors: fix them before saving it.");
        switch (import.Content)
        {
            case WorldDefinition world: library.Save(world); break;
            case CampaignDefinition campaign: library.Save(campaign); break;
            case Adventure adventure:
                library.Save(adventure);
                if (import.Campaign is { } extended && extended.Language is not null)
                    library.Save(extended);
                break;
        }
    }

    /// <summary>The message to paste back to the chatbot.</summary>
    public static string Correction(Language l, IEnumerable<string> errors) => l.Pick(
        $"Le moteur du jeu a refusé ce fichier. Corrige ces erreurs et renvoie le fichier complet corrigé, dans un seul bloc ```json :\n- {string.Join("\n- ", errors)}",
        $"The game engine rejected this file. Fix these errors and send back the complete corrected file, in a single ```json block:\n- {string.Join("\n- ", errors)}");

    /// <summary>The kind of a pasted content, from its fields: "scenes" = adventure, "world" = campaign, else a world. Null when no JSON object is found.</summary>
    public static ContentKind? GuessKind(string text)
    {
        if (ExtractJson(text) is not { } json)
            return null;
        try
        {
            var node = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (node is not JsonObject obj)
                return null;
            return obj.ContainsKey("scenes") ? ContentKind.Adventure : obj.ContainsKey("world") ? ContentKind.Campaign : ContentKind.World;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The JSON object in a chatbot's answer: the largest fenced code block holding one, else from the first "{" to the last "}".</summary>
    public static string? ExtractJson(string text)
    {
        var fenced = Regex.Matches(text, "```[a-zA-Z]*[ \\t]*\\r?\\n(.*?)```", RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value.Trim())
            .Where(b => b.StartsWith('{'))
            .MaxBy(b => b.Length);
        if (fenced is not null)
            return fenced;
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    /// <summary>An adventure (system's or player's) as compact JSON in one language, secrets included: for a model that reads it.</summary>
    public static string InLanguage(Adventure adventure, Language language)
    {
        var options = new JsonSerializerOptions(adventure.Language is null ? Adventure.JsonOptions : Adventure.PlayerJsonOptions) { WriteIndented = false };
        var node = WithoutMaps(JsonSerializer.SerializeToNode(adventure, options)!);
        return ToLanguage(node, language).ToJsonString(Compact);
    }

    /// <summary>Bilingual content as a player would write it in <paramref name="language"/>: every { "fr", "en" } object becomes its text.</summary>
    public static JsonNode ToLanguage(JsonNode node, Language language)
    {
        switch (node)
        {
            case JsonObject obj when obj.Count == 2 && obj["fr"] is JsonValue && obj["en"] is JsonValue:
                return JsonValue.Create(obj[language.Code()]!.GetValue<string>())!;
            case JsonObject obj:
            {
                var copy = new JsonObject();
                foreach (var (key, value) in obj)
                    copy[key] = value is null ? null : ToLanguage(value, language);
                return copy;
            }
            case JsonArray array:
                return new JsonArray([.. array.Select(v => v is null ? null : ToLanguage(v, language))]);
            default:
                return node.DeepClone();
        }
    }

    internal static JsonNode Serialize(object content, JsonSerializerOptions? options = null) =>
        JsonSerializer.SerializeToNode(content, content.GetType(), options ?? Adventure.JsonOptions)!;

    /// <summary>A content of the library (the system's or the player's) by exact id; throws when unknown.</summary>
    private static object Find(ContentKind kind, string id, SettingLibrary library) => (kind switch
    {
        ContentKind.World => library.Worlds.FirstOrDefault(w => w.Id == id),
        ContentKind.Campaign => library.Campaigns.FirstOrDefault(c => c.Id == id),
        _ => (object?)library.Adventures.FirstOrDefault(a => a.Id == id),
    }) ?? throw new LocalizedException(
        $"Aucun contenu de type {ContentKinds.Name(kind).French} avec l'id « {id} ».", $"No {ContentKinds.Name(kind).English} with the id \"{id}\".");

    private static JsonNode? Example(ContentKind kind, IGameRules rules) => kind switch
    {
        ContentKind.World => rules.Worlds.FirstOrDefault() is { } world ? Serialize(world) : null,
        ContentKind.Campaign => rules.Campaigns.FirstOrDefault() is { } campaign ? Serialize(campaign) : null,
        _ => rules.Adventures.FirstOrDefault() is { } adventure ? Serialize(adventure) : null,
    };

    internal static readonly JsonSerializerOptions Compact = new(Adventure.PlayerJsonOptions) { WriteIndented = false };

    internal static void AppendJson(StringBuilder sb, JsonNode node, bool indented = true)
    {
        sb.AppendLine("```json");
        sb.AppendLine(node.ToJsonString(indented ? Adventure.PlayerJsonOptions : Compact));
        sb.AppendLine("```");
    }

    private static ContentImport Failed(ContentKind kind, Language language, string error) =>
        new() { Kind = kind, Language = language, Errors = [error] };

    private static string Article(ContentKind kind, Language l) => l.Pick(kind == ContentKind.World ? "un " : "une ", kind == ContentKind.Adventure ? "an " : "a ");

    internal static string Description(ContentKind kind, Language l) => kind switch
    {
        ContentKind.World => l.Pick(
            """
            Un monde est le cadre de toutes les parties qui s'y déroulent : sa géographie, ses peuples, ses factions, son histoire et ses personnages notables. Il ne raconte pas d'intrigue (c'est le rôle des campagnes et des aventures), mais il en fournit la matière.
            - "description" : pour le MJ, le ton, les thèmes, l'histoire, la place de la magie et des dieux ; envoyée à chaque tour : quelques phrases denses.
            - "locations" : les lieux, emboîtés par "parent" (région > localité > quartier > bâtiment ; "kind" : region, settlement, district, building, route, site, other) et reliés par "links" (lieu voisin + temps et moyen de trajet, valable dans les deux sens ; écris la durée à pied en clair, « deux heures de marche », « une demi-journée », « une journée » : le moteur en tire la durée des voyages). "secret" : ce que le MJ sait et que le personnage peut découvrir. "items" facultatif : objets notables qui s'y trouvent ("id", "name", "spot" = où exactement, "quantity", "hidden": true quand il faut fouiller "spot" pour le trouver, "holder" = id du PNJ du monde qui le porte). "mapPosition" : { "x", "y" } de 0 à 100 (x d'ouest en est, y du nord au sud), où le lieu se dessine sur la carte du joueur. Dessine la carte du monde : donne-la à chaque région (au milieu de ses lieux) et à chaque lieu où l'on se rend par une route ou un chemin, pas à ce qui est dans un autre lieu (bâtiment d'une localité, crypte d'une ruine). Écarte les lieux d'au moins 6, occupe toute la carte, dessine un long trajet plus long qu'un court et respecte les directions écrites (« vers le nord » : y plus petit).
            - "factions" : groupes qui agissent dans le monde (guildes, cultes, gardes…), avec leur "secret" éventuel et, pour celles qui menacent le monde, "threat" facultatif : { "name": leur but, "steps": 2 à 5 étapes dans l'ordre (la dernière = le but atteint), "days": jours de jeu par étape } (le moteur en fait avancer l'horloge quand le joueur active les menaces). Facultatifs dans "threat" : "effects" ([{ "step": numéro de l'étape, "effects": effets, "rumor": ce que le joueur en entend dire }] : ce que l'atteindre change), "repeats": true pour une traque qui recommence une fois finie, "drivenBy" (id d'une notoriété : l'horloge est arrêtée à son premier niveau, puis va d'autant plus vite que le niveau est haut), "failures" (nombre de jets ratés du personnage qui valent une étape, 4 par défaut, 0 = aucun effet ; dans une longue campagne, plutôt 20 à 30), "until" (conditions qui y mettent fin pour de bon).
            - "standings" facultatif : ce pour quoi le héros peut devenir connu (une prime, une gloire), à la différence de l'opinion d'une faction. Chacun : "id", "name", "description" pour le MJ (comment les gens réagissent), "levels" : [{ "at": 0, "name": "inconnu" }, { "at": 3, "name": "recherché" }…], le premier à 0. Seuls les effets écrits le font bouger : prévois ce qui le fait monter et ce qu'il déclenche. Demande l'option "threats".
            - "npcs" : personnages notables, avec leur lieu habituel ("location"), leurs factions, leur attitude envers un inconnu ("friendly", "indifferent", "hostile"), leur "secret", leurs liens avec d'autres PNJ ("relations" : id du PNJ + ce qu'il est pour lui) et, s'ils peuvent combattre, une créature du système ("creature") pour leurs statistiques. Un PNJ d'auberge ou de village prêt à rejoindre un groupe porte "recruit" : { "class": la classe qu'il aurait (nom du système), "terms": ce qu'il demande ou pourquoi il viendrait, "cost" facultatif : le prix de l'embauche, une action du système que le moteur applique quand il rejoint le groupe (voir le guide du système) }. Un marchand (boutiquier, forgeron, aubergiste, herboriste) porte "shop" : { "stock": [ { "item": id ou nom exact d'un objet du catalogue du système, "quantity" facultatif : combien il en a (sans : autant qu'on veut) } ], "offers" facultatif : les services que le moteur vend pour lui, par leurs ids dans le système (une nuit à l'auberge, un repas, un sort lancé contre paiement : voir le guide du système), "services" facultatif : ce qu'il offre d'autre, avec son prix (une boisson, un passage) } ; le moteur vend et achète au prix du catalogue.
            - "events" facultatif : ce qui peut arriver au héros en ville, pendant une quête ou au donjon (option de partie "story-events", à demander dans "options" d'une campagne). Chacun : "title", "purpose" ("companion" s'il peut donner son premier compagnon à un héros seul, sinon "color"), "weight" facultatif, "minLevel" et "maxLevel" facultatifs, et des "steps" dans l'ordre. Une étape : "moments" (town, quest, dungeon, free), "adventures" facultatif (ids où elle peut arriver), "npcs" (ids des PNJ du monde ou de la campagne qu'elle fait entrer en scène : ils n'existent pas avant), "text" pour le MJ (la situation, sans décider à la place du joueur) et des "outcomes" : "label" (l'issue, pour le MJ), "input" facultatif (ce que le joueur dirait pour la choisir, à l'infinitif), puis "next" (étape suivante), "quest" (id d'une aventure de la campagne offerte alors, monde ouvert seulement), "follows" (PNJ qui accompagne le héros) ou "joins" (PNJ qui rejoint le groupe ; il lui faut "recruit"). La première issue est celle qui poursuit l'histoire. "recruit" accepte aussi "options" : ce que le système demande d'une recrue (espèce…), par nom de paramètre. Un événement peut dépendre du monde : "when" (conditions, toutes vraies : { "standing" | "faction" (réputation, -3 à 3) | "threat" (étapes atteintes) : id, "min", "max" }, { "quest": id, "done": true ou false, ou "failed": true }, { "measure": "level", "companions" ou "day", "min", "max" }, { "state": état du système où les règles ont mis le héros, "done": true ou false }), "due": true (il survient dès que "when" est vrai, sans tirage), "repeatDays" (il peut revenir après tant de jours) ; une issue peut porter "effects" : [{ "standing" | "faction" | "threat" : id, "add": +1, -1… }] (une menace qui perd une étape recule), et "imposed" sur une "quest" forcée : { "days": n } (elle attend en ville ; refusée ou trop tardive, elle est échouée et son "onFailure" s'applique) ou { "atOnce": true } (elle commence aussitôt, sans choix : une embuscade, une arrestation ; étape en "town" seulement). Au lieu de "quest", "generic" donne une quête toute faite du système, nouvelle à chaque fois que l'événement revient : { "frame": id du modèle, "background", "onSuccess", "onFailure" } ; ou, une seule fois, une quête propre à la campagne : un "brief" à la place de "frame".
            - "facts" : faits établis que le MJ doit respecter (événements récents, coutumes, dangers connus).
            - "known" : ids des lieux et PNJ que tout personnage du monde connaît de nom (la région, ses villes, un seigneur célèbre) : ils ouvrent le glossaire du joueur ; le reste s'y ajoute en jeu.
            """,
            """
            A world is the setting of every game played in it: its geography, peoples, factions, history and notable characters. It tells no plot (that is the job of campaigns and adventures) but provides their material.
            - "description": for the GM, the tone, themes, history, the place of magic and gods; sent every turn: a few dense sentences.
            - "locations": places, nested through "parent" (region > settlement > district > building; "kind": region, settlement, district, building, route, site, other) and connected by "links" (neighboring place + travel time and means, valid both ways; write the time on foot plainly, "a two-hour walk", "half a day", "a day": the engine reads journey times from it). "secret": what the GM knows and the character may discover. Optional "items": notable items lying there ("id", "name", "spot" = where exactly, "quantity", "hidden": true when "spot" must be searched to find it, "holder" = id of the world's NPC who carries it). "mapPosition": { "x", "y" } from 0 to 100 (x from west to east, y from north to south), where the place is drawn on the player's map. Draw the map of the world: give one to every region (in the middle of its places) and to every place reached by a road or a path, not to what lies inside another place (a settlement's building, a ruin's crypt). Keep places at least 6 apart, use the whole map, draw a long journey longer than a short one and follow the directions you write ("north": a smaller y).
            - "factions": groups acting in the world (guilds, cults, watches…), with their optional "secret" and, for those threatening the world, an optional "threat": { "name": their goal, "steps": 2 to 5 steps in order (the last = the goal reached), "days": game days per step } (the engine advances its clock when the player turns threats on). Optional in "threat": "effects" ([{ "step": the step's number, "effects": effects, "rumor": what the player hears of it }]: what reaching it changes), "repeats": true for a pursuit that starts over once done, "drivenBy" (id of a standing: the clock is stopped at its first level, then runs the faster the higher the level), "failures" (how many failed rolls of the character are worth a step, 4 by default, 0 = no effect; in a long campaign, rather 20 to 30), "until" (conditions that put an end to it for good).
            - Optional "standings": what the hero may become known for (a bounty, a glory), unlike a faction's opinion of them. Each one: "id", "name", "description" for the GM (how people react), "levels": [{ "at": 0, "name": "unknown" }, { "at": 3, "name": "wanted" }…], the first at 0. Only written effects move it: plan what raises it and what it sets off. Needs the option "threats".
            - "npcs": notable characters, with their usual place ("location"), factions, attitude toward a stranger ("friendly", "indifferent", "hostile"), "secret", their ties to other NPCs ("relations": the NPC's id + what they are to them) and, if they can fight, a creature of the system ("creature") for their statistics. An NPC of an inn or a village ready to join a party has "recruit": { "class": the class they would have (the system's name), "terms": what they ask or why they would come along, optional "cost": the price of the hire, a system action the engine applies when they join (see the system's guide) }. A merchant (shopkeeper, smith, innkeeper, herbalist) has "shop": { "stock": [ { "item": the id or exact name of an item of the system's catalog, optional "quantity": how many they have (without: as many as wanted) } ], optional "offers": the services the engine sells for them, by their ids in the system (a night at the inn, a meal, a spell cast for pay: see the system's guide), optional "services": what else they offer, with its price (a drink, a passage) }; the engine sells and buys at the catalog's price.
            - Optional "events": what may befall the hero in town, during a quest or in the dungeon (game option "story-events", to be asked for in a campaign's "options"). Each one: "title", "purpose" ("companion" when it may give a hero alone their first companion, otherwise "color"), optional "weight", "minLevel" and "maxLevel", and "steps" in order. A step: "moments" (town, quest, dungeon, free), optional "adventures" (ids it may happen in), "npcs" (ids of the world's or campaign's NPCs it brings in: they do not exist before), "text" for the GM (the situation, without deciding for the player) and "outcomes": "label" (the outcome, for the GM), optional "input" (what the player would say to choose it, as an infinitive), then "next" (the following step), "quest" (id of one of the campaign's adventures offered then, open world only), "follows" (an NPC who goes along with the hero) or "joins" (an NPC who joins the party; they need "recruit"). The first outcome is the one that carries the story on. "recruit" also accepts "options": what the system asks of a recruit (a species…), by parameter name. An event may depend on the world: "when" (conditions, all true: { "standing" | "faction" (reputation, -3 to 3) | "threat" (steps reached): id, "min", "max" }, { "quest": id, "done": true or false, or "failed": true }, { "measure": "level", "companions" or "day", "min", "max" }, { "state": a state of the system the rules put the hero in, "done": true or false }), "due": true (it happens as soon as "when" holds, without a draw), "repeatDays" (it may come back after that many days); an outcome may have "effects": [{ "standing" | "faction" | "threat": id, "add": +1, -1… }] (a threat that loses a step is set back), and "imposed" on a "quest" that is forced on the hero: { "days": n } (it waits in town; refused or too late, it is failed and its "onFailure" applies) or { "atOnce": true } (it starts then and there, without a choice: an ambush, an arrest; a step in "town" only). Instead of "quest", "generic" gives a ready-made quest of the system, a new one each time the event comes back: { "frame": the frame's id, "background", "onSuccess", "onFailure" }; or, once only, a quest of the campaign's own: a "brief" instead of the "frame".
            - "facts": established facts the GM must respect (recent events, customs, known dangers).
            - "known": ids of the places and NPCs any character of the world knows by name (the region, its towns, a famous lord): they open the player's glossary; the rest enters it through play.
            """),
        ContentKind.Campaign => l.Pick(
            """
            Une campagne se joue dans un monde existant ("world") : elle lui ajoute ses propres lieux, factions et PNJ (mêmes champs que le monde ; un id déjà pris par le monde remplace l'entité du monde), une intrigue de fond et une suite d'aventures.
            - "hook" : pour le MJ, comment la campagne commence et pourquoi le personnage s'implique.
            - "background" : pour le MJ seulement, la vérité cachée derrière la campagne, révélée par le jeu.
            - "start" : id du lieu de départ (du monde ou de la campagne). "level" : niveau du personnage au départ. "partySize" : nombre de membres du groupe (héros et compagnons, 1 à 4) pour lequel les combats sont prévus, conseillé au joueur (1 = un personnage seul). "options" facultatif : options de partie que le contenu demande, posées à la création si le joueur ne les a pas déjà choisies ("tone=dark", "tone=heroic", "tone=light" ; "pace=fights", "pace=exploration", "pace=dialogue")… jamais le contenu adulte ni le mode fer, réservés au joueur.
            - "events" facultatif : ce qui peut arriver au héros en ville, pendant une quête ou au donjon (option de partie "story-events", à demander dans "options" d'une campagne). Chacun : "title", "purpose" ("companion" s'il peut donner son premier compagnon à un héros seul, sinon "color"), "weight" facultatif, "minLevel" et "maxLevel" facultatifs, et des "steps" dans l'ordre. Une étape : "moments" (town, quest, dungeon, free), "adventures" facultatif (ids où elle peut arriver), "npcs" (ids des PNJ du monde ou de la campagne qu'elle fait entrer en scène : ils n'existent pas avant), "text" pour le MJ (la situation, sans décider à la place du joueur) et des "outcomes" : "label" (l'issue, pour le MJ), "input" facultatif (ce que le joueur dirait pour la choisir, à l'infinitif), puis "next" (étape suivante), "quest" (id d'une aventure de la campagne offerte alors, monde ouvert seulement), "follows" (PNJ qui accompagne le héros) ou "joins" (PNJ qui rejoint le groupe ; il lui faut "recruit"). La première issue est celle qui poursuit l'histoire. "recruit" accepte aussi "options" : ce que le système demande d'une recrue (espèce…), par nom de paramètre. Un événement peut dépendre du monde : "when" (conditions, toutes vraies : { "standing" | "faction" (réputation, -3 à 3) | "threat" (étapes atteintes) : id, "min", "max" }, { "quest": id, "done": true ou false, ou "failed": true }, { "measure": "level", "companions" ou "day", "min", "max" }, { "state": état du système où les règles ont mis le héros, "done": true ou false }), "due": true (il survient dès que "when" est vrai, sans tirage), "repeatDays" (il peut revenir après tant de jours) ; une issue peut porter "effects" : [{ "standing" | "faction" | "threat" : id, "add": +1, -1… }] (une menace qui perd une étape recule), et "imposed" sur une "quest" forcée : { "days": n } (elle attend en ville ; refusée ou trop tardive, elle est échouée et son "onFailure" s'applique) ou { "atOnce": true } (elle commence aussitôt, sans choix : une embuscade, une arrestation ; étape en "town" seulement). Au lieu de "quest", "generic" donne une quête toute faite du système, nouvelle à chaque fois que l'événement revient : { "frame": id du modèle, "background", "onSuccess", "onFailure" } ; ou, une seule fois, une quête propre à la campagne : un "brief" à la place de "frame".
            - "questRules" facultatif : ce que la campagne dit d'une de ses aventures : [{ "quest": id de l'aventure, "when": conditions pour qu'un monde ouvert l'affiche au tableau, "days": jours pour atteindre sa dernière scène (échouée au-delà), "onSuccess": effets, "onFailure": effets }] (effets : option "threats"). Donne un "onFailure" à toute quête imposée. Un étage de donjon ne s'échoue pas.
            - "stateRules" facultatif : ce que change un état où les règles mettent le héros (les états du système sont dans son guide ; beaucoup n'en ont aucun) : [{ "state": id, "onGained": effets, "onLost": effets }].
            - Dans "openWorld", "generic" facultatif : des quêtes toutes faites du système au tableau, pour qu'il ne se vide jamais : { "posted": nombre de places du tableau, "frames": [{ "frame": id du modèle, "when", "background": qui est derrière, pour le MJ, "onSuccess", "onFailure" }], "briefs": les quêtes propres à la campagne, écrites en résumé et affichées les premières, dans l'ordre, chacune jouée une fois : [{ "brief": { "id" (une condition "quest" peut le citer), "title", "giver" et "place" : { "name", "description" } (qui demande et paie, où est l'objectif ; nouveaux, ou du monde sous leur nom exact), "truth" (pour le MJ : ce qui se passe vraiment), "objective" (ce qu'il y a de précis à faire), "summary" (lu par le joueur : nomme la personne qui demande) }, "when", "onSuccess", "onFailure" }] ; aucun chiffre dans un "brief", le moteur fixe la récompense } ; "respite" : jours sans nouvelle quête imposée après la précédente (5 par défaut). "otherHubs" : [{ "place", "guild", "life" }], les lieux où le héros peut s'installer plus tard (un navire, un nouveau quartier général) ; l'effet { "hub": id du lieu } l'y installe.
            - "goals" facultatif, pour un monde ouvert : ce vers quoi mène la campagne, des étapes et un seul but "final": true. Chacun : "id", "title", "summary" (lu par le joueur), "when" (conditions qui l'atteignent), ou "quest" (id d'une aventure de "openWorld.quests" qui l'atteint : la grande scène finale, proposée dès que "when" est vrai ; échouée, le but est perdu), "hidden": true tant que le joueur doit l'ignorer, "onReached": effets, "epilogue" pour le MJ (but final), "setbacks" : [{ "when", "text" (lu par le joueur), puis "lost": true, ou "quest" (une fin plus difficile), ou "require" (conditions de plus) }] : ce que coûte une menace arrivée à son terme ({ "threat": id, "min": nombre d'étapes }). Une condition peut aussi porter sur { "goal": id, "done": true ou false }. Vérifie que le but final reste possible : ce qui fait monter chaque notoriété demandée doit exister.
            - "firstCompanion" facultatif : d'où vient le premier compagnon du héros : { "from": "events", "within": nombre d'aventures } (un événement "companion" arrive d'ici là), { "from": "start", "npc": id d'un PNJ avec "recruit" } (dès le début) ou { "from": "nobody" }.
            - "adventures" : ids des aventures, dans l'ordre où elles se jouent (parmi celles listées plus bas).
            - "known" : ids des lieux et PNJ (du monde ou de la campagne) que le personnage connaît déjà au départ de la campagne, en plus de ceux du monde : le glossaire du joueur commence par eux.
            """,
            """
            A campaign is played in an existing world ("world"): it adds its own places, factions and NPCs (same fields as the world; an id already used by the world replaces the world's entity), a background plot and a sequence of adventures.
            - "hook": for the GM, how the campaign starts and why the character gets involved.
            - "background": for the GM only, the hidden truth behind the campaign, revealed through play.
            - "start": id of the starting place (of the world or the campaign). "level": the character's starting level. "partySize": number of party members (hero and companions, 1 to 4) the fights are planned for, advised to the player (1 = a character alone). Optional "options": game options the content asks for, set at creation unless the player already chose them ("tone=dark", "tone=heroic", "tone=light"; "pace=fights", "pace=exploration", "pace=dialogue")… never adult content nor iron mode, which are the player's alone.
            - Optional "events": what may befall the hero in town, during a quest or in the dungeon (game option "story-events", to be asked for in a campaign's "options"). Each one: "title", "purpose" ("companion" when it may give a hero alone their first companion, otherwise "color"), optional "weight", "minLevel" and "maxLevel", and "steps" in order. A step: "moments" (town, quest, dungeon, free), optional "adventures" (ids it may happen in), "npcs" (ids of the world's or campaign's NPCs it brings in: they do not exist before), "text" for the GM (the situation, without deciding for the player) and "outcomes": "label" (the outcome, for the GM), optional "input" (what the player would say to choose it, as an infinitive), then "next" (the following step), "quest" (id of one of the campaign's adventures offered then, open world only), "follows" (an NPC who goes along with the hero) or "joins" (an NPC who joins the party; they need "recruit"). The first outcome is the one that carries the story on. "recruit" also accepts "options": what the system asks of a recruit (a species…), by parameter name. An event may depend on the world: "when" (conditions, all true: { "standing" | "faction" (reputation, -3 to 3) | "threat" (steps reached): id, "min", "max" }, { "quest": id, "done": true or false, or "failed": true }, { "measure": "level", "companions" or "day", "min", "max" }, { "state": a state of the system the rules put the hero in, "done": true or false }), "due": true (it happens as soon as "when" holds, without a draw), "repeatDays" (it may come back after that many days); an outcome may have "effects": [{ "standing" | "faction" | "threat": id, "add": +1, -1… }] (a threat that loses a step is set back), and "imposed" on a "quest" that is forced on the hero: { "days": n } (it waits in town; refused or too late, it is failed and its "onFailure" applies) or { "atOnce": true } (it starts then and there, without a choice: an ambush, an arrest; a step in "town" only). Instead of "quest", "generic" gives a ready-made quest of the system, a new one each time the event comes back: { "frame": the frame's id, "background", "onSuccess", "onFailure" }; or, once only, a quest of the campaign's own: a "brief" instead of the "frame".
            - Optional "questRules": what the campaign says of one of its adventures: [{ "quest": the adventure's id, "when": conditions for an open world to post it on the board, "days": days to reach its final scene (failed past them), "onSuccess": effects, "onFailure": effects }] (effects: option "threats"). Give every imposed quest an "onFailure". A floor of the dungeon cannot be failed.
            - Optional "stateRules": what a state the rules put the hero in changes (the system's states are in its guide; many have none): [{ "state": id, "onGained": effects, "onLost": effects }].
            - In "openWorld", optional "generic": ready-made quests of the system on the board, so that it never runs dry: { "posted": how many places of the board, "frames": [{ "frame": the frame's id, "when", "background": who is behind it, for the GM, "onSuccess", "onFailure" }], "briefs": the campaign's own quests, written as briefs and posted first, in order, each played once: [{ "brief": { "id" (a "quest" condition may name it), "title", "giver" and "place": { "name", "description" } (who asks and pays, where the objective is; new, or of the world under their exact name), "truth" (for the GM: what is really going on), "objective" (what precisely is to be done), "summary" (read by the player: it names who asks) }, "when", "onSuccess", "onFailure" }]; no figure in a "brief", the engine sets the reward }; "respite": days without a new imposed quest after the last one (5 by default). "otherHubs": [{ "place", "guild", "life" }], the places the hero may move to later (a ship, new headquarters); the effect { "hub": the place's id } moves them there.
            - Optional "goals", for an open world: what the campaign leads to, milestones and a single "final": true goal. Each one: "id", "title", "summary" (read by the player), "when" (the conditions that reach it), or "quest" (id of an adventure of "openWorld.quests" that reaches it: the grand finale, offered as soon as "when" holds; failed, the goal is lost), "hidden": true while the player must not know of it, "onReached": effects, "epilogue" for the GM (final goal), "setbacks": [{ "when", "text" (read by the player), then "lost": true, or "quest" (a harder finale), or "require" (more conditions) }]: what a threat that reached its end costs ({ "threat": id, "min": number of steps }). A condition may also be about { "goal": id, "done": true or false }. Check that the final goal stays possible: what raises each standing it asks for must exist.
            - Optional "firstCompanion": where the hero's first companion comes from: { "from": "events", "within": number of adventures } (a "companion" event happens by then), { "from": "start", "npc": id of an NPC with "recruit" } (from the beginning) or { "from": "nobody" }.
            - "adventures": ids of the adventures, in the order they are played (among those listed below).
            - "known": ids of the places and NPCs (of the world or the campaign) the character already knows when the campaign starts, besides the world's: the player's glossary starts with them.
            """),
        _ => l.Pick(
            """
            Une aventure est un scénario que le MJ suit : une accroche, une vérité cachée, une quête, des PNJ et un graphe de scènes. Le MJ improvise librement autour, mais les tests et les combats prévus sont résolus par le moteur.
            - "level" : niveau du personnage ; "partySize" : nombre de membres du groupe (héros et compagnons, 1 à 4) pour lequel les combats sont prévus, conseillé au joueur (1 = un personnage seul). "fixedReward" facultatif : true si la récompense ne se négocie pas (dis-le aussi dans les textes). "options" facultatif : options de partie que le contenu demande, posées à la création si le joueur ne les a pas déjà choisies ("tone=dark", "tone=heroic", "tone=light" ; "pace=fights", "pace=exploration", "pace=dialogue")… jamais le contenu adulte ni le mode fer, réservés au joueur.
            - "hook" : comment l'aventure commence ; "background" : pour le MJ seulement, la vérité derrière l'aventure ; "quest" : la quête principale (titre, objectif).
            - "npcs" : les PNJ de l'aventure (le MJ les crée avec leur nom exact), avec leur "secret" (ce qu'ils savent ou cachent) ; un PNJ prêt à rejoindre le groupe comme compagnon (un mercenaire, un villageois qui veut venir) porte "recruit" : { "class": la classe qu'il aurait (nom du système), "terms": ce qu'il demande ou pourquoi il viendrait, "cost" facultatif : le prix de l'embauche, une action du système que le moteur applique quand il rejoint le groupe (voir le guide du système) } ; un marchand de l'aventure (l'aubergiste d'un village, le prêtre d'un temple) porte "shop", comme un PNJ du monde.
            - "known" : ce que le personnage connaît déjà de nom quand l'aventure commence (ce que l'accroche suppose : qui l'a fait venir, où il doit aller) : ids de PNJ de l'aventure, de scènes dont il connaît le lieu, ou de lieux et PNJ du monde. Le glossaire du joueur s'enrichit ensuite en jeu ; n'y mets pas ce qu'il doit découvrir.
            - "scenes" : la première est le point de départ ; une scène sans "exits" termine l'aventure ("fails": true si cette fin est un échec : la caravane perdue). Chaque scène : "goal" (ce que le personnage doit accomplir ou découvrir), "notes" (pour le MJ : situation, comportement des PNJ, façons de réussir), "location" (nom et description du lieu) ou "place" (id d'un lieu du monde), "npcs" (ids), "checks" (tests prévus : "action" = ce que tente le personnage (montré au joueur avec le jet : nomme la tentative, jamais ce qu'elle révèle — « Sonder les intentions d'Osric », pas « Remarquer qu'Osric ment »), "check" = le jet en clair, "roll" = le jet du moteur, "success" / "failure" = ce qui se passe, "distance" facultative = où le test laisse le personnage si le combat prévu éclate ensuite, "surprise" facultative = "foes" si une réussite prend les adversaires du combat prévu au dépourvu, "character" si un échec y fait tomber le personnage dans une embuscade, "reveals" facultatif = ids des objets cachés de la scène qu'une réussite fait trouver, "onFailure" facultatif = actions du système appliquées par le moteur sur un échec — dégâts ou état d'une chute, d'un piège, d'un courant : ne les écris pas en chiffres dans "failure"), "items" (objets notables posés là : "id", "name" = le nom exact de l'objet obtenu, "spot" = où exactement, "quantity", "hidden": true pour un objet caché — le MJ ne sait que l'endroit, le moteur le révèle quand le personnage fouille cet endroit ou réussit le test qui le liste dans "reveals" ; "holder" = id d'un PNJ de la scène qui le porte : il ne passe au personnage que si ce PNJ le donne, le vend ou le perd (volé, pris sur lui vaincu) — c'est aussi ainsi qu'on écrit un objet remis en récompense par un PNJ ; un objet de "items" ne se redonne pas dans "rewards" : "rewards" dit seulement quand il est remis), "clues" (indices à découvrir), "encounters" (combats possibles : "name" court, "description", "foes" — "npc" facultatif = id du PNJ qu'est l'adversaire), "plannedRewards" (récompenses des objectifs de la scène, données par le moteur quand le MJ les nomme, une seule fois : "label" = l'objectif atteint, court, "grants" = les actions du système accordées — PX, argent —, "item" facultatif = id d'un objet de l'aventure qui doit être posé là (un calice replacé sur son autel), "avoids" facultatif = "name" d'un combat prévu de la scène : la récompense de le passer sans combattre, perdue s'il éclate — un combat gagné rapporte déjà ses PX ; "choice" facultatif = un nom commun aux récompenses qui sont les issues d'une même décision du joueur : une seule est donnée ; une récompense non méritée en quittant la scène est perdue), "rewards" (autres récompenses, en clair : ce que remettent les PNJ, les promesses, la quête accomplie), "exits" (scène suivante + quand on y passe).
            - Plusieurs chemins mènent au but ; chaque combat peut être évité. Les tests prévus couvrent les actions évidentes de la scène.
            - "tasks" facultatif (6 au plus) : ce que l'aventure demande dans un ordre laissé au joueur (trois objets dans trois lieux, trois services à rendre) ou par une façon au choix (par la ruse, par la force, par les papiers) : [{ "id", "title" = ce qu'il y a à faire, lu par le joueur dès le début, sans rien révéler, "choice" facultatif = un nom commun aux tâches dont une seule suffit : l'une faite, les autres se ferment }]. Chaque scène d'une tâche porte "task" (son id) ; une tâche peut tenir en plusieurs scènes. Une récompense prévue d'une de ses scènes porte "achieves": true ("grants" peut être []), sans "avoids" : donnée, la tâche est faite. Ces scènes ont une sortie vers celles des autres tâches, et vers la suite avec "needs" : {} = toutes les tâches faites (un choix compte pour une), { "tasks": [ids], "count": nombre } = tant d'entre elles. Le moteur ouvre et ferme les sorties : une tâche faite ne se rejoue pas, une tâche laissée en route se reprend. Les textes ne supposent aucun ordre.
            """,
            """
            An adventure is a scenario the GM follows: a hook, a hidden truth, a quest, NPCs and a graph of scenes. The GM freely improvises around it, but planned checks and fights are resolved by the engine.
            - "level": the character's level; "partySize": number of party members (hero and companions, 1 to 4) the fights are planned for, advised to the player (1 = a character alone). Optional "fixedReward": true when the reward is not up for haggling (say so in the texts too). Optional "options": game options the content asks for, set at creation unless the player already chose them ("tone=dark", "tone=heroic", "tone=light"; "pace=fights", "pace=exploration", "pace=dialogue")… never adult content nor iron mode, which are the player's alone.
            - "hook": how the adventure starts; "background": for the GM only, the truth behind the adventure; "quest": the main quest (title, goal).
            - "npcs": the adventure's NPCs (the GM creates them with their exact name), with their "secret" (what they know or hide); an NPC ready to join the party as a companion (a sellsword, a villager who wants to come along) has "recruit": { "class": the class they would have (the system's name), "terms": what they ask or why they would come along, optional "cost": the price of the hire, a system action the engine applies when they join (see the system's guide) }; a merchant of the adventure (a village's innkeeper, a temple's priest) has "shop", like a world's NPC.
            - "known": what the character already knows by name when the adventure starts (what the hook assumes: who sent for them, where they must go): ids of the adventure's NPCs, of scenes whose place they know, or of the world's places and NPCs. The player's glossary then grows through play; do not list what they must discover.
            - "scenes": the first one is where the game starts; a scene without "exits" ends the adventure ("fails": true when that end is a failure: the caravan lost). Each scene: "goal" (what the character must achieve or find out), "notes" (for the GM: situation, how NPCs behave, ways to succeed), "location" (name and description of the place) or "place" (id of a place of the world), "npcs" (ids), "checks" (planned checks: "action" = what the character attempts (shown to the player with the roll: name the attempt, never what it reveals — "Read Osric's intentions", not "Notice that Osric is lying"), "check" = the roll in plain words, "roll" = the engine's roll, "success" / "failure" = what happens, optional "distance" = where the check leaves the character if the planned fight breaks out afterwards, optional "surprise" = "foes" when a success catches the planned fight's foes unawares, "character" when a failure lets them ambush the character, optional "reveals" = ids of the scene's hidden items a success finds, optional "onFailure" = the system's actions the engine applies on a failure — the damage or condition of a fall, a trap, a current: do not write them as numbers in "failure"), "items" (notable items lying there: "id", "name" = the exact name of the item gained, "spot" = where exactly, "quantity", "hidden": true for a hidden item — the GM only knows the spot, the engine reveals it when the character searches that spot or succeeds at the check listing it in "reveals"; "holder" = id of an NPC of the scene who carries it: it passes to the character only if that NPC gives, sells or loses it (stolen, taken from them once defeated) — this is also how to write an item an NPC hands over as a reward; an item of "items" is not given again in "rewards": "rewards" only says when it is handed over), "clues" (clues to discover), "encounters" (possible fights: short "name", "description", "foes" — optional "npc" = id of the NPC the foe is), "plannedRewards" (rewards of the scene's objectives, granted by the engine when the GM names them, once: "label" = the objective reached, short, "grants" = the system's actions granted — XP, money —, optional "item" = id of an item of the adventure that must be put down there (a chalice put back on its altar), optional "avoids" = "name" of a planned fight of the scene: the reward for getting past it without fighting, lost if it breaks out — a won fight already grants its XP; optional "choice" = a name shared by the rewards that are the ways of one decision of the player: only one is given; a reward not earned when leaving the scene is lost), "rewards" (other rewards, in words: what NPCs hand over, promises, the quest completed), "exits" (next scene + when the story moves there).
            - Several paths lead to the goal; every fight can be avoided. Planned checks cover the scene's obvious actions.
            - Optional "tasks" (6 at most): what the adventure asks for in an order left to the player (three objects in three places, three favors to do) or by one way of their choice (by cunning, by force, by the papers): [{ "id", "title" = what is to be done, read by the player from the start, giving nothing away, optional "choice" = a name shared by the tasks one of which is enough: one done, the others close }]. Each scene of a task has "task" (its id); a task may take several scenes. A planned reward of one of its scenes has "achieves": true ("grants" may be []), without "avoids": given, the task is done. These scenes have an exit to those of the other tasks, and to what follows with "needs": {} = every task done (a choice counts once), { "tasks": [ids], "count": number } = that many of them. The engine opens and closes the exits: a task done is not played again, a task left on the way can be taken up again. The texts assume no order.
            """),
    };

    internal static string Rules(ContentKind kind, Language l)
    {
        var rules = l.Pick(
            $"""
            - Un seul objet JSON, conforme au schéma, sans commentaire. "language": "fr" ; tous les textes en français, en chaînes simples.
            - Ids : minuscules, chiffres et tirets ("vieux-moulin"), uniques ; les références entre éléments se font par id.
            - Noms uniques : deux lieux ou deux PNJ ne portent jamais le même nom (le MJ les retrouve par leur nom).
            - Contenu original : aucun monde, lieu ou personnage d'une œuvre existante (livre, film, jeu), aucune marque.
            - Textes pour le MJ : précis et utiles en jeu, sans remplissage. Les "secret" ne sont jamais dits au joueur directement.
            - "version" (monde, campagne) : numéro choisi par le joueur ; garde celui du contenu modifié, sinon laisse-le absent.
            - "light" (lieu, scène) : "dim" (crépuscule, pleine lune) ou "darkness" (grotte, crypte, souterrain, dehors la nuit) quand on n'y voit pas sans lumière ; absent = éclairé.
            - "map" (lieu, combat prévu) : la carte des combats qui s'y livrent ; facultative, ne l'écris que si la demande parle de cartes (sinon le moteur en dessine une). "rows" : 8 à 30 rangées de même longueur (8 à 30 cases de 1,50 m), un caractère par case : "." libre, "," terrain difficile, "~" eau, "o" obstacle, "#" mur, "+" porte fermée, "/" porte ouverte, "=" porte verrouillée, "v" trou. Une case s'écrit "e5" (colonne a, b, c… puis rangée depuis le haut, dès 1), un rectangle "c3:e5", plusieurs "c3:e5, g2". "party" et "foes" : où commence chaque camp, à 6 cases environ l'un de l'autre, reliés à pied ; "features" : ce qu'on nomme dans le lieu, avec son article (« l'autel ») ; "lights" : feux et torches.
            """,
            $"""
            - A single JSON object, matching the schema, without comments. "language": "en"; every text in English, as plain strings.
            - Ids: lowercase letters, digits and hyphens ("old-mill"), unique; elements refer to each other by id.
            - Unique names: two places or two NPCs never share a name (the GM finds them by name).
            - Original content: no world, place or character from an existing work (book, film, game), no trademark.
            - Texts for the GM: precise and useful in play, no filler. "secret" texts are never told to the player directly.
            - "version" (world, campaign): a number chosen by the player; keep the one of the content changed, else leave it out.
            - "light" (place, scene): "dim" (twilight, full moon) or "darkness" (cave, crypt, underground, outdoors at night) when one cannot see there without a light; absent = lit.
            - "map" (place, planned fight): the map of the fights there; optional, write one only when the request speaks of maps (else the engine draws one). "rows": 8 to 30 rows of the same length (8 to 30 squares of 5 feet), one character per square: "." open, "," difficult terrain, "~" water, "o" obstacle, "#" wall, "+" closed door, "/" open door, "=" locked door, "v" pit. A square is written "e5" (column a, b, c… then the row from the top, from 1), a rectangle "c3:e5", several "c3:e5, g2". "party" and "foes": where each side starts, about 6 squares apart, joined on foot; "features": what the place is known by, with its article ("the altar"); "lights": fires and torches.
            """);
        return kind == ContentKind.World
            ? rules + Environment.NewLine + l.Pick(
                "- Taille : une région jouable (5 à 25 lieux, 3 à 12 PNJ) plutôt qu'un continent entier ; chaque lieu sert à quelque chose.",
                "- Size: a playable region (5 to 25 places, 3 to 12 NPCs) rather than a whole continent; every place has a use.")
            : rules;
    }
}
