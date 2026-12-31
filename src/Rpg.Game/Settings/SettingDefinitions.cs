using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Rpg.Game.Adventures;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Settings;

// Frozen content of the "setting" levels above the written adventures (the book bought in a shop, or written by the
// player with an assistant and saved): a world, and campaigns played in a world. A game copies them (GameSetting) and
// keeps their changing state in its WorldState. Worlds and campaigns belong to a rule system: their NPCs may have the
// system's statistics (Creature). Content shipped with a system is bilingual; content written by players has one
// language (Language), its texts being plain JSON strings.

/// <summary>Kind of a place, from the largest to the smallest; used to describe the hierarchy to the GM.</summary>
public enum LocationKind
{
    Other,
    Region,
    Settlement,
    District,
    Building,
    Route,
    Site,
}

/// <summary>A place of a world or a campaign.</summary>
public sealed record SettingLocation
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public required LocalizedText Description { get; init; }
    public LocationKind Kind { get; init; }
    /// <summary>Id of the place containing this one (building → district → town → region).</summary>
    public string? Parent { get; init; }
    /// <summary>Places directly reachable from this one (both ways).</summary>
    public IReadOnlyList<SettingLink> Links { get; init; } = [];
    /// <summary>For the GM only: what is hidden here.</summary>
    public LocalizedText? Secret { get; init; }
    /// <summary>The light there: <c>dim</c> (twilight, a dark night outdoors), <c>darkness</c> (cave, crypt…); bright by default.</summary>
    public World.LightLevel Light { get; init; }
    /// <summary>
    /// Id of the land there, among the rule system's terrains (forest, road, marsh…): what may be met on the way to it, and
    /// whether it lies under the sky (lit by the hour of the day). Missing: the land of the place containing it, indoors.
    /// </summary>
    public string? Terrain { get; init; }
    /// <summary>Notable items lying there, visible or hidden.</summary>
    public IReadOnlyList<SettingItem> Items { get; init; } = [];
    /// <summary>
    /// Where the place is drawn on the player's world map, written by the author; missing: drawn by the
    /// <see cref="WorldCartographer"/> from its ways, which writes it when the player's content is imported.
    /// </summary>
    public MapPosition? MapPosition { get; init; }
    /// <summary>
    /// The rule system's own data about the place, which only it reads (LIH99: a labyrinth's species and depth); checked by
    /// <see cref="IGameRules.ValidatePlace"/>, copied into the game (<see cref="World.Location.Rules"/>) and told to the party's
    /// rules (<see cref="IPartyRules.Survey"/>). Null: none.
    /// </summary>
    public JsonElement? Rules { get; init; }
    /// <summary>The ground of the fights there, when they are played on a map; missing: drawn by the rule system from the kind of place.</summary>
    public TacticalMapDefinition? Map { get; init; }
}

/// <summary>
/// A point of the world map, in hundredths of its width and height: <paramref name="X"/> from west (0) to east (100),
/// <paramref name="Y"/> from north (0) to south (100).
/// </summary>
public sealed record MapPosition(double X, double Y)
{
    /// <summary>The largest coordinate.</summary>
    public const double Max = 100;

    /// <summary>Both coordinates within 0 to <see cref="Max"/>.</summary>
    [JsonIgnore]
    public bool IsValid => X is >= 0 and <= Max && Y is >= 0 and <= Max;
}

/// <summary>A notable item lying in a place of a world or in an adventure scene.</summary>
/// <param name="Id">Unique among the content's items (planned checks reveal hidden items by id).</param>
/// <param name="Name">What the character gets when taking it (the exact name the GM uses).</param>
/// <param name="Spot">Where exactly ("in the chest", "behind the altar"); for a hidden item, where searching finds it.</param>
/// <param name="Hidden">
/// The GM only knows that something is hidden at <paramref name="Spot"/>: the engine reveals it when the character searches
/// there, or when a planned check that lists it in <see cref="AdventureCheck.Reveals"/> succeeds (then only that way).
/// </param>
/// <param name="Holder">
/// Id of the NPC who carries or keeps it (an NPC of the scene, or of the world for a world's place): it passes to the character
/// only when that NPC gives, sells or loses it (stolen, taken from them once defeated). Also what an NPC hands over as a
/// reward. A hidden item may have a holder (hidden under their counter): once found, it is still theirs.
/// </param>
public sealed record SettingItem(string Id, LocalizedText Name, LocalizedText? Spot = null, int Quantity = 1, bool Hidden = false, string? Holder = null)
{
    /// <summary>Errors of a list of items (developer-facing, in English); <paramref name="seen"/> collects the ids across lists.</summary>
    /// <param name="holders">Ids of the NPCs who may carry these items.</param>
    public static void Validate(IEnumerable<SettingItem> items, string where, HashSet<string> seen, List<string> errors, IReadOnlyCollection<string> holders)
    {
        foreach (var item in items)
        {
            if (!SettingIds.IsSlug(item.Id))
                errors.Add($"{where}: item id \"{item.Id}\" must be a lowercase slug.");
            else if (!seen.Add(item.Id))
                errors.Add($"{where}: duplicate item id \"{item.Id}\".");
            if (item.Quantity is < 1 or > 1000)
                errors.Add($"{where}: item \"{item.Id}\": quantity {item.Quantity} must be 1 to 1000.");
            if (item.Hidden && item.Spot is null)
                errors.Add($"{where}: hidden item \"{item.Id}\" needs a \"spot\" (where searching finds it).");
            if (item.Holder is { } holder && !holders.Contains(holder))
                errors.Add($"{where}: item \"{item.Id}\" is carried by \"{holder}\", who is not an NPC there.");
        }
    }
}

/// <param name="To">Id of the other place.</param>
/// <param name="Travel">Narrative travel time and means ("half a day on foot", "two days by boat").</param>
/// <param name="Terrain">Id of the land crossed on the way (a terrain of the rule system); missing: the land of the place reached.</param>
public sealed record SettingLink(string To, LocalizedText Travel, string? Terrain = null);

public sealed record SettingFaction
{
    public required string Id { get; init; }
    public required LocalizedText Name { get; init; }
    public required LocalizedText Description { get; init; }
    public LocalizedText? Secret { get; init; }
    /// <summary>What the faction pursues, in steps (option threats: a clock that advances with time and the character's failures).</summary>
    public SettingThreat? Threat { get; init; }
}

/// <summary>A faction's goal in steps: each step reached changes the world (<see cref="global::Rpg.Game.World.Threat"/>).</summary>
public sealed record SettingThreat
{
    public required LocalizedText Name { get; init; }
    /// <summary>The steps in order, the last one the goal reached.</summary>
    public required IReadOnlyList<LocalizedText> Steps { get; init; }
    /// <summary>Days of game time per step, failures of the character aside.</summary>
    public int Days { get; init; } = 7;
    /// <summary>
    /// How many failed rolls of the character are worth a step, whatever its days; 0: failures do not matter. The default suits an adventure or two:
    /// a long campaign counts them by the dozen, and its threat needs far more.
    /// </summary>
    public int Failures { get; init; } = global::Rpg.Game.World.Threat.DefaultFailures;
    /// <summary>What reaching a step changes, for those that change something.</summary>
    public IReadOnlyList<ThreatStepEffects> Effects { get; init; } = [];
    /// <summary>A pursuit rather than a goal: once the last step is reached, it starts over.</summary>
    public bool Repeats { get; init; }
    /// <summary>
    /// Id of a standing that drives the clock: stopped at the standing's first level, it runs at its normal pace at the second,
    /// twice as fast at the third… Null: always the normal pace.
    /// </summary>
    public string? DrivenBy { get; init; }
    /// <summary>What puts an end to it (all of it), reached or not: its clock stops for good (whoever led it is dead). None: nothing does.</summary>
    public IReadOnlyList<WorldCondition> Until { get; init; } = [];

    /// <summary>Errors (developer-facing, in English).</summary>
    public IEnumerable<string> Errors(string where, ResolvedSetting setting)
    {
        if (Steps.Count == 0 || Days is < 1 or > global::Rpg.Game.World.Threat.MaxDays)
            yield return $"{where}: a threat needs steps and 1 to {(global::Rpg.Game.World.Threat.MaxDays)} days per step.";
        if (Failures < 0)
            yield return $"{where}: failures {Failures} cannot be negative.";
        if (DrivenBy is not null && setting.FindStanding(DrivenBy) is null)
            yield return $"{where}: the threat is driven by the unknown standing \"{DrivenBy}\".";
        foreach (var error in Until.SelectMany(c => c.Errors($"{where}, \"until\"", setting)))
            yield return error;
        foreach (var step in Effects)
        {
            if (step.Step < 1 || step.Step > Steps.Count)
                yield return $"{where}: effects of step {step.Step}, but the threat has {Steps.Count} steps.";
            foreach (var error in step.Effects.SelectMany(e => e.Errors($"{where}, step {step.Step}", setting, ofThreat: true)))
                yield return error;
        }
    }
}

/// <summary>A nonplayer character of a world or a campaign.</summary>
public sealed record SettingNpc
{
    public required string Id { get; init; }
    /// <summary>Exact name the GM uses, per language.</summary>
    public required LocalizedText Name { get; init; }
    public required LocalizedText Description { get; init; }
    public NpcAttitude Attitude { get; init; } = NpcAttitude.Indifferent;
    public NpcStatus Status { get; init; } = NpcStatus.Alive;
    /// <summary>Id of the place where the NPC is usually found.</summary>
    public string? Location { get; init; }
    public IReadOnlyList<string> Factions { get; init; } = [];
    /// <summary>For the GM only: what the NPC knows or hides.</summary>
    public LocalizedText? Secret { get; init; }
    /// <summary>Id of a creature of the rule system giving the NPC's statistics (checked by <see cref="IGameRules.ValidateFoe"/>).</summary>
    public string? Creature { get; init; }
    /// <summary>How the NPC relates to other NPCs of the world or the campaign.</summary>
    public IReadOnlyList<SettingRelation> Relations { get; init; } = [];
    /// <summary>
    /// The NPC would join the hero as a companion if asked (an adventurer at an inn, a villager ready to leave): the GM is
    /// told so, and the engine creates their sheet with that class (<c>recruit_companion</c>). Null: not looking for a party.
    /// </summary>
    public SettingRecruit? Recruit { get; init; }
    /// <summary>
    /// The NPC keeps a shop (a merchant, a smith, an innkeeper): what they sell, from the rule system's catalog, and the
    /// services they offer. The GM sells and buys through buy_item and sell_item. Null: not a merchant.
    /// </summary>
    public SettingShop? Shop { get; init; }
}

/// <param name="Class">The class they get, named as the rule system names it in each language (one of <see cref="Rules.IGameRules.RecruitClasses"/>).</param>
/// <param name="Terms">What they ask or why they would come along (a share of the loot, a cause); null: nothing in particular.</param>
/// <param name="Cost">
/// The price of the hire, when they ask one: the rule system's action by which the hero pays it (SRD:
/// <c>{ "type": "take_money", "amount": 10, "currency": "gp" }</c>, checked by <see cref="Rules.IGameRules.ValidateHire"/>).
/// The engine takes it when they join (recruit_companion) and refuses the recruit when the hero cannot pay. Null: no price.
/// </param>
/// <param name="Options">
/// What else is settled of their sheet: the system's own parameters of a recruit, by name (<see cref="IGameRules.RecruitParameters"/>:
/// a species, a bond), whatever the GM writes. Null: the GM chooses.
/// </param>
public sealed record SettingRecruit(LocalizedText Class, LocalizedText? Terms = null, JsonElement? Cost = null, IReadOnlyDictionary<string, LocalizedText>? Options = null)
{
    /// <summary>The <see cref="Options"/> in <paramref name="language"/>, or null.</summary>
    public Dictionary<string, string>? OptionsIn(Language language) => Options?.ToDictionary(o => o.Key, o => o.Value[language]);

    /// <summary>The price as the system's action (<see cref="Cost"/>), or null.</summary>
    public GmAction? Price() => Cost is { ValueKind: JsonValueKind.Object } cost && cost.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
        ? new GmAction(type.GetString()!, cost)
        : null;

    /// <summary>
    /// Errors of a recruit written in content (a world's NPC, an adventure's NPC) at <paramref name="where"/>: its class in
    /// each of <paramref name="languages"/>, its price.
    /// </summary>
    public IEnumerable<string> Errors(IGameRules rules, string where, IEnumerable<Language> languages)
    {
        foreach (var language in languages)
            if (!rules.RecruitClasses(language).Any(c => WorldState.SameName(c, Class[language])))
                yield return $"{where}: unknown recruit class \"{Class[language]}\" ({language}): {string.Join(", ", rules.RecruitClasses(language))}.";
        foreach (var language in languages)
        {
            foreach (var option in (Options ?? new Dictionary<string, LocalizedText>()).Keys.Where(o => !rules.RecruitParameters(language).Any(p => p.Name == o)))
                yield return $"{where}: unknown recruit option \"{option}\" ({string.Join(", ", rules.RecruitParameters(language).Select(p => p.Name))}).";
            if (OptionsIn(language) is { } options && rules.ValidateRecruit(new Recruit(where, Class[language], 1, "", options)) is { } invalid)
                yield return $"{where}: {invalid.English}";
        }
        if (Cost is not null && Price() is null)
            yield return $"{where}: a recruit's \"cost\" must be an object with a \"type\".";
        else if (Price() is { } price && rules.ValidateHire(price) is { } error)
            yield return $"{where}: {error.English}";
    }
}

/// <param name="Npc">Id of the other NPC.</param>
/// <param name="Relation">What links them, from this NPC's side ("her old friend", "suspects him of fencing").</param>
public sealed record SettingRelation(string Npc, LocalizedText Relation);

/// <summary>A merchant's shop written in content (<see cref="SettingNpc.Shop"/>).</summary>
/// <param name="Stock">What they sell: items of the rule system's catalog (<see cref="Rules.ITradeRules.FindItem"/>).</param>
/// <param name="Services">What else they offer that the engine does not sell (a drink, a passage), with its price, for the GM; null: none.</param>
/// <param name="Offers">
/// The services the engine sells for them (buy_service), by the rule system's ids (<see cref="Rules.ITradeRules.FindService"/>;
/// SRD: "inn-stay-modest", "meal-comfortable", "spell:cure-wounds"): the system's price, its effect applied (a night's rest,
/// healing, a condition ended). Null: none.
/// </param>
public sealed record SettingShop(IReadOnlyList<SettingStock> Stock, LocalizedText? Services = null, IReadOnlyList<string>? Offers = null)
{
    /// <summary>Errors of a shop written in content at <paramref name="where"/>: items the system does not know, a system without trade.</summary>
    public IEnumerable<string> Errors(IGameRules rules, string where)
    {
        if (rules.Trade is not { } trade)
        {
            yield return $"{where}: this rule system has no trade: no shop.";
            yield break;
        }
        foreach (var stock in Stock)
        {
            if (trade.FindItem(stock.Item) is not { } item)
                yield return $"{where}: unknown shop item \"{stock.Item}\".";
            else if (item.Price <= 0)
                yield return $"{where}: \"{stock.Item}\" has no price: it cannot be sold.";
            if (stock.Quantity is < 1)
                yield return $"{where}: the quantity of \"{stock.Item}\" must be 1 or more (or left out: plenty).";
        }
        foreach (var offer in Offers ?? [])
            if (trade.FindService(offer) is not { } service)
                yield return $"{where}: unknown service \"{offer}\".";
            else if (service.Id != offer)
                yield return $"{where}: name the service \"{offer}\" by its id \"{service.Id}\".";
    }
}

/// <param name="Item">The item's id (or name) in the rule system's catalog.</param>
/// <param name="Quantity">How many they have; null: as many as wanted.</param>
public sealed record SettingStock(string Item, int? Quantity = null);

/// <summary>Entities shared by worlds and campaigns.</summary>
public abstract record SettingLayer
{
    public required string Id { get; init; }
    /// <summary>Language of content written by a player (texts are plain strings); null for bilingual content shipped with a system.</summary>
    [JsonConverter(typeof(LanguageCodeJsonConverter))]
    public Language? Language { get; init; }
    public required LocalizedText Title { get; init; }
    /// <summary>
    /// Version number chosen by the author ("1", "1.2", "2025-03"…; never changed by the engine): tells which edition of a
    /// world a campaign was written for (<see cref="CampaignDefinition.WorldVersion"/>). Null: unversioned.
    /// </summary>
    public string? Version { get; init; }
    /// <summary>Pitch shown to the player when choosing (no spoilers).</summary>
    public required LocalizedText Summary { get; init; }
    public IReadOnlyList<SettingLocation> Locations { get; init; } = [];
    public IReadOnlyList<SettingFaction> Factions { get; init; } = [];
    public IReadOnlyList<SettingNpc> Npcs { get; init; } = [];
    /// <summary>What may befall the hero, played with the option <see cref="GameOptions.StoryEvents"/>.</summary>
    public IReadOnlyList<SettingEvent> Events { get; init; } = [];
    /// <summary>What the hero may become known for, kept with the option <see cref="GameOptions.Threats"/>.</summary>
    public IReadOnlyList<SettingStanding> Standings { get; init; } = [];
    /// <summary>Canon facts the GM must stay consistent with.</summary>
    public IReadOnlyList<LocalizedText> Facts { get; init; } = [];
    /// <summary>
    /// Ids of the places and NPCs the character knows of when a game starts (the campaign glossary): a world's common
    /// knowledge, what a campaign's hero already knows. The others enter the glossary through play.
    /// </summary>
    public IReadOnlyList<string> Known { get; init; } = [];
    /// <summary>Adult content (player content only): played only in a game with the adult content option on.</summary>
    public bool Adult { get; init; }

    /// <summary>The content can be played in <paramref name="language"/> (bilingual, or written in it).</summary>
    public bool Supports(Language language) => Language is null || Language == language;

    protected void ValidateLayer(string kind, List<string> errors)
    {
        if (!SettingIds.IsSlug(Id))
            errors.Add($"{kind} id \"{Id}\" must be a lowercase slug (letters, digits, hyphens).");
        foreach (var (ids, what) in new[] { (Locations.Select(x => x.Id), "place"), (Factions.Select(x => x.Id), "faction"), (Npcs.Select(x => x.Id), "NPC"), (Events.Select(x => x.Id), "event"), (Standings.Select(x => x.Id), "standing") })
        {
            foreach (var id in ids.Where(i => !SettingIds.IsSlug(i)))
                errors.Add($"{Id}: {what} id \"{id}\" must be a lowercase slug.");
            foreach (var id in ids.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key))
                errors.Add($"{Id}: duplicate {what} id \"{id}\".");
        }
        if (Version is not null && !SettingIds.IsVersion(Version))
            errors.Add($"{Id}: version \"{Version}\" must be 1 to 20 letters, digits, dots, hyphens or underscores (e.g. \"1.2\").");
    }
}

/// <summary>A world: geography, peoples, factions, history, notable NPCs. Campaigns are played in a world.</summary>
public sealed record WorldDefinition : SettingLayer
{
    /// <summary>For the GM: tone, themes, history, how magic and gods work… Sent with every prompt: keep it short.</summary>
    public required LocalizedText Description { get; init; }

    /// <summary>Errors (developer-facing, in English): ids, references, the system's creatures.</summary>
    public IReadOnlyList<string> Validate(IGameRules? rules = null)
    {
        var errors = new List<string>();
        ValidateLayer("World", errors);
        errors.AddRange(new ResolvedSetting(this, null).Validate(rules));
        return errors;
    }
}

/// <summary>
/// A campaign: a world, the campaign's own places, factions and NPCs (an entity with the id of one of the world's
/// replaces it: the reeve was replaced, the town is in ruins) and the adventures played in it, in order.
/// </summary>
public sealed record CampaignDefinition : SettingLayer
{
    /// <summary>Id of the world.</summary>
    public required string World { get; init; }
    /// <summary>
    /// <see cref="SettingLayer.Version"/> of the world the campaign was written for (set by the author): a different
    /// version of the world installed is only a warning (<see cref="WorldVersionWarning"/>).
    /// </summary>
    public string? WorldVersion { get; init; }
    /// <summary>Character level the campaign starts at.</summary>
    public int Level { get; init; } = 1;
    /// <summary>
    /// Number of party members (the hero and their companions) the campaign is balanced for: 1 = a character alone,
    /// 2 = with one companion… Advice shown to the player when choosing it; the engine does not enforce it.
    /// </summary>
    public int PartySize { get; init; } = 1;
    /// <summary>Game options the campaign asks for ("tone=dark", "pace=dialogue"…), set at creation where the player left them off (<see cref="GameOptions.Requesting"/>).</summary>
    public IReadOnlyList<string> Options { get; init; } = [];
    /// <summary>For the GM: how the campaign starts and why the character gets involved.</summary>
    public LocalizedText? Hook { get; init; }
    /// <summary>For the GM only: the truth behind the campaign, revealed through play.</summary>
    public LocalizedText? Background { get; init; }
    /// <summary>Id of the starting place (a place of the campaign or its world).</summary>
    public string? Start { get; init; }
    /// <summary>
    /// Ids of the adventures of the campaign, in the order they are played (none: free play in the world). Only adventures that
    /// follow one another: the independent ones an open world offers are its <see cref="OpenWorldDefinition.Quests"/>.
    /// </summary>
    public IReadOnlyList<string> Adventures { get; init; } = [];
    /// <summary>
    /// Set for an open-world campaign: the adventures are not played in order, the character chooses them in a town between two
    /// slice-of-life scenes (see <see cref="OpenWorldDefinition"/>). Null: the adventures follow one another in order.
    /// </summary>
    public OpenWorldDefinition? OpenWorld { get; init; }

    /// <summary>When its adventures are offered, their deadline, and what their success or failure changes in the world (option <see cref="GameOptions.Threats"/>).</summary>
    public IReadOnlyList<QuestRule> QuestRules { get; init; } = [];

    /// <summary>What the states the rules put the hero in change in the world (option <see cref="GameOptions.Threats"/>).</summary>
    public IReadOnlyList<StateRule> StateRules { get; init; } = [];

    /// <summary>What an open-world campaign leads to: milestones, and one final goal that ends it.</summary>
    public IReadOnlyList<CampaignGoal> Goals { get; init; } = [];

    /// <summary>Where the hero's first companion comes from; null: the events of purpose "companion", in the first adventures.</summary>
    public FirstCompanion? FirstCompanion { get; init; }

    /// <summary>Every condition the campaign reads, whatever it is written on.</summary>
    public IEnumerable<WorldCondition> Conditions() =>
    [
        .. QuestRules.SelectMany(r => r.When),
        .. (OpenWorld?.Generic?.Frames ?? []).Concat(OpenWorld?.Generic?.Briefs ?? []).SelectMany(g => g.When),
        .. Events.SelectMany(e => e.When),
        .. Goals.SelectMany(g => g.When.Concat(g.Setbacks.SelectMany(s => s.When.Concat(s.Require)))),
        .. Factions.SelectMany(f => f.Threat?.Until ?? []),
    ];

    public QuestRule? RuleOf(string adventureId) => QuestRules.FirstOrDefault(r => r.Quest == adventureId);

    /// <summary>Ids of every adventure a game of the campaign may play: its own, then the quests of its open world.</summary>
    public IEnumerable<string> AllAdventures() => Adventures.Concat(OpenWorld?.Quests ?? []);

    /// <summary>Its quests written as briefs: those of the board, then those its events give.</summary>
    public IEnumerable<Quests.CampaignBrief> Briefs() => (OpenWorld?.Generic?.Briefs ?? []).Concat(Events.SelectMany(e => e.GenericQuests)).Select(q => q.Brief).OfType<Quests.CampaignBrief>();

    /// <param name="world">The campaign's world (<see cref="World"/>).</param>
    /// <param name="adventures">Finds an adventure by id (system's and player's), null when unknown.</param>
    public IReadOnlyList<string> Validate(WorldDefinition? world, Func<string, Adventure?> adventures, IGameRules? rules = null)
    {
        var errors = new List<string>();
        ValidateLayer("Campaign", errors);
        if (WorldVersion is not null && !SettingIds.IsVersion(WorldVersion))
            errors.Add($"{Id}: world version \"{WorldVersion}\" must be 1 to 20 letters, digits, dots, hyphens or underscores (e.g. \"1.2\").");
        if (Level is < 1 or > 20)
            errors.Add($"{Id}: level {Level} must be between 1 and 20.");
        errors.AddRange(Options.Select(GameOptions.ContentError).OfType<string>().Select(e => $"{Id}: {e}."));
        if (PartySize is < 1 or > 1 + GameSession.MaxCompanions)
            errors.Add($"{Id}: party size {PartySize} must be between 1 and {1 + GameSession.MaxCompanions}.");
        if (world is null)
        {
            errors.Add($"{Id}: unknown world \"{World}\".");
            return errors;
        }
        if (world.Id != World)
            errors.Add($"{Id}: world \"{world.Id}\" given instead of \"{World}\".");
        if (world.Language is { } worldLanguage && Language != worldLanguage)
            errors.Add($"{Id}: the world \"{World}\" is written in {worldLanguage.Code()} only.");
        var setting = new ResolvedSetting(world, this);
        errors.AddRange(setting.Validate(rules));
        if (Start is not null && setting.FindLocation(Start) is null)
            errors.Add($"{Id}: unknown starting place \"{Start}\".");
        if (OpenWorld is { } open)
            errors.AddRange(open.Errors(this, setting, rules));
        foreach (var twice in QuestRules.GroupBy(c => c.Quest).Where(g => g.Count() > 1))
            errors.Add($"{Id}: rule of the quest \"{twice.Key}\" written twice.");
        errors.AddRange(QuestRules.SelectMany(r => r.Errors(this, setting)));
        foreach (var twice in StateRules.GroupBy(r => r.State).Where(g => g.Count() > 1))
            errors.Add($"{Id}: rule of the state \"{twice.Key}\" written twice.");
        errors.AddRange(StateRules.SelectMany(r => r.Errors(this, setting, rules)));
        if (Goals.Count > 0 && OpenWorld is null)
            errors.Add($"{Id}: only an open-world campaign has \"goals\".");
        if (Goals.Count(g => g.Final) > 1)
            errors.Add($"{Id}: only one goal can be \"final\".");
        foreach (var twice in Goals.GroupBy(g => g.Id).Where(g => g.Count() > 1))
            errors.Add($"{Id}: goal \"{twice.Key}\" written twice.");
        errors.AddRange(Goals.SelectMany(g => g.Errors(this, setting)));
        errors.AddRange(FirstCompanion?.Errors(this, setting, rules) ?? []);
        foreach (var id in Briefs().Select(b => b.Id).Concat(AllAdventures().Distinct()).GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key))
            errors.Add($"{Id}: two quests have the id \"{id}\": a brief needs an id of its own.");
        foreach (var id in AllAdventures().GroupBy(a => a).Where(g => g.Count() > 1).Select(g => g.Key))
            errors.Add($"{Id}: adventure \"{id}\" listed twice.");
        foreach (var id in AllAdventures().Distinct())
        {
            if (adventures(id) is not { } adventure)
                errors.Add($"{Id}: unknown adventure \"{id}\".");
            else
            {
                if (adventure.Language is { } adventureLanguage && Language != adventureLanguage)
                    errors.Add($"{Id}: the adventure \"{id}\" is written in {adventureLanguage.Code()} only.");
                if (adventure.World is { } adventureWorld && adventureWorld != World)
                    errors.Add($"{Id}: the adventure \"{id}\" is written for the world \"{adventureWorld}\".");
                else if (adventure.World is not null)
                    errors.AddRange(adventure.Validate(rules, setting).Select(e => $"{Id}: {e}"));
            }
        }
        return errors;
    }

    /// <summary>
    /// When the campaign was written for another version of <paramref name="world"/> than the one installed (or does not
    /// say which, while the world has one): what may not match. Null when the versions agree or neither is versioned.
    /// </summary>
    public LocalizedText? WorldVersionWarning(WorldDefinition world)
    {
        if (world.Version is not { } current || WorldVersion == current)
            return WorldVersion is { } written && world.Version is null
                ? new($"La campagne a été écrite pour la version {written} du monde « {world.Id} », qui n'a pas de numéro de version.",
                    $"The campaign was written for version {written} of the world \"{world.Id}\", which has no version number.")
                : null;
        return WorldVersion is { } expected
            ? new($"La campagne a été écrite pour la version {expected} du monde « {world.Id} », la version installée est la {current} : des lieux ou PNJ peuvent ne plus correspondre.",
                $"The campaign was written for version {expected} of the world \"{world.Id}\", version {current} is installed: places or NPCs may no longer match.")
            : new($"La campagne n'indique pas pour quelle version du monde « {world.Id} » elle a été écrite (version installée : {current}).",
                $"The campaign does not say which version of the world \"{world.Id}\" it was written for (installed version: {current}).");
    }
}

/// <summary>A world with a campaign's changes applied: what a game starts from.</summary>
public sealed class ResolvedSetting
{
    public ResolvedSetting(WorldDefinition world, CampaignDefinition? campaign)
    {
        World = world;
        Campaign = campaign;
        Locations = Merge(world.Locations, campaign?.Locations, l => l.Id);
        Factions = Merge(world.Factions, campaign?.Factions, f => f.Id);
        Npcs = Merge(world.Npcs, campaign?.Npcs, n => n.Id);
        Events = Merge(world.Events, campaign?.Events, e => e.Id);
        Standings = Merge(world.Standings, campaign?.Standings, s => s.Id);
        Facts = [.. world.Facts, .. campaign?.Facts ?? []];
        Known = [.. world.Known.Concat(campaign?.Known ?? []).Distinct()];
    }

    private ResolvedSetting(ResolvedSetting source, IReadOnlyList<SettingLocation> more) : this(source.World, source.Campaign) => Locations = [.. source.Locations, .. more];

    /// <summary>The same setting with <paramref name="places"/> of the game's own (<see cref="PlayedWorld"/>).</summary>
    internal ResolvedSetting With(IReadOnlyList<SettingLocation> places) => places.Count == 0 ? this : new(this, places);

    public WorldDefinition World { get; }
    public CampaignDefinition? Campaign { get; }
    public IReadOnlyList<SettingLocation> Locations { get; }
    public IReadOnlyList<SettingFaction> Factions { get; }
    public IReadOnlyList<SettingNpc> Npcs { get; }
    public IReadOnlyList<SettingEvent> Events { get; }
    public IReadOnlyList<SettingStanding> Standings { get; }
    public IReadOnlyList<LocalizedText> Facts { get; }
    /// <summary>The world's and the campaign's <see cref="SettingLayer.Known"/>.</summary>
    public IReadOnlyList<string> Known { get; }

    public SettingLocation? FindLocation(string id) => Locations.FirstOrDefault(l => l.Id == id);

    public SettingStanding? FindStanding(string id) => Standings.FirstOrDefault(s => s.Id == id);

    public SettingNpc? FindNpc(string id) => Npcs.FirstOrDefault(n => n.Id == id);

    /// <summary>The campaign's entities replace the world's ones with the same id, in place; the others are added. An id written twice is an error of the layer.</summary>
    private static IReadOnlyList<T> Merge<T>(IReadOnlyList<T> world, IReadOnlyList<T>? campaign, Func<T, string> id)
    {
        if (campaign is null)
            return world;
        campaign = [.. campaign.DistinctBy(id)];
        var overrides = campaign.ToDictionary(id);
        var worldIds = world.Select(id).ToHashSet();
        return [.. world.Select(x => overrides.GetValueOrDefault(id(x), x)), .. campaign.Where(x => !worldIds.Contains(id(x)))];
    }

    /// <summary>References between entities (developer-facing errors, in English).</summary>
    public IReadOnlyList<string> Validate(IGameRules? rules = null)
    {
        var errors = new List<string>();
        var owner = Campaign?.Id ?? World.Id;
        var places = Locations.Select(l => l.Id).ToHashSet();
        var terrains = rules?.Terrains.Select(t => t.Id).ToHashSet();
        foreach (var location in Locations)
        {
            var where = $"{owner}/{location.Id}";
            if (location.MapPosition is { IsValid: false } position)
                errors.Add($"{where}: map position ({position.X}, {position.Y}) must be within 0 to {MapPosition.Max} on both axes.");
            foreach (var terrain in location.Links.Select(k => k.Terrain).Prepend(location.Terrain).OfType<string>().Distinct())
                if (terrains is not null && !terrains.Contains(terrain))
                    errors.Add($"{where}: unknown terrain \"{terrain}\" (known: {(terrains.Count == 0 ? "none" : string.Join(", ", terrains.Order()))}).");
            if (location.Parent is { } parent)
            {
                if (!places.Contains(parent))
                    errors.Add($"{where}: unknown parent place \"{parent}\".");
                else if (HasCycle(location))
                    errors.Add($"{where}: the parent places form a cycle.");
            }
            if (location.Rules is { } data && rules is not null && rules.ValidatePlace(data) is { } placeError)
                errors.Add($"{where}: {placeError.English}");
            if (location.Map is { } map)
                errors.AddRange(map.Problems().Select(p => $"{where}: map: {p}."));
            foreach (var link in location.Links)
            {
                if (link.To == location.Id)
                    errors.Add($"{where}: link toward itself.");
                else if (!places.Contains(link.To))
                    errors.Add($"{where}: link toward unknown place \"{link.To}\".");
            }
        }
        var items = new HashSet<string>(StringComparer.Ordinal);
        var npcs = Npcs.Select(n => n.Id).ToHashSet();
        foreach (var location in Locations)
            SettingItem.Validate(location.Items, $"{owner}/{location.Id}", items, errors, npcs);
        var factions = Factions.Select(f => f.Id).ToHashSet();
        foreach (var faction in Factions)
            errors.AddRange(faction.Threat?.Errors($"{owner}/{faction.Id}", this) ?? []);
        foreach (var standing in Standings)
            errors.AddRange(standing.Errors(owner));
        foreach (var npc in Npcs)
        {
            var where = $"{owner}/{npc.Id}";
            if (npc.Location is { } location && !places.Contains(location))
                errors.Add($"{where}: unknown place \"{location}\".");
            foreach (var faction in npc.Factions.Where(f => !factions.Contains(f)))
                errors.Add($"{where}: unknown faction \"{faction}\".");
            if (npc.Creature is { } creature && rules?.ValidateFoe(new AdventureFoe(creature)) is { } error)
                errors.Add($"{where}: {error.English}");
            if (npc.Recruit is { } recruit && rules is not null)
                errors.AddRange(recruit.Errors(rules, where,
                    new[] { Language.French, Language.English }.Where(l => (Campaign?.Language ?? World.Language) is not { } written || written == l)));
            if (npc.Shop is { } shop && rules is not null)
                errors.AddRange(shop.Errors(rules, where));
            foreach (var relation in npc.Relations)
            {
                if (relation.Npc == npc.Id)
                    errors.Add($"{where}: relation with itself.");
                else if (FindNpc(relation.Npc) is null)
                    errors.Add($"{where}: relation with unknown NPC \"{relation.Npc}\".");
            }
        }
        foreach (var written in Events)
            errors.AddRange(written.Errors(this, rules));
        if (rules is not null)
        {
            var read = (Campaign?.Conditions() ?? []).Concat(World.Events.SelectMany(e => e.When)).Concat(World.Factions.SelectMany(f => f.Threat?.Until ?? []));
            foreach (var state in read.Select(c => c.State).OfType<string>().Distinct().Where(id => rules.HeroStates.All(s => s.Id != id)))
                errors.Add($"{owner}: a condition is about the unknown state \"{state}\" (known: {(rules.HeroStates.Count == 0 ? "none" : string.Join(", ", rules.HeroStates.Select(s => s.Id)))}).");
        }
        foreach (var layer in new SettingLayer?[] { World, Campaign }.OfType<SettingLayer>())
        {
            foreach (var id in layer.Known.Where(id => FindLocation(id) is null && FindNpc(id) is null))
                errors.Add($"{layer.Id}: known \"{id}\" is neither a place nor an NPC.");
            foreach (var id in layer.Known.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key))
                errors.Add($"{layer.Id}: \"{id}\" listed twice in \"known\".");
        }
        foreach (var language in Languages.All)
        {
            foreach (var name in Locations.Select(l => l.Name[language]).GroupBy(TextKeys.Normalize).Where(g => g.Count() > 1).Select(g => g.First()))
                errors.Add($"{owner}: two places named \"{name}\" ({language.Code()}): the GM finds places by name.");
            foreach (var name in Npcs.Select(n => n.Name[language]).GroupBy(TextKeys.Normalize).Where(g => g.Count() > 1).Select(g => g.First()))
                errors.Add($"{owner}: two NPCs named \"{name}\" ({language.Code()}): the GM finds NPCs by name.");
        }
        return errors;
    }

    private bool HasCycle(SettingLocation location)
    {
        var seen = new HashSet<string> { location.Id };
        for (var current = location.Parent; current is not null; current = FindLocation(current)?.Parent)
        {
            if (!seen.Add(current))
                return true;
        }
        return false;
    }
}

/// <summary>
/// Frozen copy of the content a game follows, stored in its save (<see cref="GameSession.Setting"/>): changing or
/// deleting a world, a campaign or an adventure never affects games already started.
/// </summary>
public sealed class GameSetting
{
    public WorldDefinition? World { get; init; }
    public CampaignDefinition? Campaign { get; init; }
    /// <summary>The adventures the game may follow: the campaign's, in order (<see cref="CampaignDefinition.AllAdventures"/>), or the single adventure chosen.</summary>
    public List<Adventure> Adventures { get; init; } = [];

    public Adventure? FindAdventure(string id) => Adventures.FirstOrDefault(a => a.Id == id);

    /// <summary>
    /// The campaign adventure played after <paramref name="currentId"/>: the next one in the campaign's order that is not
    /// <paramref name="completed"/> yet; null without a campaign or after its last adventure.
    /// </summary>
    public Adventure? NextAdventure(string currentId, IEnumerable<string> completed)
    {
        // An open world has no order: the player chooses the next adventure in town.
        if (Campaign is null || Campaign.OpenWorld is not null)
            return null;
        var order = Campaign.Adventures.ToList();
        int index = order.IndexOf(currentId);
        if (index < 0)
            return null;
        var done = completed.ToHashSet(StringComparer.Ordinal);
        return order.Skip(index + 1).Where(id => !done.Contains(id)).Select(FindAdventure).OfType<Adventure>().FirstOrDefault();
    }

    /// <summary>Position (from 1) of an adventure in the campaign and the campaign's number of adventures; null outside a campaign.</summary>
    public (int Number, int Count)? CampaignPosition(string adventureId) =>
        Campaign is { OpenWorld: null } campaign && campaign.Adventures.ToList().IndexOf(adventureId) is >= 0 and var index ? (index + 1, campaign.Adventures.Count) : null;

    public ResolvedSetting? Resolve() => World is null ? null : new ResolvedSetting(World, Campaign);
}

public static class SettingIds
{
    public static bool IsSlug(string id) => Regex.IsMatch(id, "^[a-z0-9]+(-[a-z0-9]+)*$");

    /// <summary>A version number written by an author: "1", "1.2", "2025-03", "2.0-beta"…</summary>
    public static bool IsVersion(string version) => Regex.IsMatch(version, "^[A-Za-z0-9][A-Za-z0-9._-]{0,19}$");
}

/// <summary>Reads and writes a language as its code ("fr", "en").</summary>
public sealed class LanguageCodeJsonConverter : JsonConverter<Language?>
{
    public override bool HandleNull => true;

    public override Language? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;
        var text = reader.GetString();
        return Languages.TryParse(text, out var language) ? language : throw new JsonException($"Unknown language \"{text}\".");
    }

    public override void Write(Utf8JsonWriter writer, Language? value, JsonSerializerOptions options)
    {
        if (value is { } language)
            writer.WriteStringValue(language.Code());
        else
            writer.WriteNullValue();
    }
}
