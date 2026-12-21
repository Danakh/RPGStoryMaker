using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Characters;

/// <param name="Experience">XP earned since this level was reached.</param>
public sealed record JobLevel(int Level, int Experience = 0);

/// <summary>An item of the story, unknown to the catalog (a letter, a key).</summary>
public sealed record StoryItem(string Name, int Quantity);

/// <summary>
/// What a character is and has, as saved: choices and state, never a derived number (<see cref="CharacterStats"/> computes
/// them). HP and MP are kept as what is missing, so that a level or a party effect needs no adjustment.
/// </summary>
public sealed record CharacterSheet
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Species { get; init; }
    /// <summary>Attributes after creation, without growth nor party effects.</summary>
    public required IReadOnlyDictionary<Stat, int> Attributes { get; init; }
    public required string ActiveJob { get; init; }
    /// <summary>Level of every job ever held.</summary>
    public required IReadOnlyDictionary<string, JobLevel> Jobs { get; init; }
    /// <summary>A native's trade: a field of aptitude as long as they are a Villager.</summary>
    public string? Trade { get; init; }
    /// <summary>Home village and the person who matters, in the player's words.</summary>
    public string? Origin { get; init; }

    public int MissingHitPoints { get; init; }
    public int MissingMagicPoints { get; init; }
    public bool Dead { get; init; }
    /// <summary>Rank of what poisoned the character; 0: not Poisoned.</summary>
    public int Poison { get; init; }
    /// <summary>Minutes since the poison last bit, outside fights.</summary>
    public int PoisonMinutes { get; init; }
    /// <summary>Pauses taken on <see cref="PauseDay"/> (two a day at most).</summary>
    public int Pauses { get; init; }
    public long PauseDay { get; init; }

    /// <summary>In copper.</summary>
    public long Money { get; init; }
    /// <summary>Catalog items by id, equipped ones included.</summary>
    public IReadOnlyDictionary<string, int> Items { get; init; } = new Dictionary<string, int>();
    public IReadOnlyList<StoryItem> StoryItems { get; init; } = [];
    /// <summary>Item id by slot of the body (<see cref="Slots"/>).</summary>
    public IReadOnlyDictionary<string, string> Equipped { get; init; } = new Dictionary<string, string>();
    /// <summary>Charges of the mana stone; null: no stone.</summary>
    public int? ManaStone { get; init; }

    /// <summary>Deeds that count for unlocking jobs (<see cref="Characters.Deeds"/>). Never shown: nobody is told.</summary>
    public IReadOnlyList<string> Deeds { get; init; } = [];

    [JsonIgnore]
    public int Level => Jobs[ActiveJob].Level;
    [JsonIgnore]
    public JobDefinition Job => Catalog.Instance.Job(ActiveJob);
    [JsonIgnore]
    public ItemDefinition? Weapon => Worn(Slots.Weapon);

    public ItemDefinition? Worn(string slot) => Equipped.TryGetValue(slot, out var id) ? Catalog.Instance.Item(id) : null;

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public CharacterSheet With(string deed) => Deeds.Contains(deed) ? this : this with { Deeds = [.. Deeds, deed] };

    // ───── Items ─────

    /// <summary>
    /// Adds an item: a catalog item by its id, anything else as a story item. Equipment better than what its slot holds is put on
    /// at once (nobody keeps a sword in the bag to fight with a club).
    /// </summary>
    public CharacterSheet Receive(string item, int quantity)
    {
        if (Catalog.Instance.FindItem(item) is not { } known)
        {
            var name = StoryItems.FirstOrDefault(i => SameName(i.Name, item))?.Name ?? item.Trim();
            int had = StoryItems.FirstOrDefault(i => i.Name == name)?.Quantity ?? 0;
            return this with { StoryItems = [.. StoryItems.Where(i => i.Name != name), new StoryItem(name, had + quantity)] };
        }
        var sheet = this with { Items = new Dictionary<string, int>(Items) { [known.Id] = Items.GetValueOrDefault(known.Id) + quantity } };
        return known.BodySlot is { } slot && (sheet.Worn(slot) is not { } worn || worn.Tier < known.Tier) && !(slot == Slots.OffHand && Weapon is { TwoHanded: true })
            && !(known.TwoHanded && Worn(Slots.OffHand) is not null)
            ? sheet.Equip(known) : sheet;
    }

    /// <summary>How many of the item the character has.</summary>
    public int Count(string item) => Catalog.Instance.FindItem(item) is { } known ? Items.GetValueOrDefault(known.Id)
        : StoryItems.FirstOrDefault(i => SameName(i.Name, item))?.Quantity ?? 0;

    /// <summary>Takes items away; the last one is taken off the body. The caller checked <see cref="Count"/>.</summary>
    public CharacterSheet Remove(string item, int quantity)
    {
        if (Catalog.Instance.FindItem(item) is not { } known)
            return this with { StoryItems = [.. StoryItems.Select(i => SameName(i.Name, item) ? i with { Quantity = i.Quantity - quantity } : i).Where(i => i.Quantity > 0)] };
        var items = new Dictionary<string, int>(Items);
        int left = items.GetValueOrDefault(known.Id) - quantity;
        if (left > 0)
            items[known.Id] = left;
        else
            items.Remove(known.Id);
        return this with { Items = items, Equipped = left > 0 ? Equipped : Without(e => e.Value == known.Id) };
    }

    /// <summary>Puts an item on; two hands leave no off hand.</summary>
    public CharacterSheet Equip(ItemDefinition item)
    {
        var slot = item.BodySlot ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{item.Name[l]} : cela ne se porte pas.", $"{item.Name[l]}: this cannot be worn.")));
        if (Items.GetValueOrDefault(item.Id) == 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Vous n'avez pas : {item.Name[l]}.", $"You do not have: {item.Name[l]}.")));
        var equipped = Without(e => (item.TwoHanded && e.Key == Slots.OffHand) || (slot == Slots.OffHand && e.Key == Slots.Weapon && Catalog.Instance.Item(e.Value).TwoHanded));
        equipped[slot] = item.Id;
        return this with { Equipped = equipped };
    }

    public CharacterSheet Unequip(ItemDefinition item) => this with { Equipped = Without(e => e.Value == item.Id) };

    private Dictionary<string, string> Without(Func<KeyValuePair<string, string>, bool> removed) => Equipped.Where(e => !removed(e)).ToDictionary(e => e.Key, e => e.Value);

    private static bool SameName(string a, string b) => TextKeys.Normalize(a) == TextKeys.Normalize(b);

    // ───── Levels ─────

    /// <summary>Adds XP to the active job; levels follow at once.</summary>
    public CharacterSheet Earn(int experience)
    {
        var job = Jobs[ActiveJob];
        int level = job.Level, xp = job.Experience + experience;
        while (level < 99 && xp >= Ranks.ExperienceToNext(level))
            xp -= Ranks.ExperienceToNext(level++);
        return this with { Jobs = new Dictionary<string, JobLevel>(Jobs) { [ActiveJob] = new JobLevel(level, xp) } };
    }

    /// <summary>Whether <paramref name="job"/> is unlocked: its levels and deeds are there, or it was already held.</summary>
    public bool HasUnlocked(JobDefinition job) => Jobs.ContainsKey(job.Id)
        || ((job.Unlock.Levels ?? new Dictionary<string, int>()).All(l => Jobs.TryGetValue(l.Key, out var held) && held.Level >= l.Value)
            && (job.Unlock.Deeds ?? []).All(d => Deeds.Contains(d)));

    /// <summary>The job becomes active, at level 1 or at the level it was left at.</summary>
    public CharacterSheet ChangeJob(JobDefinition job) => this with
    {
        ActiveJob = job.Id,
        Jobs = Jobs.ContainsKey(job.Id) ? Jobs : new Dictionary<string, JobLevel>(Jobs) { [job.Id] = new JobLevel(1) },
    };
}

/// <summary>Deeds asked by the conditions of the jobs. The engine records most of them; the GM those of <see cref="ByGm"/>.</summary>
public static class Deeds
{
    public const string Labyrinth = "labyrinth", Fight = "fight", SwordFight = "sword-fight", BarehandedKill = "barehanded-kill", Sale = "sale",
        Harvest = "harvest", RemedyPlant = "remedy-plant", Combination = "combination", StolenItem = "stolen-item", AttackMagic = "attack-magic", Enlightenment = "enlightenment";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        Labyrinth, Fight, SwordFight, BarehandedKill, Sale, Harvest, RemedyPlant, Combination, StolenItem, AttackMagic, Enlightenment,
    };

    /// <summary>What the GM records, in neutral words: things anyone may tell, without a word about jobs.</summary>
    public static readonly IReadOnlyList<(string Id, LocalizedText Name)> ByGm =
    [
        (Labyrinth, new("entrer dans un labyrinthe", "entering a labyrinth")),
        (Harvest, new("récolter un champ", "harvesting a field")),
        (RemedyPlant, new("cueillir une plante à remède", "picking a remedy plant")),
        (Combination, new("mêler deux substances", "mixing two substances")),
        (StolenItem, new("prendre ce qui est à autrui", "taking what belongs to someone else")),
    ];
}
