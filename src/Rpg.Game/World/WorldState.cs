using System.Text.Json;
using System.Text.Json.Serialization;
using Rpg.Localization;

namespace Rpg.Game.World;

/// <summary>
/// Structured state of the story world, maintained by the engine from the GM's actions and injected into every GM prompt.
/// Names and descriptions are written by the GM in the game's language.
/// </summary>
public sealed class WorldState
{
    public string? CurrentLocationId { get; set; }
    public List<Location> Locations { get; init; } = [];
    public List<Npc> Npcs { get; init; } = [];
    public List<Quest> Quests { get; init; } = [];
    public List<Faction> Factions { get; init; } = [];
    /// <summary>What the hero is known for (option threats); none in older saves.</summary>
    public List<Standing> Standings { get; init; } = [];

    /// <summary>The game's threats option, mirrored by the engine: the GM sees the factions' threats and reputation only while it is on.</summary>
    public bool ThreatsShown { get; set; }
    /// <summary>Established facts the GM must stay consistent with.</summary>
    public List<Fact> Facts { get; init; } = [];

    /// <summary>Deep copy (used to validate a batch of actions without touching the real state).</summary>
    public WorldState Clone() => JsonSerializer.Deserialize<WorldState>(JsonSerializer.Serialize(this))!;

    public Location? CurrentLocation => Locations.FirstOrDefault(l => l.Id == CurrentLocationId);

    public Location? LocationById(string? id) => id is null ? null : Locations.FirstOrDefault(l => l.Id == id);

    /// <summary>The places containing <paramref name="location"/>, from the closest one.</summary>
    public IEnumerable<Location> Ancestors(Location location)
    {
        var seen = new HashSet<string> { location.Id };
        for (var parent = LocationById(location.ParentId); parent is not null && seen.Add(parent.Id); parent = LocationById(parent.ParentId))
            yield return parent;
    }

    /// <summary>Places reachable from <paramref name="location"/> (links in both directions) and the places it contains, with the travel when known.</summary>
    public IEnumerable<(Location Place, string? Travel)> Nearby(Location location)
    {
        var seen = new HashSet<string> { location.Id };
        foreach (var link in location.Links)
        {
            if (LocationById(link.To) is { } other && seen.Add(other.Id))
                yield return (other, link.Travel);
        }
        foreach (var other in Locations)
        {
            if (other.Links.FirstOrDefault(k => k.To == location.Id) is { } back && seen.Add(other.Id))
                yield return (other, back.Travel);
        }
        foreach (var child in Locations.Where(c => c.ParentId == location.Id))
        {
            if (seen.Add(child.Id))
                yield return (child, null);
        }
    }

    /// <summary>
    /// The shortest known way from <paramref name="from"/> to <paramref name="to"/> (fewest stages): through links in both
    /// directions and between a place and the places containing or contained by it. Each stage is the place reached and
    /// the travel to it ("" when unknown). Empty when they are the same place, null when no known way joins them.
    /// A region is an area, not a stage: a way never goes through one (it may start or end there).
    /// </summary>
    public IReadOnlyList<(Location Place, string Travel)>? Route(Location from, Location to) => Routes(from, to).GetValueOrDefault(to.Id);

    /// <summary>
    /// The <see cref="Route"/> from <paramref name="from"/> to every place a known way leads to, by id; with
    /// <paramref name="to"/>, the search stops there.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<(Location Place, string Travel)>> Routes(Location from, Location? to = null)
    {
        var reached = new Dictionary<string, IReadOnlyList<(Location Place, string Travel)>>(StringComparer.Ordinal) { [from.Id] = [] };
        var queue = new Queue<Location>([from]);
        while (queue.TryDequeue(out var place) && place.Id != to?.Id)
        {
            // An area is where a way ends, never a stage of it.
            if (place.Kind == Settings.LocationKind.Region && place.Id != from.Id)
                continue;
            var next = Nearby(place).Select(n => (n.Place, Travel: n.Travel ?? ""));
            if (LocationById(place.ParentId) is { } parent)
                next = next.Append((parent, ""));
            foreach (var (other, travel) in next)
                if (!reached.ContainsKey(other.Id))
                {
                    reached[other.Id] = [.. reached[place.Id], (other, travel)];
                    queue.Enqueue(other);
                }
        }
        return reached;
    }

    /// <summary>The land of a place (<see cref="Rules.Terrain"/> id): its own, else that of the nearest place containing it.</summary>
    public string? TerrainOf(Location? place)
    {
        for (int depth = 0; place is not null && depth < 16; depth++, place = LocationById(place.ParentId))
            if (place.Terrain is { } terrain)
                return terrain;
        return null;
    }

    /// <summary>The outermost place of the same land containing <paramref name="place"/>, itself included; null when its land is unknown.</summary>
    public Location? AreaOf(Location? place)
    {
        if (TerrainOf(place) is not { } land)
            return null;
        for (int depth = 0; depth < 16 && LocationById(place!.ParentId) is { } parent && TerrainOf(parent) == land; depth++)
            place = parent;
        return place;
    }

    /// <summary>The land crossed going from <paramref name="from"/> to <paramref name="to"/>: the link's (either way), else the land of the place reached.</summary>
    public string? TerrainBetween(Location from, Location to) =>
        from.Links.FirstOrDefault(k => k.To == to.Id)?.Terrain ?? to.Links.FirstOrDefault(k => k.To == from.Id)?.Terrain ?? TerrainOf(to);

    /// <summary>
    /// The light at the current place right now (the scene's, the hour's for a place under the sky), set by the engine before
    /// each prompt; null: the place's own (<see cref="Location.Light"/>). Not saved.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public LightLevel? CurrentLight { get; set; }

    /// <summary>The land at the current place (<see cref="TerrainOf"/>, as the rule system defines it), set by the engine before each prompt. Not saved.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public Rules.Terrain? CurrentTerrain { get; set; }

    /// <summary>The light at <paramref name="place"/> as the GM must describe it now.</summary>
    public LightLevel LightOf(Location place) => place.Id == CurrentLocationId && CurrentLight is { } now ? now : place.Light;

    public Location? FindLocation(string name) => Locations.FirstOrDefault(l => SameName(l.Name, name));

    /// <summary>
    /// The place named <paramref name="name"/>; else the only place with the same core name (<see cref="PlaceCore"/>): models
    /// dress a known place's name up ("Harvest Temple" for "The Harvest Temple", "Crypt of Melissa — The sealed crypt…",
    /// "The Lake Road (west of Mistmere)"). Only for a move with no description (<see cref="GameMaster.WorldActions.Destination"/>):
    /// with one, "Mistmere — the harbor" may well be a new place.
    /// </summary>
    public Location? FindLocationLoosely(string name)
    {
        if (FindLocation(name) is { } location)
            return location;
        var core = PlaceCore(name);
        if (core.Length == 0)
            return null;
        var candidates = Locations.Where(l => PlaceCore(l.Name) == core).Take(2).ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    /// <summary>
    /// A place name without what models add to it: what follows a dash, a colon or an opening bracket, and a leading article
    /// (English or French); normalized like <see cref="SameName"/>.
    /// </summary>
    internal static string PlaceCore(string name)
    {
        var cut = System.Text.RegularExpressions.Regex.Split(name, @"\s[—–-]\s|\s?:\s|\(")[0];
        cut = System.Text.RegularExpressions.Regex.Replace(cut.Trim(), @"^(?i:the|an?|les?|la|une?|des)\s+|^(?i:l)['’]\s*", "");
        return TextKeys.Normalize(cut);
    }

    /// <summary>
    /// The NPC named <paramref name="name"/>; else the only NPC whose name holds every word of it ("Pell" for "Pell le colporteur",
    /// "Roderic" for "Capitaine Roderic"): models shorten names, and a second NPC would split one person's memory.
    /// </summary>
    public Npc? FindNpc(string name)
    {
        if (Npcs.FirstOrDefault(n => SameName(n.Name, name)) is { } npc)
            return npc;
        // Short words ("le", "de") are dropped, numbers are kept: "Bandit (3)" is not "Bandit (2)".
        var words = NameWords(name).Where(w => w.Length >= 3 || w.All(char.IsAsciiDigit)).ToList();
        if (words.Count == 0)
            return null;
        var candidates = Npcs.Where(n => NameWords(n.Name).ToHashSet(StringComparer.Ordinal) is var own && words.All(own.Contains)).Take(2).ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    /// <summary>The NPCs with the character (npc_follow): they go where the character goes.</summary>
    public IEnumerable<Npc> Party => Npcs.Where(n => n.Following && n.Status == NpcStatus.Alive);

    internal static IEnumerable<string> NameWords(string name) =>
        TextKeys.Words(name);

    public Quest? FindQuest(string title) => Quests.FirstOrDefault(q => SameName(q.Title, title));

    /// <summary>
    /// The subject a name refers to — a known NPC ("npc:&lt;id&gt;"), place ("location:&lt;id&gt;") or quest ("quest:&lt;id&gt;") —, null when unknown.
    /// </summary>
    public string? SubjectOf(string name) =>
        FindNpc(name) is { } npc ? Fact.NpcSubject(npc.Id)
        : FindLocation(name) is { } location ? Fact.LocationSubject(location.Id)
        : FindQuest(name) is { } quest ? Fact.QuestSubject(quest.Id)
        : null;

    /// <summary>Name of a subject (<see cref="SubjectOf"/>), null when it no longer exists.</summary>
    public string? SubjectName(string subject) => subject.Split(':', 2) switch
    {
        ["npc", var id] => Npcs.FirstOrDefault(n => n.Id == id)?.Name,
        ["location", var id] => LocationById(id)?.Name,
        ["quest", var id] => Quests.FirstOrDefault(q => q.Id == id)?.Title,
        _ => null,
    };

    /// <summary>Names match regardless of case, accents, spaces and punctuation.</summary>
    public static bool SameName(string a, string b) => TextKeys.Same(a, b);

    /// <summary>
    /// The initial state of a game in <paramref name="setting"/>: its places, factions, NPCs (unmet) and facts in
    /// <paramref name="language"/>; the campaign's starting place is the current one.
    /// </summary>
    public static WorldState From(Settings.ResolvedSetting setting, Language language)
    {
        var world = new WorldState
        {
            Locations = [.. setting.Locations.Select(l => new Location
            {
                Id = l.Id,
                SourceId = l.Id,
                Name = l.Name[language],
                Description = l.Description[language],
                Kind = l.Kind,
                Light = l.Light,
                ParentId = l.Parent,
                Terrain = l.Terrain,
                Rules = l.Rules,
                Links = [.. l.Links.Select(k => new LocationLink(k.To, k.Travel[language], k.Terrain))],
                Secret = l.Secret?[language],
                Visited = false,
            })],
            Factions = [.. setting.Factions.Select(f => new Faction
            {
                Id = f.Id,
                SourceId = f.Id,
                Name = f.Name[language],
                Description = f.Description[language],
                Secret = f.Secret?[language],
                Threat = f.Threat is { } threat ? Threat.Of(threat, language) : null,
            })],
            Standings = [.. setting.Standings.Select(s => Standing.Of(s, language))],
            // Those an event brings in are not in the world before it.
            Npcs = [.. setting.Npcs.Where(n => !setting.Events.Any(e => e.Cast.Contains(n.Id))).Select(n => NpcOf(n, language))],
            Facts = [.. setting.Facts.Select(f => new Fact(f[language]))],
        };
        foreach (var place in setting.Locations.Where(p => p.Items.Count > 0))
            world.LocationById(place.Id)!.Furnish(place.Items, language, holderName: id => setting.FindNpc(id)?.Name[language]);
        CampaignGlossary.KnowAtStart(world, setting.Known);
        if (setting.Campaign?.Start is { } start && world.LocationById(start) is { } here)
        {
            world.CurrentLocationId = here.Id;
            here.Visited = true;
        }
        return world;
    }

    /// <summary>An NPC of the setting as they enter the world, not met yet.</summary>
    public static Npc NpcOf(Settings.SettingNpc n, Language language) => new()
    {
        Id = n.Id,
        SourceId = n.Id,
        Name = n.Name[language],
        Description = n.Description[language],
        Attitude = n.Attitude,
        Status = n.Status,
        LocationId = n.Location,
        Factions = [.. n.Factions],
        Secret = n.Secret?[language],
        Creature = n.Creature,
        RecruitClass = n.Recruit?.Class[language],
        RecruitTerms = n.Recruit?.Terms?[language],
        RecruitCost = n.Recruit?.Price(),
        RecruitOptions = n.Recruit?.OptionsIn(language),
        Shop = NpcShop.From(n.Shop, language),
        Met = false,
        Relations = [.. n.Relations.Select(r => new NpcRelation(r.Npc, r.Relation[language]))],
    };

    /// <summary>Unique id derived from a name.</summary>
    public static string NewId(string name, IEnumerable<string> existing)
    {
        var taken = existing.ToHashSet(StringComparer.Ordinal);
        var slug = TextKeys.Normalize(name);
        if (slug.Length == 0)
            slug = "x";
        var id = slug;
        for (int i = 2; taken.Contains(id); i++)
            id = $"{slug}-{i}";
        return id;
    }
}

/// <summary>
/// An established fact, possibly about subjects (NPCs, places, quests: <see cref="WorldState.SubjectOf"/>) so that the GM's
/// prompt shows it when they matter. Read from older saves as a plain string.
/// </summary>
[JsonConverter(typeof(FactJsonConverter))]
public sealed record Fact(string Text, IReadOnlyList<string> Subjects, int Chapter = 0)
{
    public Fact(string text) : this(text, []) { }

    public static string NpcSubject(string id) => "npc:" + id;

    public static string LocationSubject(string id) => "location:" + id;

    public static string QuestSubject(string id) => "quest:" + id;

    public bool Equals(Fact? other) => other is not null && Text == other.Text && Chapter == other.Chapter && Subjects.SequenceEqual(other.Subjects);

    public override int GetHashCode() => HashCode.Combine(Text, Chapter);
}

/// <summary>A fact as an object { text, subjects, chapter }, or a plain string (saves made before facts had subjects).</summary>
public sealed class FactJsonConverter : JsonConverter<Fact>
{
    public override Fact Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return new Fact(reader.GetString()!);
        using var document = JsonDocument.ParseValue(ref reader);
        string text = "";
        List<string> subjects = [];
        int chapter = 0;
        foreach (var property in document.RootElement.EnumerateObject())
        {
            switch (property.Name.ToLowerInvariant())
            {
                case "text": text = property.Value.GetString() ?? ""; break;
                case "subjects": subjects = [.. property.Value.EnumerateArray().Select(s => s.GetString()).OfType<string>()]; break;
                case "chapter": chapter = property.Value.GetInt32(); break;
            }
        }
        return new Fact(text, subjects, chapter);
    }

    public override void Write(Utf8JsonWriter writer, Fact value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("text", value.Text);
        writer.WriteStartArray("subjects");
        foreach (var subject in value.Subjects)
            writer.WriteStringValue(subject);
        writer.WriteEndArray();
        writer.WriteNumber("chapter", value.Chapter);
        writer.WriteEndObject();
    }
}

public sealed class Location
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; set; }
    /// <summary>Id of the place in the world or campaign it comes from (<see cref="Settings.SettingLocation"/>); null when created during play.</summary>
    public string? SourceId { get; init; }
    public Settings.LocationKind Kind { get; set; }
    public string? ParentId { get; set; }
    public List<LocationLink> Links { get; init; } = [];
    /// <summary>For the GM only.</summary>
    public string? Secret { get; set; }
    /// <summary>The character has been there. Places of the world start unvisited.</summary>
    public bool Visited { get; set; } = true;
    /// <summary>
    /// The character knows of the place without having been there (the content's "known", <c>create_location</c>, its name
    /// heard in the narration): with the visited places, the campaign glossary (<see cref="CampaignGlossary"/>).
    /// </summary>
    public bool Known { get; set; }
    /// <summary>In the campaign glossary: visited or known.</summary>
    [JsonIgnore]
    public bool InGlossary => Visited || Known;
    /// <summary>The place was destroyed during the game (burnt, collapsed…): it remains, as ruins.</summary>
    public bool Destroyed { get; set; }
    /// <summary>The light there now (content, then the GM: change_location, update_location; an adventure scene's own light).</summary>
    public LightLevel Light { get; set; }

    /// <summary>Id of the land there (<see cref="Rules.Terrain"/>: forest, road…); null when the content does not say.</summary>
    public string? Terrain { get; set; }
    /// <summary>The ground of the fights there, drawn during the game by the author model (<see cref="Settings.MapWriter"/>); null: none yet.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Settings.TacticalMapDefinition? Map { get; set; }
    /// <summary>Items lying there (from the content, or left by the character with leave_item), until taken: shown to the GM.</summary>
    public List<PlacedItem> Items { get; init; } = [];
    /// <summary>The rule system's own data about the place (<see cref="Settings.SettingLocation.Rules"/>); null: none.</summary>
    public System.Text.Json.JsonElement? Rules { get; init; }
    /// <summary>The content listed the notable items of this place: the GM is told not to invent others.</summary>
    public bool Furnished { get; set; }

    /// <summary>Puts items of the content here (a place of the world, an adventure scene) in <paramref name="language"/>.</summary>
    /// <param name="checkOnly">Ids of hidden items only a planned check reveals.</param>
    /// <param name="holderName">The name of the NPC carrying an item (<see cref="Settings.SettingItem.Holder"/>), from their id.</param>
    public void Furnish(IEnumerable<Settings.SettingItem> items, Language language, IReadOnlySet<string>? checkOnly = null, Func<string, string?>? holderName = null)
    {
        foreach (var item in items)
            Items.Add(new PlacedItem(item.Name[language], item.Quantity, item.Spot?[language], item.Id, item.Hidden, checkOnly?.Contains(item.Id) == true,
                item.Holder is { } holder ? holderName?.Invoke(holder) ?? holder : null));
        Furnished = true;
    }

    /// <summary>
    /// The item named <paramref name="name"/> left here; else the only one whose name holds every significant word of it
    /// ("calice" for "Calice d'argent").
    /// </summary>
    public PlacedItem? FindItem(string name)
    {
        var visible = Items.Where(i => !i.Hidden).ToList();
        if (visible.FirstOrDefault(i => WorldState.SameName(i.Name, name)) is { } item)
            return item;
        var words = WorldState.NameWords(name).Where(w => w.Length >= 3).ToList();
        if (words.Count == 0)
            return null;
        var candidates = visible.Where(i => WorldState.NameWords(i.Name).ToHashSet(StringComparer.Ordinal) is var own && words.All(own.Contains)).Take(2).ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }
}

/// <summary>An item lying in a place.</summary>
/// <param name="Name">In the game's language.</param>
/// <param name="Spot">Where exactly ("sur l'autel"), null when not said.</param>
/// <param name="Id">Id of the content's item (<see cref="Settings.SettingItem"/>); null for an item left by the character.</param>
/// <param name="Hidden">Not found yet: the GM only knows something is hidden at <paramref name="Spot"/>.</param>
/// <param name="CheckOnly">Hidden, and only a planned check reveals it (searching the spot does not).</param>
/// <param name="Holder">
/// Name of the NPC carrying it (content's <see cref="Settings.SettingItem.Holder"/>): it passes to the character when the NPC
/// gives, sells or loses it; once the NPC is dead it lies on their body.
/// </param>
public sealed record PlacedItem(string Name, int Quantity = 1, string? Spot = null, string? Id = null, bool Hidden = false, bool CheckOnly = false,
    string? Holder = null);

/// <param name="To">Id of the other place.</param>
/// <param name="Travel">Narrative travel time and means.</param>
/// <param name="Terrain">Id of the land crossed on the way (<see cref="Rules.Terrain"/>); null: the land of the place reached.</param>
public sealed record LocationLink(string To, string Travel, string? Terrain = null);

public sealed class Faction
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; set; }
    public string? SourceId { get; init; }
    public string? Secret { get; set; }

    /// <summary>What the faction pursues (option threats); null: nothing that moves on its own.</summary>
    public Threat? Threat { get; set; }

    /// <summary>The character's reputation with the faction (option threats), <see cref="Threat.MinReputation"/> to <see cref="Threat.MaxReputation"/>.</summary>
    public int Reputation { get; set; }
}

/// <summary>
/// A faction's goal in steps with its clock (option threats, <see cref="GameEngine"/>): <see cref="Progress"/> counts game minutes
/// toward the next step — time passing, and a share of a step per failed roll of the character —; each step reached is told to the GM.
/// </summary>
public sealed class Threat
{
    public const int MaxDays = 60, MinReputation = -3, MaxReputation = 3;

    /// <summary>Failed rolls of the character worth a step (<see cref="Failures"/>), unless the content says otherwise.</summary>
    public const int DefaultFailures = 4;

    public required string Name { get; init; }
    public required List<string> Steps { get; init; }
    public int MinutesPerStep { get; init; } = 7 * GameTime.MinutesPerDay;
    /// <summary>How many steps are reached.</summary>
    public int Reached { get; set; }
    public long Progress { get; set; }
    /// <summary>What reaching a step changes (<see cref="Settings.SettingThreat.Effects"/>); none for a threat of the GM's.</summary>
    public List<Settings.ThreatStepEffects> Effects { get; init; } = [];
    /// <summary>Starts over once its last step is reached (<see cref="Settings.SettingThreat.Repeats"/>).</summary>
    public bool Repeats { get; init; }
    /// <summary>Id of the standing that drives the clock (<see cref="Settings.SettingThreat.DrivenBy"/>).</summary>
    public string? DrivenBy { get; init; }
    /// <summary>Failed rolls of the character worth a step (<see cref="Settings.SettingThreat.Failures"/>); 0: they do not matter.</summary>
    public int Failures { get; init; } = DefaultFailures;
    /// <summary>What puts an end to it (<see cref="Settings.SettingThreat.Until"/>); none for a threat of the GM's.</summary>
    public List<Settings.WorldCondition> Until { get; init; } = [];
    /// <summary>The hero put an end to it: it does not move any more.</summary>
    public bool Ended { get; set; }

    public static Threat Of(Settings.SettingThreat written, Language language) => new()
    {
        Name = written.Name[language],
        Steps = [.. written.Steps.Select(s => s[language])],
        MinutesPerStep = written.Days * GameTime.MinutesPerDay,
        Effects = [.. written.Effects],
        Repeats = written.Repeats,
        DrivenBy = written.DrivenBy,
        Failures = written.Failures,
        Until = [.. written.Until],
    };

    public bool Done => Reached >= Steps.Count;

    /// <summary>Its clock moves.</summary>
    [JsonIgnore]
    public bool Running => !Done && !Ended;

    /// <summary>The name of a reputation with a faction (<see cref="Faction.Reputation"/>), from sworn enemy (−3) to devoted (+3).</summary>
    public static LocalizedText ReputationLabel(int reputation) => reputation switch
    {
        <= -3 => new("ennemi juré", "sworn enemy"),
        -2 => new("hostile", "hostile"),
        -1 => new("méfiant", "wary"),
        0 => new("neutre", "neutral"),
        1 => new("bien vu", "well regarded"),
        2 => new("allié", "ally"),
        _ => new("dévoué", "devoted"),
    };
}

/// <summary>Whether a nonplayer character is still part of the story.</summary>
public enum NpcStatus
{
    Alive,
    Dead,
    Missing,
}

/// <summary>Attitude of a nonplayer character toward the player character.</summary>
public enum NpcAttitude
{
    Friendly,
    Indifferent,
    Hostile,
}

public sealed class Npc
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; set; }
    public NpcAttitude Attitude { get; set; } = NpcAttitude.Indifferent;
    /// <summary>Where the NPC was last seen (for a companion: where the character is).</summary>
    public string? LocationId { get; set; }
    /// <summary>The NPC goes along with the character (npc_follow), until they leave the party, die or go missing.</summary>
    public bool Following { get; set; }
    /// <summary>
    /// A companion of the player character (<see cref="GameSession.Companions"/>): a character of the rule system who always
    /// follows them and fights at their side. The GM may have them speak and act, but not leave, die or go missing: the
    /// rules decide (a companion killed in a fight dies).
    /// </summary>
    public bool Companion { get; set; }
    public List<string> Notes { get; init; } = [];
    /// <summary>Id of the NPC in the world or campaign it comes from (<see cref="Settings.SettingNpc"/>); null when created during play.</summary>
    public string? SourceId { get; init; }
    public NpcStatus Status { get; set; } = NpcStatus.Alive;
    /// <summary>The character has met the NPC. NPCs of the world start unmet; the GM's create_npc or update_npc introduces them.</summary>
    public bool Met { get; set; } = true;
    /// <summary>
    /// The character has heard of the NPC without meeting them (the content's "known", their name heard in the narration or
    /// from an NPC): with the NPCs met, the campaign glossary (<see cref="CampaignGlossary"/>).
    /// </summary>
    public bool Known { get; set; }
    /// <summary>In the campaign glossary: met or known.</summary>
    [JsonIgnore]
    public bool InGlossary => Met || Known;
    public List<string> Factions { get; init; } = [];
    /// <summary>For the GM only: what the NPC knows or hides.</summary>
    public string? Secret { get; set; }
    /// <summary>Id of a creature of the rule system giving the NPC's statistics.</summary>
    public string? Creature { get; set; }
    /// <summary>
    /// The light source the NPC holds lit (a follower carrying a torch: <c>npc_light</c>), named as the rule system names it
    /// in the game's language (<see cref="Rules.IGameRules.LightSources"/>); null when none.
    /// </summary>
    public string? Light { get; set; }
    /// <summary>
    /// The class the NPC gets if they join the party (<see cref="Settings.SettingNpc.Recruit"/>), in the game's language:
    /// they would come along if asked. Null: not looking for a party.
    /// </summary>
    public string? RecruitClass { get; set; }
    /// <summary>What a recruit asks or why they would come along (<see cref="Settings.SettingRecruit.Terms"/>).</summary>
    public string? RecruitTerms { get; set; }
    /// <summary>
    /// The price of the hire (<see cref="Settings.SettingRecruit.Cost"/>): the rule system's action the engine applies to the hero
    /// when the recruit joins. Null: no price.
    /// </summary>
    public Rules.GmAction? RecruitCost { get; set; }
    /// <summary>What the content fixes of a recruit's sheet (<see cref="Settings.SettingRecruit.Options"/>), in the game's language; null: nothing.</summary>
    public Dictionary<string, string>? RecruitOptions { get; set; }

    /// <summary>The NPC keeps a shop (<see cref="Settings.SettingNpc.Shop"/>): what they sell; null: not a merchant.</summary>
    public NpcShop? Shop { get; set; }

    /// <summary>Takes a recruit written in content (an adventure's NPC entering the world), in <paramref name="language"/>.</summary>
    public void TakeRecruit(Settings.SettingRecruit? recruit, Language language)
    {
        if (recruit is null || RecruitClass is not null)
            return;
        RecruitClass = recruit.Class[language];
        RecruitTerms = recruit.Terms?[language];
        RecruitCost = recruit.Price();
        RecruitOptions = recruit.OptionsIn(language);
    }
    /// <summary>Gives the NPC the shop written by content (an adventure's NPC entering the world) unless they keep one already.</summary>
    public void TakeShop(Settings.SettingShop? shop, Language language) => Shop ??= NpcShop.From(shop, language);
    /// <summary>What the NPC knows (learned during the game), for the GM: they can only say what they know.</summary>
    public List<string> Knows { get; init; } = [];
    /// <summary>What the NPC told the player character, with when: they remember it and do not contradict it.</summary>
    public List<NpcTold> Told { get; init; } = [];
    /// <summary>How the NPC relates to other NPCs.</summary>
    public List<NpcRelation> Relations { get; init; } = [];
}

/// <summary>Something an NPC told the player character, in chapter <paramref name="Chapter"/>, scene <paramref name="Scene"/> (0: unknown).</summary>
public sealed record NpcTold(string Text, int Chapter = 0, int Scene = 0);

/// <param name="Npc">Id of the other NPC.</param>
/// <param name="Relation">What links them, from this NPC's side ("her brother", "owes him money").</param>
public sealed record NpcRelation(string Npc, string Relation);

/// <summary>
/// A merchant's shop in the game (<see cref="Npc.Shop"/>): the items they sell, with how many are left, and their services in
/// the game's language. <see cref="ShopStock.Label"/> is filled by the engine from the rule system's prices.
/// </summary>
public sealed class NpcShop
{
    public List<ShopStock> Stock { get; init; } = [];
    public string? Services { get; set; }
    /// <summary>The services the engine sells for them (buy_service), by the rule system's ids; empty in games saved before 2026-12-20.</summary>
    public List<ShopService> Offers { get; init; } = [];

    public static NpcShop? From(Settings.SettingShop? shop, Language language) => shop is null ? null : new NpcShop
    {
        Stock = [.. shop.Stock.Select(s => new ShopStock { Item = s.Item, Quantity = s.Quantity })],
        Services = shop.Services?[language],
        Offers = [.. (shop.Offers ?? []).Select(o => new ShopService { Service = o })],
    };
}

/// <summary>A service a merchant sells through the engine (<see cref="Rules.TradeService"/>).</summary>
public sealed class ShopService
{
    /// <summary>The service's id in the rule system.</summary>
    public required string Service { get; init; }
    /// <summary>The service and its price in the game's language, for the GM ("Inn Stay (Modest) (5 SP per person)"); null until the engine sets it.</summary>
    public string? Label { get; set; }
}

/// <summary>An item a merchant sells.</summary>
public sealed class ShopStock
{
    /// <summary>The item's id (or name) in the rule system's catalog.</summary>
    public required string Item { get; init; }
    /// <summary>How many are left; null: as many as wanted.</summary>
    public int? Quantity { get; set; }
    /// <summary>The item and its price in the game's language, for the GM ("Longsword (15 GP)"); null until the engine sets it.</summary>
    public string? Label { get; set; }
}

public enum QuestStatus
{
    Active,
    Completed,
    Failed,
}

public sealed class Quest
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public QuestStatus Status { get; set; } = QuestStatus.Active;
    public List<string> Notes { get; init; } = [];
}
