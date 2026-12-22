using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Localization;
using Rpg.Systems.Hitloaw.Definitions;

namespace Rpg.Systems.Hitloaw.Characters;

/// <param name="Experience">XP earned since this level was reached.</param>
/// <param name="Drugged">Levels that come from the growth drug: they bring neither HP, MP nor growth.</param>
public sealed record JobLevel(int Level, int Experience = 0, int Drugged = 0);

/// <summary>An item of the story, unknown to the catalog (a letter, a key).</summary>
public sealed record StoryItem(string Name, int Quantity);

/// <summary>Why people are fought, which decides what the law allows (RULES.md, 9.3 and 9.4).</summary>
public enum FightCause { Outlaws, SelfDefense, Duel, War, Unlawful }

/// <summary>Someone at the party's mercy: brought down and alive after a fight, or found wounded in a labyrinth.</summary>
/// <param name="Creature">Their job and level ("warrior-12").</param>
/// <param name="Npc">The NPC of the world they are, when they are one.</param>
/// <param name="Place">Where they lie: they are left behind when the party goes.</param>
/// <param name="Found">Found wounded and alone (RULES.md, 10.5): not an opponent.</param>
/// <param name="FirstAidFailed">Found, and first aid did not help.</param>
public sealed record FallenPerson(LocalizedText Name, string Creature, FightCause Cause, string? Npc = null, string? Place = null, bool Found = false, bool FirstAidFailed = false)
{
    [JsonIgnore]
    public PersonFoe Person => (PersonFoe)Catalog.Instance.FindCreature(Creature)!;
    /// <summary>Nothing protects an Outlaw, whatever the fight was about.</summary>
    [JsonIgnore]
    public bool Outlawed => Cause == FightCause.Outlaws || Person.Job.Id == "outlaw";
    /// <summary>Whether killing or stripping them now is lawful. Defending oneself no longer is a reason once they are down.</summary>
    [JsonIgnore]
    public bool AtMercy => Outlawed || Cause is FightCause.Duel or FightCause.War;
}

/// <summary>A wounded person the party tended and helps out of a labyrinth; <paramref name="Floor"/>: where they were found.</summary>
public sealed record EscortedPerson(LocalizedText Name, int Floor);

/// <summary>A monster bonded by a Beast Tamer (docs/SECRETS.md): its level rises with theirs.</summary>
/// <param name="Level">Its level when bonded.</param>
/// <param name="Since">The tamer's level then.</param>
public sealed record BondedBeast(string Species, int Level, int Since)
{
    [JsonIgnore]
    public int LevelNow { get; init; } = Level;
    [JsonIgnore]
    public LocalizedText Name => Catalog.Instance.Monsters.First(m => m.Id == Species).Name;
}

/// <summary>How far a floor of a labyrinth is explored (RULES.md, 10.2).</summary>
/// <param name="Area">The place that is the floor (<see cref="Rpg.Game.World.Surroundings"/>).</param>
/// <param name="Boxes">Of the progress track: the calm room at 3, the boss room at 6 — the floor is then mapped.</param>
public sealed record FloorTrack(string Area, int Floor, int Boxes)
{
    public const int CalmRoom = 3, Complete = 6;
    public bool Mapped => Boxes >= Complete;
}

/// <summary>The guild's maps of a labyrinth held by the party: the species of floors 1 to <paramref name="ToFloor"/>.</summary>
/// <param name="Area">The labyrinth's place in the game (<see cref="Rpg.Game.World.Surroundings.Area"/>).</param>
public sealed record LabyrinthMap(string Area, int ToFloor);

/// <summary>A boss the party defeated, by labyrinth and floor; <paramref name="Claimed"/>: its first-defeat bounty is paid.</summary>
public sealed record BossRecord(string Area, int Floor, bool Claimed = false);

/// <summary>The labyrinth of a Labyrinth Lord (docs/SECRETS.md, Domain): the one whose heart they spared, before they hold the job.</summary>
/// <param name="Area">Its place in the game (<see cref="Rpg.Game.World.Surroundings.Area"/>).</param>
/// <param name="SeasonEnd">The day the current season of its hunger ends; null: they have not held the job yet, nothing is told nor counted.</param>
/// <param name="Eaten">Charges given to the heart for this season.</param>
/// <param name="Hunger">Seasons in a row it went unfed: at 1 it takes people, from 2 it overflows.</param>
/// <param name="CallDay">The day of the last call.</param>
/// <param name="News">The hunger changed and the player has not been told.</param>
public sealed record Domain(string Area, int Floors, long? SeasonEnd = null, int Eaten = 0, int Hunger = 0, long? CallDay = null, bool News = false)
{
    public const int ChargesPerFloor = 200, SeasonDays = 90;
    [JsonIgnore]
    public int Meal => Floors * ChargesPerFloor;
    /// <summary>Charges still owed for this season.</summary>
    [JsonIgnore]
    public int Owed => Math.Max(0, Meal - Eaten);

    /// <summary>The seasons gone by on <paramref name="day"/>: each one ended unfed is one more of hunger.</summary>
    public Domain On(long day)
    {
        var domain = this;
        while (domain.SeasonEnd is { } end && day >= end)
            domain = domain with { SeasonEnd = end + SeasonDays, Eaten = 0, Hunger = domain.Owed == 0 ? 0 : domain.Hunger + 1, News = domain.News || domain.Owed > 0 };
        return domain;
    }
}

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
    /// <summary>Hunts made on <see cref="HuntDay"/> (two a day at most).</summary>
    public int Hunts { get; init; }
    public long HuntDay { get; init; }
    /// <summary>Part II: the hero came from our world (the game's Isekai option on); <see cref="Arrived"/> once their arrival has been settled.</summary>
    public bool Isekai { get; init; }
    public bool Arrived { get; init; }
    /// <summary>The options bought with bonus points, by id, with their level or points (RULES.md, 13).</summary>
    public IReadOnlyDictionary<string, int> Bonus { get; init; } = new Dictionary<string, int>();
    /// <summary>The items bonus equipment made appear: they vanish when its points are taken back.</summary>
    public IReadOnlyList<string> BonusItems { get; init; } = [];
    /// <summary>What the world begins to suspect of the hero (RULES.md, 14).</summary>
    public int Rumor { get; init; }
    /// <summary>Fights taken part in, to the end.</summary>
    public int Fights { get; init; }
    /// <summary>Monsters finished off, by species.</summary>
    public IReadOnlyDictionary<string, int> Kills { get; init; } = new Dictionary<string, int>();
    /// <summary>Fights won with 1 to 3 HP left, against someone of their level or higher.</summary>
    public int NarrowWins { get; init; }
    /// <summary>Secret jobs whose dream they had.</summary>
    public IReadOnlyList<string> Dreamt { get; init; } = [];
    /// <summary>Isekai: the unlocked jobs the player was told of (<see cref="JobsToAnnounce"/>).</summary>
    public IReadOnlyList<string> Announced { get; init; } = [];
    /// <summary>The Jobless: the party effect chosen, "job:effect", and the skill chosen.</summary>
    public string? ChosenEffect { get; init; }
    public string? ChosenSkill { get; init; }
    /// <summary>The Beast Tamer's monster ally.</summary>
    public BondedBeast? Beast { get; init; }
    /// <summary>The ally as it is now: null when the skill is not active (another job).</summary>
    public BondedBeast? BeastBeside(CharacterStats stats) => stats.Has("bond") && Beast is { } beast ? beast with { LevelNow = Math.Clamp(beast.Level + Math.Max(0, Level - beast.Since), 1, 99) } : null;
    /// <summary>The labyrinth whose heart they spared.</summary>
    public Domain? Domain { get; init; }
    /// <summary>Resident instead of Free (RULES.md, 9.2): bound to a territory, 3 gold of tax, no duel.</summary>
    public bool Resident { get; init; }
    /// <summary>A companion's Trust in the hero, 0 to 5 (RULES.md, 7.2).</summary>
    public int Trust { get; init; } = 1;
    /// <summary>The owner the slave bond on the Soul Card names (<see cref="Rpg.Game.Rules.Party.HeroId"/>: the hero); null: not a slave.</summary>
    public string? Owner { get; init; }
    /// <summary>The day the bond was written, for the owner's tax; null: not counted yet.</summary>
    public long? BondDay { get; init; }
    /// <summary>The will kept on the Soul Card: <see cref="WillFrees"/>, an heir's name, or null (none).</summary>
    public string? Will { get; init; }
    public const string WillFrees = "free";
    /// <summary>The hero's duels that ended with someone spared: draws, which the other side may renew.</summary>
    public IReadOnlyList<string> Draws { get; init; } = [];
    /// <summary>Winters whose tax is paid (RULES.md, 9.2).</summary>
    public int TaxesPaid { get; init; }
    /// <summary>Days of ordinary life not yet worth a level (RULES.md, 5).</summary>
    public int DowntimeDays { get; init; }
    /// <summary>A Dragonkin's: the day they last ate shell-monster meat; null: not counted yet.</summary>
    public long? ShellMealDay { get; init; }
    /// <summary>A Dragonkin who has gone ten days without shell-monster meat: −2 STR and −2 VIT.</summary>
    public bool Hungry { get; init; }
    /// <summary>The day of their last pleasure (<see cref="Deeds.Pleasures"/>, or a Pent-up Strike); null: counted from the next day seen.</summary>
    public long? PleasureDay { get; init; }
    /// <summary>Full days without any pleasure, up to <see cref="MaximumAbstinence"/>: the strength of an Epicurean's Pent-up Strike.</summary>
    public int Abstinence { get; init; }
    public const int MaximumAbstinence = 5;
    /// <summary>The hero's: the floors the party explored.</summary>
    public IReadOnlyList<FloorTrack> Floors { get; init; } = [];
    /// <summary>The hero's: the guild maps the party bought, by labyrinth.</summary>
    public IReadOnlyList<LabyrinthMap> Maps { get; init; } = [];
    /// <summary>The hero's: the bosses the party defeated in a labyrinth, once each (first-defeat bounties, RULES.md 10.3).</summary>
    public IReadOnlyList<BossRecord> Bosses { get; init; } = [];

    /// <summary>Legal standing (RULES.md, 9.3): the Outlaw job is forced on them until a noble or the temple pardons them.</summary>
    public bool Outlaw { get; init; }
    /// <summary>The job they had before, which a pardon gives back.</summary>
    public string? JobBefore { get; init; }
    /// <summary>The hero's: people the party brought down in its last fight, alive and at its mercy.</summary>
    public IReadOnlyList<FallenPerson> Fallen { get; init; } = [];
    /// <summary>The hero's: wounded people the party is helping out of a labyrinth.</summary>
    public IReadOnlyList<EscortedPerson> Escorted { get; init; } = [];

    /// <summary>Doses of the growth drug taken in a life: no effect after <see cref="MaximumDoses"/>.</summary>
    public int Doses { get; init; }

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
    public int Level => ExtraJobs.Count == 0 ? Jobs[ActiveJob].Level : ActiveJobIds.Max(j => Jobs[j].Level);
    /// <summary>The level really lived through: what sets HP, MP and growth.</summary>
    [JsonIgnore]
    public int EarnedLevel => ExtraJobs.Count == 0 ? Math.Max(1, Level - Jobs[ActiveJob].Drugged) : ActiveJobIds.Max(j => Math.Max(1, Jobs[j].Level - Jobs[j].Drugged));

    /// <summary>Isekai, Additional Jobs (RULES.md, 13.6): the other active jobs; the Soul Card shows only the first, <see cref="ActiveJob"/>.</summary>
    public IReadOnlyList<string> ExtraJobs { get; init; } = [];

    /// <summary>Every active job, the first one first: the extra ones only while isekai mode is on and Additional Jobs allows them.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> ActiveJobIds => ExtraJobs.Count == 0 ? [ActiveJob] : [ActiveJob, .. ExtraJobs.Where(j => j != ActiveJob && Jobs.ContainsKey(j)).Take(this.Level(Characters.Isekai.AdditionalJobs))];

    [JsonIgnore]
    public IEnumerable<JobDefinition> ActiveJobs => ActiveJobIds.Select(Catalog.Instance.Job);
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
        return known.BodySlot is { } slot && CanWear(known) && (sheet.Worn(slot) is not { } worn || worn.Powers.Count == 0 && (worn.Tier < known.Tier || (worn.Tier == known.Tier && known.Powers.Count > 0))) && !(slot == Slots.OffHand && Weapon is { TwoHanded: true })
            && !(known.TwoHanded && Worn(Slots.OffHand) is not null)
            ? sheet.Equip(known) : sheet;
    }

    /// <summary>
    /// The catalog item meant by <paramref name="text"/>: one the character has first (an item with several powers, a blank card,
    /// are only known from there), else any.
    /// </summary>
    public ItemDefinition? Find(string? text) => string.IsNullOrWhiteSpace(text) ? null
        : Items.Keys.Contains(text.Trim()) ? Catalog.Instance.Item(text.Trim())
        : Items.Keys.Select(Catalog.Instance.Item).FirstOrDefault(i => SameItemName(text, i)) ?? Catalog.Instance.FindItem(text);

    private static bool SameItemName(string text, ItemDefinition item) => TextKeys.Same(text, item.Name);

    /// <summary>A card no altar has read yet, among those the character has: they all look the same.</summary>
    [JsonIgnore]
    public ItemDefinition? HeldBlankCard => Items.Keys.Select(Catalog.Instance.Item).FirstOrDefault(IsBlankCard);

    private static bool IsBlankCard(ItemDefinition item) => item.BlankCard || item.Id == Catalog.BlankCard;

    /// <summary>A monster card the character has, by its name or its monster's; a blank one by "blank monster card".</summary>
    public ItemDefinition? FindCard(string? text) => Find(text) is { } named && IsBlankCard(named) ? HeldBlankCard
        : Items.Keys.Select(Catalog.Instance.Item).FirstOrDefault(i => i is { CardOf: { } species, BlankCard: false }
            && (i.Id == text?.Trim() || SameItemName(text ?? "", i) || Catalog.Instance.FindMonster(text)?.Id == species));

    /// <summary>How many of the item the character has.</summary>
    public int Count(string item) => Find(item) is { } known ? IsBlankCard(known) ? Items.Where(i => IsBlankCard(Catalog.Instance.Item(i.Key))).Sum(i => i.Value) : Items.GetValueOrDefault(known.Id)
        : StoryItems.FirstOrDefault(i => SameName(i.Name, item))?.Quantity ?? 0;

    /// <summary>Takes items away; the last one is taken off the body. The caller checked <see cref="Count"/>.</summary>
    public CharacterSheet Remove(string item, int quantity)
    {
        if (Find(item) is not { } known)
            return this with { StoryItems = [.. StoryItems.Select(i => SameName(i.Name, item) ? i with { Quantity = i.Quantity - quantity } : i).Where(i => i.Quantity > 0)] };
        // Blank cards all look the same: those asked for may be of several monsters.
        if (IsBlankCard(known) && Items.GetValueOrDefault(known.Id) is var alike && alike < quantity && HeldBlankCard is { } other)
            return alike == 0 ? Remove(other.Id, 1) is var fewer && quantity > 1 ? fewer.Remove(item, quantity - 1) : fewer : Remove(known.Id, alike).Remove(Catalog.BlankCard, quantity - alike);
        var items = new Dictionary<string, int>(Items);
        int left = items.GetValueOrDefault(known.Id) - quantity;
        if (left > 0)
            items[known.Id] = left;
        else
            items.Remove(known.Id);
        return (this with { Items = items, Equipped = left > 0 ? Without(e => e.Key == Slots.OffHand && e.Value == known.Id && CountWorn(known.Id) > left) : Without(e => e.Value == known.Id) }).Settled();
    }

    /// <summary>Double Grip: a two-handed weapon takes one hand.</summary>
    private bool GripsDouble => Job.Skills.Contains("double-grip");

    private bool CanWear(ItemDefinition item) => item is { Kind: ItemKind.Armor, Weight: ArmorWeight.Heavy } ? Job.HeavyArmor : !item.Tower || GripsDouble;

    /// <summary>How many of this item are on the body (two of the same weapon, with Double Grip).</summary>
    public int CountWorn(string id) => Equipped.Values.Count(i => i == id);

    /// <summary>
    /// Whether the off hand holds something it can, given the weapon: with Double Grip, a tower shield or a second two-handed
    /// weapon beside a two-handed weapon; otherwise two hands leave no off hand.
    /// </summary>
    private bool OffHandFits => Worn(Slots.OffHand) is not { } off || (off.Kind == ItemKind.Weapon ? GripsDouble && Weapon is { TwoHanded: true }
        : CanWear(off) && (Weapon is not { TwoHanded: true } || off.Tower));

    /// <summary>What the off hand can no longer hold, or armor too heavy for a new job, goes back to the bag.</summary>
    private CharacterSheet Settled()
    {
        var sheet = OffHandFits ? this : this with { Equipped = Without(e => e.Key == Slots.OffHand) };
        return sheet.Worn(Slots.Body) is { } armor && !CanWear(armor) ? sheet with { Equipped = sheet.Without(e => e.Key == Slots.Body) } : sheet;
    }

    /// <summary>Puts an item on; what the other hand can no longer hold is taken off.</summary>
    public CharacterSheet Equip(ItemDefinition item)
    {
        var slot = item.BodySlot ?? throw new LocalizedException(LocalizedText.Create(l => l.Pick($"{item.Name[l]} : cela ne se porte pas.", $"{item.Name[l]}: this cannot be worn.")));
        if (Items.GetValueOrDefault(item.Id) == 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick($"Vous n'avez pas : {item.Name[l]}.", $"You do not have: {item.Name[l]}.")));
        if (!CanWear(item))
            throw new LocalizedException(item.Tower ? LocalizedText.Create(l => l.Pick($"{item.Name[l]} : seul un Chevalier-dragon peut le porter.", $"{item.Name[l]}: only a Dragon Knight can carry it."))
                : LocalizedText.Create(l => l.Pick($"{item.Name[l]} : trop lourd pour la classe {Job.Name[l]}.", $"{item.Name[l]}: too heavy for the {Job.Name[l]} job.")));
        if (GripsDouble && item is { Kind: ItemKind.Weapon, TwoHanded: true } && Weapon is { TwoHanded: true } && Items[item.Id] > CountWorn(item.Id))
            slot = Slots.OffHand;
        var worn = this with { Equipped = new Dictionary<string, string>(Equipped) { [slot] = item.Id } };
        return slot == Slots.OffHand && !worn.OffHandFits ? worn with { Equipped = worn.Without(e => e.Key == Slots.Weapon) } : worn.Settled();
    }

    public CharacterSheet Unequip(ItemDefinition item) => (this with { Equipped = Without(e => e.Value == item.Id) }).Settled();

    private Dictionary<string, string> Without(Func<KeyValuePair<string, string>, bool> removed) => Equipped.Where(e => !removed(e)).ToDictionary(e => e.Key, e => e.Value);

    private static bool SameName(string a, string b) => TextKeys.Same(a, b);

    // ───── Levels ─────

    /// <summary>Adds XP to every active job (each receives it whole); levels follow at once.</summary>
    public CharacterSheet Earn(int experience) => ActiveJobIds.Aggregate(this, (sheet, id) => sheet.Earn(id, experience));

    private CharacterSheet Earn(string id, int experience)
    {
        if (Catalog.Instance.Job(id).HalfExperience)
            experience /= 2;
        var job = Jobs[id];
        int level = job.Level, xp = job.Experience + experience;
        int divisor = Characters.Isekai.NeedDivisor(this);
        while (level < 99 && xp >= Math.Max(1, Ranks.ExperienceToNext(level) / divisor))
            xp -= Math.Max(1, Ranks.ExperienceToNext(level++) / divisor);
        return this with { Jobs = new Dictionary<string, JobLevel>(Jobs) { [id] = job with { Level = level, Experience = xp } } };
    }

    /// <summary>The growth drug (RULES.md, 8.5): one more level in the active job, up to 99, without its strength; nothing after 50 doses.</summary>
    public CharacterSheet TakeDrug() => Jobs[ActiveJob] is var job && (Doses >= MaximumDoses || job.Level >= 99) ? this with { Doses = Doses + 1 }
        : this with { Doses = Doses + 1, Jobs = new Dictionary<string, JobLevel>(Jobs) { [ActiveJob] = job with { Level = job.Level + 1, Drugged = job.Drugged + 1 } } };

    public const int MaximumDoses = 50;

    /// <summary>Whether <paramref name="job"/> is unlocked: its levels and deeds are there, or it was already held.</summary>
    public bool HasUnlocked(JobDefinition job) => Jobs.ContainsKey(job.Id)
        || ((job.Unlock.Species is not { } people || people == Species) && (job.Unlock.Levels ?? new Dictionary<string, int>()).All(l => Jobs.TryGetValue(l.Key, out var held) && held.Level >= l.Value)
            && (job.Unlock.Deeds ?? []).All(d => Deeds.Contains(d))
            && (job.Unlock.Jobs is not { } count || Catalog.Instance.Jobs.Count(j => j.Unlock.Jobs is null && HasUnlocked(j)) >= count));

    /// <summary>The secret jobs unlocked and never held: those the Oracle gives first, and those a dream announces.</summary>
    public IEnumerable<JobDefinition> SecretsUnlocked => Catalog.Instance.Jobs.Where(j => j.Secret && !Jobs.ContainsKey(j.Id) && HasUnlocked(j));

    /// <summary>Isekai: the jobs unlocked, secret ones included, that the hero neither held nor was told of; none for a native.</summary>
    public IEnumerable<JobDefinition> JobsToAnnounce => !Isekai ? []
        : Catalog.Instance.Jobs.Where(j => j.Id != "outlaw" && !Jobs.ContainsKey(j.Id) && !Announced.Contains(j.Id) && HasUnlocked(j));

    /// <summary>
    /// The game's Isekai option comes on (RULES.md, 12): a hero who never fought wakes up as a level 1 Villager with a club and 3 silver;
    /// one who already lived here keeps what they have and only gains the bonus points.
    /// </summary>
    public CharacterSheet Arrive()
    {
        if (Arrived || Fights > 0)
            return this with { Isekai = true, Arrived = true };
        var fresh = this with
        {
            Isekai = true, Arrived = true, ActiveJob = "villager", Jobs = new Dictionary<string, JobLevel> { ["villager"] = new(1) },
            // What they did as an inhabitant never happened: it unlocks nothing.
            Deeds = [],
            Money = 3 * Terms.CopperPerSilver, Items = new Dictionary<string, int>(), Equipped = new Dictionary<string, string>(), MissingHitPoints = 0, MissingMagicPoints = 0,
        };
        return fresh.Receive("club", 1);
    }

    /// <summary>A crime of blood: the Outlaw job, at level 1 or at the level they already had in it.</summary>
    public CharacterSheet BecomeOutlaw() => Outlaw ? this : (this with { Outlaw = true, JobBefore = ActiveJob }).ChangeJob(Catalog.Instance.Job("outlaw"));

    public CharacterSheet Pardoned() => (this with { Outlaw = false, JobBefore = null }).ChangeJob(Catalog.Instance.Job(JobBefore ?? "villager"));

    /// <summary>The job becomes active, at level 1 or at the level it was left at.</summary>
    public CharacterSheet ChangeJob(JobDefinition job) => (this with
    {
        ActiveJob = job.Id,
        Jobs = Jobs.ContainsKey(job.Id) ? Jobs : new Dictionary<string, JobLevel>(Jobs) { [job.Id] = new JobLevel(1) },
    }).Settled();
}

/// <summary>Deeds asked by the conditions of the jobs. The engine records most of them; the GM those of <see cref="ByGm"/>.</summary>
public static class Deeds
{
    public const string Labyrinth = "labyrinth", Fight = "fight", SwordFight = "sword-fight", BarehandedKill = "barehanded-kill", Sale = "sale",
        Harvest = "harvest", RemedyPlant = "remedy-plant", Combination = "combination", StolenItem = "stolen-item", AttackMagic = "attack-magic", Enlightenment = "enlightenment",
        DoubleHit = "double-hit", LabyrinthKill = "labyrinth-kill", LoneKill = "lone-kill", ForestKill = "forest-kill", AquaticKill = "aquatic-kill", InnSeason = "inn-season",
        Crime = "crime", Bounty = "bounty", PoisonKill = "poison-kill", Appointed = "appointed",
        HeroicRescue = "heroic-rescue", HeroicFirstFight = "heroic-first-fight", TamerMercy = "tamer-mercy", ThreeNarrowWins = "three-narrow-wins",
        GuardianAlone = "guardian-alone", SparedHeart = "spared-heart", Pleasures = "pleasures";

    public static readonly IReadOnlySet<string> All = new HashSet<string>
    {
        Labyrinth, Fight, SwordFight, BarehandedKill, Sale, Harvest, RemedyPlant, Combination, StolenItem, AttackMagic, Enlightenment,
        DoubleHit, LabyrinthKill, LoneKill, ForestKill, AquaticKill, InnSeason, Crime, Bounty, PoisonKill, Appointed,
        HeroicRescue, HeroicFirstFight, TamerMercy, ThreeNarrowWins, GuardianAlone, SparedHeart, Pleasures,
    };

    /// <summary>What the GM records, in neutral words: things anyone may tell, without a word about jobs.</summary>
    public static readonly IReadOnlyList<(string Id, LocalizedText Name)> ByGm =
    [
        (Labyrinth, new("entrer dans un labyrinthe", "entering a labyrinth")),
        (Harvest, new("récolter un champ", "harvesting a field")),
        (RemedyPlant, new("cueillir une plante à remède", "picking a remedy plant")),
        (Combination, new("mêler deux substances", "mixing two substances")),
        (StolenItem, new("prendre ce qui est à autrui", "taking what belongs to someone else")),
        (InnSeason, new("tenir une auberge toute une saison", "running an inn for a whole season")),
        (Appointed, new("recevoir d'un Chevalier la charge d'un village", "receiving the charge of a village from a Knight")),
        (HeroicRescue, new("risquer sa vie pour sauver des gens sans défense", "risking one's life to save people who cannot defend themselves")),
        (SparedHeart, new("épargner le cœur d'un labyrinthe", "sparing the heart of a labyrinth")),
        // The game master decides: the only condition they are told of (GmGuidelines).
        (Pleasures, new("s'abandonner aux plaisirs de la vie", "giving oneself up to the pleasures of life")),
    ];
}
