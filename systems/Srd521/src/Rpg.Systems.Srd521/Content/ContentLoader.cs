using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Systems.Srd521.Definitions;

namespace Rpg.Systems.Srd521.Content;

/// <summary>Loads the SRD content embedded in this assembly (Data/*.json) into a validated <see cref="RulesCatalog"/>.</summary>
public static class ContentLoader
{
    /// <summary>JSON conventions of the content files: camelCase properties and enum values, comments allowed.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        AllowOutOfOrderMetadataProperties = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private static readonly Lazy<RulesCatalog> Srd = new(LoadSrdUncached);

    /// <summary>The built-in SRD catalog, loaded and validated once.</summary>
    public static RulesCatalog LoadSrd() => Srd.Value;

    private static RulesCatalog LoadSrdUncached()
    {
        var spells = ReadFolder<SpellDefinition>("spells");
        // Spell Scrolls: one item per spell, generated.
        var items = Read<List<ItemDefinition>>("weapons.json")
            .Concat(Read<List<ItemDefinition>>("armor.json"))
            .Concat(Read<List<ItemDefinition>>("gear.json"))
            .Concat(Characters.Crafting.ScrollItems(spells))
            .ToList();
        // Magic items: written ones, then the +1, +2 and +3 weapons, armor and shields.
        items = [.. items, .. ReadFolder<ItemDefinition>("magic-items"), .. Characters.MagicItems.Variants(items)];

        var catalog = new RulesCatalog(
            items,
            Read<List<SpeciesDefinition>>("species.json"),
            Read<List<BackgroundDefinition>>("backgrounds.json"),
            ReadFolder<ClassDefinition>("classes", ClassOrder),
            Read<List<FeatDefinition>>("feats.json"),
            Read<List<LanguageDefinition>>("languages.json"),
            [.. ReadFolder<MonsterDefinition>("monsters", MonsterFileOrder), .. Magic.Summons.StatBlocks],
            spells,
            Read<List<RuleDefinition>>("rules.json"));

        var errors = ContentValidator.Validate(catalog);
        if (errors.Count > 0)
            throw new InvalidDataException("Invalid SRD content:\n- " + string.Join("\n- ", errors));
        return catalog;
    }

    /// <summary>The order classes are offered in (creation, simulations): the four classes of the first adventures first.</summary>
    private static readonly string[] ClassOrder = ["fighter", "rogue", "cleric", "wizard", "barbarian", "paladin", "ranger", "monk", "sorcerer", "warlock", "bard", "druid"];

    /// <summary>Monster files by Challenge Rating, lowest first.</summary>
    private static IComparable MonsterFileOrder(string file) =>
        file.StartsWith("cr-", StringComparison.Ordinal) ? ChallengeRatings.Value(file[3..].Replace('-', '/')) : decimal.MaxValue;

    private static List<T> ReadFolder<T>(string folder, string[] order) =>
        ReadFolder<T>(folder, file => Array.IndexOf(order, file) is var i and >= 0 ? i : int.MaxValue);

    /// <summary>
    /// Every file of a content folder (Data/&lt;folder&gt;/*.json, each a list), merged: by <paramref name="order"/> of the file
    /// names (without extension), else by name.
    /// </summary>
    internal static List<T> ReadFolder<T>(string folder, Func<string, IComparable>? order = null)
    {
        var prefix = $"Rpg.Systems.Srd521.Data.{folder}.";
        var files = typeof(ContentLoader).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
            .Select(n => n[(prefix.Length - folder.Length - 1)..][..^".json".Length])
            .ToList();
        if (files.Count == 0)
            throw new InvalidDataException($"Content folder not found: {folder}.");
        var name = (string file) => file[(folder.Length + 1)..];
        var sorted = order is null ? files.OrderBy(name, StringComparer.Ordinal) : files.OrderBy(f => order(name(f))).ThenBy(name, StringComparer.Ordinal);
        return [.. sorted.SelectMany(f => Read<List<T>>(f + ".json"))];
    }

    internal static T Read<T>(string fileName)
    {
        var resourceName = $"Rpg.Systems.Srd521.Data.{fileName}";
        using var stream = typeof(ContentLoader).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidDataException($"Content resource not found: {resourceName}.");
        try
        {
            return JsonSerializer.Deserialize<T>(stream, JsonOptions)
                ?? throw new InvalidDataException($"{fileName} is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{fileName}: {ex.Message}", ex);
        }
    }
}
