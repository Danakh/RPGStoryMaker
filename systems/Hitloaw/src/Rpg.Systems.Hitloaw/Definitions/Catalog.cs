using System.Text.Json;
using Rpg.Game.Adventures;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Characters;

namespace Rpg.Systems.Hitloaw.Definitions;

/// <summary>The content of Content/Data, read once and checked: invalid content throws.</summary>
public sealed class Catalog
{
    private static readonly Lazy<Catalog> Loaded = new(() => new Catalog());

    public static Catalog Instance => Loaded.Value;

    public IReadOnlyList<SpeciesDefinition> Species { get; }
    public IReadOnlyList<FieldDefinition> Fields { get; }
    public IReadOnlyList<JobDefinition> Jobs { get; }
    public IReadOnlyList<SkillDefinition> Skills { get; }
    public IReadOnlyList<ItemDefinition> Items { get; }
    public IReadOnlyList<MonsterSpecies> Monsters { get; }

    private Catalog()
    {
        Species = Read<SpeciesDefinition>("species");
        Fields = Read<FieldDefinition>("fields");
        Jobs = Read<JobDefinition>("jobs");
        Skills = Read<SkillDefinition>("skills");
        Items = Read<ItemDefinition>("items");
        Monsters = Read<MonsterSpecies>("monsters");
        Check();
    }

    public SpeciesDefinition FindSpecies(string id) => Species.First(s => s.Id == id);
    public JobDefinition Job(string id) => Jobs.First(j => j.Id == id);
    public SkillDefinition Skill(string id) => Skills.First(s => s.Id == id);
    public ItemDefinition Item(string id) => Items.First(i => i.Id == id);

    /// <summary>An item by its id or its name in either language (case and accents ignored); null when unknown.</summary>
    public ItemDefinition? FindItem(string? text) => Find(Items, text, i => i.Id, i => i.Name);
    public FieldDefinition? FindField(string? text) => Find(Fields, text, f => f.Id, f => f.Name);
    public JobDefinition? FindJob(string? text) => Find(Jobs, text, j => j.Id, j => j.Name);
    public MonsterSpecies? FindMonster(string? text) => Find(Monsters, text, m => m.Id, m => m.Name);

    /// <summary>The monster of id "kobold-digger-2" or "boss-kobold-digger-2"; null when there is none.</summary>
    public MonsterStats? FindCreature(string id)
    {
        bool boss = id.StartsWith(MonsterStats.BossPrefix, StringComparison.Ordinal);
        var rest = boss ? id[MonsterStats.BossPrefix.Length..] : id;
        int dash = rest.LastIndexOf('-');
        return dash > 0 && int.TryParse(rest[(dash + 1)..], out int level) && level is >= MonsterStats.MinimumLevel and <= MonsterStats.MaximumLevel
            && Monsters.FirstOrDefault(m => m.Id == rest[..dash]) is { } species && Walks(species, level, boss) ? new MonsterStats(species, level, boss) : null;
    }

    /// <summary>Whether a species is found on a floor: those of its band and the three below; outside, any monster is level 1, but no boss.</summary>
    public static bool Walks(MonsterSpecies species, int floor, bool boss) => (floor >= species.FirstFloor && floor <= species.LastFloor) || (floor == 1 && !boss);

    private static T? Find<T>(IEnumerable<T> items, string? text, Func<T, string> id, Func<T, LocalizedText> name) where T : class
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return items.FirstOrDefault(i => id(i) == text.Trim()) ?? items.FirstOrDefault(i => TextKeys.Same(text, name(i)));
    }

    private static List<T> Read<T>(string file)
    {
        var name = $"Rpg.Systems.Hitloaw.Data.{file}.json";
        using var stream = typeof(Catalog).Assembly.GetManifestResourceStream(name) ?? throw new InvalidDataException($"Missing content: {name}.");
        try
        {
            return JsonSerializer.Deserialize<List<T>>(stream, Adventure.JsonOptions) ?? throw new InvalidDataException($"{file}.json is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{file}.json: {ex.Message}", ex);
        }
    }

    private void Check()
    {
        var errors = new List<string>();
        void Unique(string what, IEnumerable<string> ids) =>
            errors.AddRange(ids.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => $"{what}: duplicate id \"{g.Key}\"."));
        Unique("species", Species.Select(s => s.Id));
        Unique("fields", Fields.Select(s => s.Id));
        Unique("jobs", Jobs.Select(s => s.Id));
        Unique("skills", Skills.Select(s => s.Id));
        Unique("items", Items.Select(s => s.Id));
        Unique("monsters", Monsters.Select(s => s.Id));
        foreach (var job in Jobs)
        {
            errors.AddRange(job.Skills.Where(id => Skills.All(s => s.Id != id)).Select(id => $"{job.Id}: unknown skill \"{id}\"."));
            errors.AddRange(job.Fields.Where(id => Fields.All(f => f.Id != id)).Select(id => $"{job.Id}: unknown field \"{id}\"."));
            errors.AddRange((job.Unlock.Levels?.Keys ?? []).Where(id => Jobs.All(j => j.Id != id)).Select(id => $"{job.Id}: unknown job \"{id}\"."));
            errors.AddRange((job.Unlock.Deeds ?? []).Where(id => !Deeds.All.Contains(id)).Select(id => $"{job.Id}: unknown deed \"{id}\"."));
            errors.AddRange(job.Effects.Keys.Where(k => k is not ("hp" or "mp") && !Enum.TryParse<Stat>(k, ignoreCase: true, out _)).Select(k => $"{job.Id}: unknown effect \"{k}\"."));
            if (job.Unlock.Species is { } people && Species.All(s => s.Id != people))
                errors.Add($"{job.Id}: unknown species \"{people}\".");
            if (job.Growth.Count != 2)
                errors.Add($"{job.Id}: a job has two growth attributes.");
        }
        errors.AddRange(Monsters.SelectMany(m => new[] { m.Drop, m.RareDrop, m.Boss?.Drop }.OfType<string>().Where(id => Items.All(i => i.Id != id)).Select(id => $"{m.Id}: unknown drop \"{id}\".")));
        errors.AddRange(Items.Where(i => i.Kind == ItemKind.Weapon && (i.Die < 4 || i.Weapon is null)).Select(i => $"{i.Id}: a weapon needs a die and a kind."));
        errors.AddRange(Items.Where(i => i.Remedy is { } remedy && Items.All(m => m.Id != remedy || m.Kind != ItemKind.Medicine)).Select(i => $"{i.Id}: unknown medicine \"{i.Remedy}\"."));
        if (errors.Count > 0)
            throw new InvalidDataException("Invalid Hitloaw content:\n- " + string.Join("\n- ", errors));
    }
}
