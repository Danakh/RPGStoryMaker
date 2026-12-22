using System.Collections.Concurrent;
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
    public IReadOnlyList<CardDefinition> Cards { get; }

    /// <summary>The rules as the player's glossary explains them.</summary>
    public IReadOnlyList<RuleDefinition> Rules { get; }

    /// <summary>The species whose card only strengthens another one.</summary>
    public const string Kobold = "kobold-digger";
    public const string BlankCard = "monster-card", BlankCardPrefix = "blank-card-", CardPrefix = "card-", OutlawCardPrefix = "outlaw-card-";
    public const char PowerSeparator = '+';
    private const char GreatMark = '!';

    private readonly ConcurrentDictionary<string, ItemDefinition> _derived = new();
    private readonly Lazy<Dictionary<string, string>> _derivedNames;

    private Catalog()
    {
        Species = Read<SpeciesDefinition>("species");
        Fields = Read<FieldDefinition>("fields");
        Jobs = Read<JobDefinition>("jobs");
        Skills = Read<SkillDefinition>("skills");
        Items = Read<ItemDefinition>("items");
        Monsters = Read<MonsterSpecies>("monsters");
        Cards = Read<CardDefinition>("cards");
        Rules = Read<RuleDefinition>("rules");
        _derivedNames = new(DerivedNames);
        Check();
    }

    public SpeciesDefinition FindSpecies(string id) => Species.First(s => s.Id == id);
    public JobDefinition Job(string id) => (_jobsById ??= Jobs.ToDictionary(j => j.Id))[id];

    private Dictionary<string, JobDefinition>? _jobsById;

    /// <summary>The jobs anyone may name: the secret ones never appear in a list, a prompt or an error (docs/SECRETS.md).</summary>
    public IEnumerable<JobDefinition> KnownJobs => Jobs.Where(j => !j.Secret);
    public SkillDefinition Skill(string id) => Skills.First(s => s.Id == id);
    public ItemDefinition Item(string id) => ItemById(id) ?? throw new InvalidOperationException($"Unknown item \"{id}\".");

    /// <summary>
    /// An item of items.json, or one its id describes, which a save keeps like any other: "copper-short-sword+horned-rabbit" (a
    /// power; "!" after it: fused with a Kobold card), "card-horned-rabbit", "blank-card-horned-rabbit".
    /// </summary>
    private ItemDefinition? ItemById(string id) => Items.FirstOrDefault(i => i.Id == id) ?? (_derived.TryGetValue(id, out var known) ? known
        : Derive(id) is { } item ? _derived.GetOrAdd(id, item) : null);

    private ItemDefinition? Derive(string id)
    {
        foreach (var (prefix, blank) in new[] { (BlankCardPrefix, true), (CardPrefix, false) })
            if (id.StartsWith(prefix, StringComparison.Ordinal) && Monsters.FirstOrDefault(m => m.Id == id[prefix.Length..]) is { } species)
            {
                var blankCard = Items.First(i => i.Id == BlankCard);
                return blank ? blankCard with { Id = id, CardOf = species.Id, BlankCard = true }
                    : new ItemDefinition(id, ItemKind.Goods, LocalizedText.Create(l => l.Pick($"Carte de monstre ({species.Name[l]})", $"Monster card ({species.Name[l]})")),
                        species.Id == Kobold ? 5_000 : Cards.FirstOrDefault(c => c.Id == species.Id)?.Price / 2 ?? 500) { CardOf = species.Id };
            }
        if (id.StartsWith(OutlawCardPrefix, StringComparison.Ordinal) && int.TryParse(id[OutlawCardPrefix.Length..], out int rank) && rank is >= 1 and <= 10)
            return new ItemDefinition(id, ItemKind.Goods, new("Carte d'âme d'un Hors-la-loi", "Soul Card of an Outlaw"), 0) { BountyRank = rank };
        var parts = id.Split(PowerSeparator);
        if (parts.Length < 2 || Items.FirstOrDefault(i => i.Id == parts[0]) is not { Host: { } host } bare)
            return null;
        var item = bare;
        foreach (var part in parts.Skip(1))
        {
            var power = new ItemPower(Cards.FirstOrDefault(c => c.Id == part.TrimEnd(GreatMark))!, part.EndsWith(GreatMark));
            if (power.Card is null || !Accepts(item, power.Card))
                return null;
            item = item with { Powers = [.. item.Powers, power] };
        }
        var powers = item.Powers;
        return item with
        {
            Id = id,
            Recipe = null,
            Price = bare.Price + powers.Sum(p => p.Card.Price * (p.Great ? 3 : 1)),
            Name = LocalizedText.Create(l => bare.Name[l] + " " + string.Join(l.Pick(" et ", " and "), powers.Select(p => (p.Great ? p.Card.GreatMark : p.Card.Mark)[l]))),
        };
    }

    /// <summary>Whether the card has a power for this item, which does not have it yet and may still have a slot.</summary>
    public static bool Accepts(ItemDefinition item, CardDefinition card) =>
        item.Host is { } host && card.On.Contains(host) && item.Powers.Count < item.MaximumCardSlots && item.Powers.All(p => p.Card != card);

    /// <summary>The item once the card is fused into it.</summary>
    public ItemDefinition Fused(ItemDefinition item, CardDefinition card, bool great) => Item($"{item.Id}{PowerSeparator}{card.Id}{(great ? GreatMark : "")}");

    /// <summary>Names of the items with one power and of the cards, for whoever writes them out (the GM, a shop).</summary>
    private Dictionary<string, string> DerivedNames()
    {
        var names = new Dictionary<string, string>();
        var powered = Items.Where(i => i.Host is not null).SelectMany(i => Cards.Where(c => Accepts(i, c)).SelectMany(c => new[] { Fused(i, c, false), Fused(i, c, true) }));
        foreach (var item in powered.Concat(Monsters.Select(m => Item(CardPrefix + m.Id))))
            foreach (var name in new[] { item.Name.French, item.Name.English })
                names.TryAdd(TextKeys.Normalize(name), item.Id);
        return names;
    }

    /// <summary>An item by its id or its name in either language (case and accents ignored); null when unknown.</summary>
    public ItemDefinition? FindItem(string? text) => Find(Items, text, i => i.Id, i => i.Name)
        ?? (string.IsNullOrWhiteSpace(text) ? null : ItemById(text.Trim()) ?? (_derivedNames.Value.TryGetValue(TextKeys.Normalize(text), out var id) ? Item(id)
            // An item with several powers: known by name once somebody has it.
            : _derived.Values.FirstOrDefault(i => i.Powers.Count > 1 && TextKeys.Same(text, i.Name))));
    public FieldDefinition? FindField(string? text) => Find(Fields, text, f => f.Id, f => f.Name);
    public JobDefinition? FindJob(string? text) => Find(KnownJobs.ToList(), text, j => j.Id, j => j.Name);
    public MonsterSpecies? FindMonster(string? text) => Find(Monsters, text, m => m.Id, m => m.Name);

    /// <summary>The monster of id "kobold-digger-2" or "boss-kobold-digger-2", or the person of id "warrior-12"; null when there is none.</summary>
    public IFoe? FindCreature(string id)
    {
        bool guardian = id.StartsWith(MonsterStats.GuardianPrefix, StringComparison.Ordinal), boss = guardian || id.StartsWith(MonsterStats.BossPrefix, StringComparison.Ordinal);
        var rest = guardian ? id[MonsterStats.GuardianPrefix.Length..] : boss ? id[MonsterStats.BossPrefix.Length..] : id;
        int dash = rest.LastIndexOf('-');
        if (dash > 0 && !boss && int.TryParse(rest[(dash + 1)..], out int years) && years is >= 1 and <= PersonFoe.MaximumLevel && Jobs.FirstOrDefault(j => j.Id == rest[..dash] && !j.Secret) is { } job)
            return new PersonFoe(job, years);
        return dash > 0 && int.TryParse(rest[(dash + 1)..], out int level) && level is >= MonsterStats.MinimumLevel and <= MonsterStats.DeepestFloor
            && Monsters.FirstOrDefault(m => m.Id == rest[..dash]) is { } species && Walks(species, level, boss) ? new MonsterStats(species, level, boss, guardian) : null;
    }

    /// <summary>Whether a species is found on a floor: those of its band and the three below, then again 33 floors deeper; outside, any monster is level 1, but no boss.</summary>
    public static bool Walks(MonsterSpecies species, int floor, bool boss) => MonsterStats.CycleOf(species, floor) is not null || (floor == 1 && !boss);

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
        Unique("rules", Rules.Select(s => s.Id));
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
        errors.AddRange(Items.SelectMany(i => (i.Recipe?.Keys ?? []).Where(m => Items.All(x => x.Id != m)).Select(m => $"{i.Id}: unknown material \"{m}\".")));
        errors.AddRange(Cards.Where(c => Monsters.All(m => m.Id != c.Id) || c.On.Count == 0).Select(c => $"card {c.Id}: unknown species, or nothing to fuse it with."));
        if (errors.Count > 0)
            throw new InvalidDataException("Invalid Hitloaw content:\n- " + string.Join("\n- ", errors));
    }
}
