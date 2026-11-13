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
        var spells = Read<List<SpellDefinition>>("spells.json");
        // Spell Scrolls: one item per spell, generated.
        var items = Read<List<ItemDefinition>>("weapons.json")
            .Concat(Read<List<ItemDefinition>>("armor.json"))
            .Concat(Read<List<ItemDefinition>>("gear.json"))
            .Concat(Characters.Crafting.ScrollItems(spells));

        var catalog = new RulesCatalog(
            items,
            Read<List<SpeciesDefinition>>("species.json"),
            Read<List<BackgroundDefinition>>("backgrounds.json"),
            Read<List<ClassDefinition>>("classes.json"),
            Read<List<FeatDefinition>>("feats.json"),
            Read<List<LanguageDefinition>>("languages.json"),
            [.. Read<List<MonsterDefinition>>("monsters.json"), .. Magic.Summons.StatBlocks],
            spells);

        var errors = ContentValidator.Validate(catalog);
        if (errors.Count > 0)
            throw new InvalidDataException("Invalid SRD content:\n- " + string.Join("\n- ", errors));
        return catalog;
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
