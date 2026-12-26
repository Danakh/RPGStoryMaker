using System.Text.Json;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.Storage;
using Rpg.Localization;

namespace Rpg.Game.Settings;

/// <summary>
/// The worlds, campaigns and adventures a game can be created with: those shipped with the rule system
/// (<see cref="IGameRules.Worlds"/>…, bilingual) then the player's own, one JSON document each (texts as plain strings,
/// "language" required) in the "worlds", "campaigns" and "adventures" collections of the player's <see cref="IDocumentStore"/>.
/// An invalid player document is skipped and reported in <see cref="Errors"/>.
/// </summary>
public sealed class SettingLibrary
{
    private readonly IGameRules _rules;
    private readonly List<string> _errors = [];
    private readonly IDocumentStore _store;
    /// <summary>Document (its id in the kind's collection) of each piece of player content loaded, by kind and id.</summary>
    private readonly Dictionary<(ContentKind, string), string> _files = [];
    private readonly List<WorldDefinition> _worlds;
    private readonly List<CampaignDefinition> _campaigns;
    private readonly List<Adventure> _adventures;
    /// <summary>A copy made by <see cref="DryRun"/>: saving only changes the lists in memory.</summary>
    private readonly bool _dryRun;

    public SettingLibrary(IGameRules rules, IDocumentStore store)
    {
        _rules = rules;
        _store = store;

        var worlds = rules.Worlds.ToList();
        foreach (var (document, world) in Load<WorldDefinition>(Collections.Worlds))
        {
            if (Check(document, world.Id, world.Language, worlds.Select(w => w.Id), world.Validate(rules)))
            {
                worlds.Add(world);
                _files[(ContentKind.World, world.Id)] = document;
            }
        }
        _worlds = worlds;

        var adventures = rules.Adventures.ToList();
        foreach (var (document, adventure) in Load<Adventure>(Collections.Adventures))
        {
            if (Check(document, adventure.Id, adventure.Language, adventures.Select(a => a.Id), adventure.Validate(rules, FindWorldById)))
            {
                adventures.Add(adventure);
                _files[(ContentKind.Adventure, adventure.Id)] = document;
            }
        }
        _adventures = adventures;

        var campaigns = rules.Campaigns.ToList();
        foreach (var (document, campaign) in Load<CampaignDefinition>(Collections.Campaigns))
        {
            var errors = campaign.Validate(worlds.FirstOrDefault(w => w.Id == campaign.World), id => adventures.FirstOrDefault(a => a.Id == id), rules);
            if (Check(document, campaign.Id, campaign.Language, campaigns.Select(c => c.Id), errors))
            {
                campaigns.Add(campaign);
                _files[(ContentKind.Campaign, campaign.Id)] = document;
            }
        }
        _campaigns = campaigns;
    }

    private SettingLibrary(SettingLibrary source)
    {
        _rules = source._rules;
        _store = source._store;
        _errors = [.. source._errors];
        _files = new(source._files);
        _worlds = [.. source._worlds];
        _campaigns = [.. source._campaigns];
        _adventures = [.. source._adventures];
        _dryRun = true;
    }

    /// <summary>
    /// A copy in memory where <see cref="Save(WorldDefinition)"/>… check and add content without writing any file: to
    /// check several pieces of content that refer to one another (a world and its campaign) before saving them for real.
    /// </summary>
    public SettingLibrary DryRun() => new(this);

    /// <summary>The content of this kind and id is the player's (a stored document), not the rule system's.</summary>
    public bool IsPlayerContent(ContentKind kind, string id) => _files.ContainsKey((kind, id));

    /// <summary>The player's own content (not the system's): kind, id, title and language.</summary>
    public IReadOnlyList<(ContentKind Kind, string Id, LocalizedText Title, Language Language)> PlayerContent =>
    [
        .. Worlds.Where(w => _files.ContainsKey((ContentKind.World, w.Id))).Select(w => (ContentKind.World, w.Id, w.Title, w.Language!.Value)),
        .. Campaigns.Where(c => _files.ContainsKey((ContentKind.Campaign, c.Id))).Select(c => (ContentKind.Campaign, c.Id, c.Title, c.Language!.Value)),
        .. Adventures.Where(a => _files.ContainsKey((ContentKind.Adventure, a.Id))).Select(a => (ContentKind.Adventure, a.Id, a.Title, a.Language!.Value)),
    ];

    /// <summary>Deletes a piece of the player's content (games already started keep their copy).</summary>
    public void Delete(ContentKind kind, string id)
    {
        if (!_files.TryGetValue((kind, id), out var document))
            throw new LocalizedException(
                $"Aucun contenu à vous de type {ContentKinds.Name(kind).French} avec l'id « {id} ».",
                $"No {ContentKinds.Name(kind).English} of yours with the id \"{id}\".");
        _store.Delete(CollectionOf(kind), document);
        _files.Remove((kind, id));
    }

    /// <summary>Where the player's worlds are kept, to tell the user (likewise for the two others).</summary>
    public string WorldsLocation => _store.Describe(Collections.Worlds);
    public string CampaignsLocation => _store.Describe(Collections.Campaigns);
    public string AdventuresLocation => _store.Describe(Collections.Adventures);

    public IReadOnlyList<WorldDefinition> Worlds => _worlds;
    /// <summary>By starting level (stable: the system's before the player's at the same level).</summary>
    public IReadOnlyList<CampaignDefinition> Campaigns => [.. _campaigns.OrderBy(c => c.Level)];
    public IReadOnlyList<Adventure> Adventures => _adventures;

    /// <summary>Player files that could not be loaded: "&lt;file&gt;: &lt;error&gt;" (developer-facing, in English).</summary>
    public IReadOnlyList<string> Errors => _errors;

    private WorldDefinition? FindWorldById(string id) => Worlds.FirstOrDefault(w => w.Id == id);

    /// <summary>By id or title (case and accents ignored).</summary>
    public WorldDefinition FindWorld(string idOrTitle) =>
        Find(Worlds, idOrTitle, w => w.Id, w => w.Title)
        ?? throw new LocalizedException($"Monde inconnu : « {idOrTitle} ».", $"Unknown world: \"{idOrTitle}\".");

    public CampaignDefinition FindCampaign(string idOrTitle) =>
        Find(Campaigns, idOrTitle, c => c.Id, c => c.Title)
        ?? throw new LocalizedException($"Campagne inconnue : « {idOrTitle} ».", $"Unknown campaign: \"{idOrTitle}\".");

    public Adventure FindAdventure(string idOrTitle) =>
        Find(Adventures, idOrTitle, a => a.Id, a => a.Title)
        ?? throw new LocalizedException($"Aventure inconnue : « {idOrTitle} ».", $"Unknown adventure: \"{idOrTitle}\".");

    /// <summary>
    /// What a new game copies: a campaign (its world and adventures), a world alone (free play in it), an adventure
    /// alone, or nothing (null). With a campaign, <paramref name="adventure"/> picks the adventure to start with.
    /// An adventure written for a world (<see cref="Adventure.World"/>) is played in it.
    /// </summary>
    /// <returns>The setting, and the adventure to start with (null: the campaign's first one, or none).</returns>
    public (GameSetting? Setting, Adventure? Adventure) Setup(string? world, string? campaign, string? adventure)
    {
        world = Blank(world);
        campaign = Blank(campaign);
        adventure = Blank(adventure);
        if (campaign is not null)
        {
            var definition = FindCampaign(campaign);
            if (world is not null && FindWorld(world).Id != definition.World)
                throw new LocalizedException(
                    $"La campagne « {definition.Id} » se joue dans le monde « {definition.World} ».",
                    $"The campaign \"{definition.Id}\" is played in the world \"{definition.World}\".");
            var setting = new GameSetting
            {
                World = FindWorld(definition.World),
                Campaign = definition,
                Adventures = [.. definition.AllAdventures().Select(FindAdventure)],
            };
            if (adventure is null)
                return (setting, null);
            var first = FindAdventure(adventure);
            return setting.FindAdventure(first.Id) is not null
                ? (setting, first)
                : throw new LocalizedException(
                    $"L'aventure « {first.Id} » ne fait pas partie de la campagne « {definition.Id} ».",
                    $"The adventure \"{first.Id}\" is not part of the campaign \"{definition.Id}\".");
        }
        var chosen = adventure is null ? null : FindAdventure(adventure);
        if (chosen?.World is { } written)
        {
            if (world is not null && FindWorld(world).Id != written)
                throw new LocalizedException(
                    $"L'aventure « {chosen.Id} » se joue dans le monde « {written} ».",
                    $"The adventure \"{chosen.Id}\" is played in the world \"{written}\".");
            world = written;
        }
        if (world is not null)
            return (new GameSetting { World = FindWorld(world), Adventures = chosen is null ? [] : [chosen] }, chosen);
        return (null, chosen);
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static T? Find<T>(IEnumerable<T> items, string idOrTitle, Func<T, string> id, Func<T, LocalizedText> title) where T : class
    {
        var key = TextKeys.Normalize(idOrTitle);
        return items.FirstOrDefault(i => id(i) == idOrTitle)
            ?? items.FirstOrDefault(i => TextKeys.Normalize(id(i)) == key || TextKeys.Normalize(title(i).French) == key || TextKeys.Normalize(title(i).English) == key);
    }

    /// <summary>The valid documents of a collection, with their id in it. Errors start with the document's id ("isle: …").</summary>
    private IEnumerable<(string Document, T Item)> Load<T>(string collection) where T : class
    {
        foreach (var document in _store.List(collection))
        {
            T? item = null;
            try
            {
                item = JsonSerializer.Deserialize<T>(_store.Read(collection, document.Id) ?? "null", Adventure.PlayerJsonOptions);
                if (item is null)
                    _errors.Add($"{document.Id}: empty document.");
            }
            catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or NotSupportedException)
            {
                _errors.Add($"{document.Id}: {ex.Message}");
            }
            if (item is not null)
                yield return (document.Id, item);
        }
    }

    private bool Check(string document, string id, Language? language, IEnumerable<string> existing, IReadOnlyList<string> errors)
    {
        var all = errors.ToList();
        if (language is null)
            all.Insert(0, "content written by a player must declare its \"language\" (\"fr\" or \"en\").");
        if (existing.Contains(id))
            all.Add($"the id \"{id}\" is already used.");
        foreach (var error in all)
            _errors.Add($"{document}: {error}");
        return all.Count == 0;
    }

    /// <summary>Checks then saves a player's world (one language) in the store; the library then holds it.</summary>
    public void Save(WorldDefinition world)
    {
        var path = Save(world.Id, world.Language, world, world.Validate(_rules), _rules.Worlds.Select(w => w.Id));
        Register(_worlds, world, w => w.Id, ContentKind.World, path);
    }

    /// <summary>Checks then saves a player's campaign (one language) in the store; the library then holds it.</summary>
    public void Save(CampaignDefinition campaign)
    {
        var path = Save(campaign.Id, campaign.Language, campaign,
            campaign.Validate(Worlds.FirstOrDefault(w => w.Id == campaign.World), id => Adventures.FirstOrDefault(a => a.Id == id), _rules),
            _rules.Campaigns.Select(c => c.Id));
        Register(_campaigns, campaign, c => c.Id, ContentKind.Campaign, path);
    }

    /// <summary>Checks then saves a player's adventure (one language) in the store; the library then holds it.</summary>
    public void Save(Adventure adventure)
    {
        var path = Save(adventure.Id, adventure.Language, adventure, adventure.Validate(_rules, FindWorldById), _rules.Adventures.Select(a => a.Id));
        Register(_adventures, adventure, a => a.Id, ContentKind.Adventure, path);
    }

    private void Register<T>(List<T> items, T item, Func<T, string> id, ContentKind kind, string path)
    {
        var index = items.FindIndex(i => id(i) == id(item));
        if (index >= 0)
            items[index] = item;
        else
            items.Add(item);
        _files[(kind, id(item))] = path;
    }

    /// <returns>The document written (or that would be, in a <see cref="DryRun"/>).</returns>
    private string Save<T>(string id, Language? language, T item, IReadOnlyList<string> errors, IEnumerable<string> systemIds)
    {
        var all = errors.ToList();
        if (language is null)
            all.Insert(0, "content written by a player must declare its language.");
        if (systemIds.Contains(id))
            all.Add($"the id \"{id}\" is used by the rule system's content.");
        if (all.Count > 0)
            throw new LocalizedException(LocalizedText.Create(l => l.Pick("Contenu invalide :\n- ", "Invalid content:\n- ") + string.Join("\n- ", all)));
        var kind = KindOf(item);
        var document = _files.TryGetValue((kind, id), out var existing) ? existing : id;
        if (!_dryRun)
            _store.Write(CollectionOf(kind), document, JsonSerializer.Serialize(item, Adventure.PlayerJsonOptions));
        return document;
    }

    private static string CollectionOf(ContentKind kind) => kind switch
    {
        ContentKind.World => Collections.Worlds,
        ContentKind.Campaign => Collections.Campaigns,
        _ => Collections.Adventures,
    };

    private static ContentKind KindOf(object? item) => item switch
    {
        WorldDefinition => ContentKind.World,
        CampaignDefinition => ContentKind.Campaign,
        _ => ContentKind.Adventure,
    };
}
