namespace Rpg.Systems.Srd521.Definitions;

/// <summary>All game content definitions, indexed by id. Built by Rpg.Content; immutable once loaded.</summary>
public sealed class RulesCatalog
{
    public IReadOnlyDictionary<string, ItemDefinition> Items { get; }
    public IReadOnlyDictionary<string, SpeciesDefinition> Species { get; }
    public IReadOnlyDictionary<string, BackgroundDefinition> Backgrounds { get; }
    public IReadOnlyDictionary<string, ClassDefinition> Classes { get; }
    public IReadOnlyDictionary<string, FeatDefinition> Feats { get; }
    public IReadOnlyDictionary<string, LanguageDefinition> Languages { get; }
    public IReadOnlyDictionary<string, MonsterDefinition> Monsters { get; }
    public IReadOnlyDictionary<string, SpellDefinition> Spells { get; }
    /// <summary>The SRD's "Rules Glossary": reference text the player browses, not rules the engine reads.</summary>
    public IReadOnlyDictionary<string, RuleDefinition> Rules { get; }

    public RulesCatalog(
        IEnumerable<ItemDefinition> items,
        IEnumerable<SpeciesDefinition> species,
        IEnumerable<BackgroundDefinition> backgrounds,
        IEnumerable<ClassDefinition> classes,
        IEnumerable<FeatDefinition> feats,
        IEnumerable<LanguageDefinition> languages,
        IEnumerable<MonsterDefinition>? monsters = null,
        IEnumerable<SpellDefinition>? spells = null,
        IEnumerable<RuleDefinition>? rules = null)
    {
        Items = Index(items, i => i.Id, "item");
        Species = Index(species, s => s.Id, "species");
        Backgrounds = Index(backgrounds, b => b.Id, "background");
        Classes = Index(classes, c => c.Id, "class");
        Feats = Index(feats, f => f.Id, "feat");
        Languages = Index(languages, l => l.Id, "language");
        Monsters = Index(monsters ?? [], m => m.Id, "monster");
        Spells = Index(spells ?? [], s => s.Id, "spell");
        Rules = Index(rules ?? [], r => r.Id, "rule");
    }

    /// <summary>Spells of a class spell list ("cleric", "wizard", "druid") at a level (0 = cantrips), by name.</summary>
    public IEnumerable<SpellDefinition> SpellsOf(string list, int level) =>
        Spells.Values.Where(s => s.Level == level && s.Lists.Contains(list)).OrderBy(s => s.Name.English, StringComparer.Ordinal);

    public T Item<T>(string id) where T : ItemDefinition =>
        Items.TryGetValue(id, out var item) && item is T typed
            ? typed
            : throw new KeyNotFoundException($"{typeof(T).Name} not found: \"{id}\".");

    public IEnumerable<T> ItemsOf<T>() where T : ItemDefinition => Items.Values.OfType<T>();

    private static Dictionary<string, T> Index<T>(IEnumerable<T> values, Func<T, string> key, string label)
    {
        var dictionary = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            if (!dictionary.TryAdd(key(value), value))
                throw new InvalidOperationException($"Duplicate {label} id: \"{key(value)}\".");
        }
        return dictionary;
    }
}
