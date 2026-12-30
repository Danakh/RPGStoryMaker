using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Adventures;

/// <summary>
/// A written adventure the GM follows: a hook, a secret background, an optional quest, NPCs and a graph of scenes
/// (goal, notes for the GM, place, clues, possible encounters, exits toward other scenes). Every text exists in both languages.
/// Adventures are content of a rule system (<see cref="IGameRules.Adventures"/>): their encounters name the system's creatures.
/// The first scene is where the game starts; a scene without exits ends the adventure.
/// An adventure written for a world (<see cref="World"/>) may refer to its places and NPCs by id instead of redefining
/// them (<see cref="AdventureScene.Place"/>, <see cref="AdventureScene.Npcs"/>, <see cref="AdventureFoe.Npc"/>); the game
/// resolves them in its world (<see cref="Bind"/>).
/// </summary>
public sealed record Adventure
{
    public required string Id { get; init; }
    /// <summary>Language of an adventure written by a player (texts are plain strings); null for bilingual content shipped with a system.</summary>
    [JsonConverter(typeof(LanguageCodeJsonConverter))]
    public Language? Language { get; init; }
    public required LocalizedText Title { get; init; }
    /// <summary>
    /// Id of the world the adventure is written for: its places and NPCs may be referred to by id. Played alone, the
    /// adventure is played in that world; a campaign playing it must be in that world.
    /// </summary>
    public string? World { get; init; }
    /// <summary>Pitch shown to the player when choosing an adventure (no spoilers).</summary>
    public required LocalizedText Summary { get; init; }
    /// <summary>Character level the adventure is written for.</summary>
    public int Level { get; init; } = 1;
    /// <summary>
    /// Number of party members (the hero and their companions) the adventure is balanced for: 1 = a character alone,
    /// 2 = with one companion… Advice shown to the player when choosing it; the engine does not enforce it.
    /// </summary>
    public int PartySize { get; init; } = 1;
    /// <summary>For the GM: how the adventure starts and why the character gets involved.</summary>
    public required LocalizedText Hook { get; init; }
    /// <summary>For the GM only: the truth behind the adventure, revealed through play.</summary>
    public required LocalizedText Background { get; init; }
    /// <summary>Main quest, added to the world when the game is created.</summary>
    public AdventureQuest? Quest { get; init; }
    /// <summary>What it asks for in any order, or one way among several (<see cref="AdventureTasks"/>); empty: its scenes follow one another.</summary>
    public IReadOnlyList<AdventureTask> Tasks { get; init; } = [];
    public IReadOnlyList<AdventureNpc> Npcs { get; init; } = [];
    /// <summary>
    /// What the character knows of when the adventure starts (the campaign glossary): ids of the adventure's NPCs, of
    /// scenes whose place they know, or of its world's places and NPCs. The rest enters the glossary through play.
    /// </summary>
    public IReadOnlyList<string> Known { get; init; } = [];
    /// <summary>Game options the adventure asks for ("tone=dark", "pace=dialogue"…), set at creation where the player left them off (<see cref="GameOptions.Requesting"/>).</summary>
    public IReadOnlyList<string> Options { get; init; } = [];
    /// <summary>The reward is not up for haggling (<see cref="Engine.QuestFamily"/>): the texts say so.</summary>
    public bool FixedReward { get; init; }
    /// <summary>Adult content (player content only): played only in a game with the adult content option on.</summary>
    public bool Adult { get; init; }
    public required IReadOnlyList<AdventureScene> Scenes { get; init; }

    public AdventureScene? FindScene(string id) => Scenes.FirstOrDefault(s => s.Id == id);

    public AdventureNpc? FindNpc(string id) => Npcs.FirstOrDefault(n => n.Id == id);

    /// <summary>
    /// The adventure as a game plays it in <paramref name="setting"/>: scenes set in a place of the world get that place
    /// (<see cref="AdventureScene.Location"/>) and its map for the fights without their own, and the world's NPCs the scenes or foes refer to are added to
    /// <see cref="Npcs"/> (marked <see cref="AdventureNpc.FromWorld"/>). Unchanged without a setting or references.
    /// </summary>
    public Adventure Bind(ResolvedSetting? setting)
    {
        if (setting is null || (Scenes.All(s => s.Place is null) && Scenes.All(s => s.Npcs.All(n => FindNpc(n) is not null)
            && s.Encounters.SelectMany(e => e.Foes).All(f => f.Npc is null || FindNpc(f.Npc) is not null))))
            return this;
        var referenced = Scenes.SelectMany(s => s.Npcs.Concat(s.Encounters.SelectMany(e => e.Foes).Select(f => f.Npc).OfType<string>()))
            .Where(id => FindNpc(id) is null)
            .Distinct()
            .Select(setting.FindNpc)
            .OfType<SettingNpc>()
            .Select(n => new AdventureNpc { Id = n.Id, Name = n.Name, Description = n.Description, Attitude = n.Attitude, Secret = n.Secret, FromWorld = true })
            .ToList();
        var scenes = Scenes.Select(s => s.Place is { } place && setting.FindLocation(place) is { } location
            ? s with
            {
                Location = new AdventureLocation(location.Name, location.Description),
                Encounters = location.Map is null ? s.Encounters : [.. s.Encounters.Select(e => e.Map is null ? e with { Map = location.Map } : e)],
            }
            : s).ToList();
        return this with { Npcs = [.. Npcs, .. referenced], Scenes = scenes };
    }

    /// <summary>The adventure can be played in <paramref name="language"/> (bilingual, or written in it).</summary>
    public bool Supports(Language language) => Language is null || Language == language;

    /// <summary>JSON conventions of content files (adventures, worlds, campaigns): camelCase, enums camelCase, comments and trailing commas allowed; bilingual texts.</summary>
    public static JsonSerializerOptions JsonOptions { get; } = ContentJsonOptions(monolingual: false);

    /// <summary>Same as <see cref="JsonOptions"/> for content written by players in one language: texts may be plain strings.</summary>
    public static JsonSerializerOptions PlayerJsonOptions { get; } = ContentJsonOptions(monolingual: true);

    private static JsonSerializerOptions ContentJsonOptions(bool monolingual)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            RespectRequiredConstructorParameters = true,
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
        };
        if (monolingual)
            options.Converters.Add(new LocalizedTextJsonConverter(monolingual: true));
        return options;
    }

    public static Adventure Parse(string json) =>
        JsonSerializer.Deserialize<Adventure>(json, JsonOptions) ?? throw new InvalidDataException("Empty adventure.");

    public static Adventure Parse(Stream json) =>
        JsonSerializer.Deserialize<Adventure>(json, JsonOptions) ?? throw new InvalidDataException("Empty adventure.");

    /// <summary>Structural errors (developer-facing, in English); the rule system checks the encounters' creatures.</summary>
    /// <param name="worlds">
    /// Finds a world by id (system's and player's), to check the references of an adventure written for a world
    /// (<see cref="World"/>); null: they are not checked, and an adventure with a world is reported.
    /// </param>
    public IReadOnlyList<string> Validate(IGameRules? rules = null, Func<string, WorldDefinition?>? worlds = null) =>
        Validate(rules, World is { } id && worlds?.Invoke(id) is { } found ? new ResolvedSetting(found, null) : null, worlds is not null);

    /// <summary>Same, the references being resolved in <paramref name="setting"/> (e.g. a campaign playing the adventure).</summary>
    public IReadOnlyList<string> Validate(IGameRules? rules, ResolvedSetting setting) => Validate(rules, setting, true);

    private IReadOnlyList<string> Validate(IGameRules? rules, ResolvedSetting? setting, bool worldsGiven)
    {
        var errors = new List<string>();
        // The system's actions, for the planned rolls, consequences and rewards: listed once (they carry every name of the catalog).
        var actions = new Lazy<IReadOnlyList<GmActionDefinition>>(() => rules?.Actions(Rpg.Localization.Language.English) ?? []);
        errors.AddRange(Options.Select(GameOptions.ContentError).OfType<string>().Select(e => $"{Id}: {e}."));
        if (World is not null)
        {
            if (setting is null)
                errors.Add(worldsGiven ? $"{Id}: unknown world \"{World}\"." : $"{Id}: the world \"{World}\" was not given to check the references.");
            else
            {
                if (setting.World.Id != World)
                    errors.Add($"{Id}: written for the world \"{World}\", not \"{setting.World.Id}\".");
                if (setting.World.Language is { } worldLanguage && Language != worldLanguage)
                    errors.Add($"{Id}: the world \"{World}\" is written in {worldLanguage.Code()} only.");
                foreach (var npc in Npcs)
                {
                    if (setting.FindNpc(npc.Id) is not null)
                        errors.Add($"{Id}: the NPC \"{npc.Id}\" is the world's: refer to it by id in the scenes instead of redefining it.");
                    else
                    {
                        foreach (var language in Languages.All.Where(Supports))
                        {
                            if (setting.Npcs.FirstOrDefault(n => WorldState.SameName(n.Name[language], npc.Name[language])) is { } same)
                                errors.Add($"{Id}: the NPC \"{npc.Id}\" has the name of the world's NPC \"{same.Id}\" ({language.Code()}): refer to \"{same.Id}\" instead.");
                        }
                    }
                }
            }
        }
        if (!Regex.IsMatch(Id, "^[a-z0-9]+(-[a-z0-9]+)*$"))
            errors.Add($"Adventure id \"{Id}\" must be a lowercase slug (letters, digits, hyphens).");
        if (Level is < 1 or > 20)
            errors.Add($"{Id}: level {Level} must be between 1 and 20.");
        if (PartySize is < 1 or > 1 + GameSession.MaxCompanions)
            errors.Add($"{Id}: party size {PartySize} must be between 1 and {1 + GameSession.MaxCompanions}.");
        if (Scenes.Count == 0)
        {
            errors.Add($"{Id}: no scene.");
            return errors;
        }

        Duplicates(Scenes.Select(s => s.Id), "scene", errors);
        Duplicates(Npcs.Select(n => n.Id), "NPC", errors);
        foreach (var npc in Npcs.Where(n => n.Creature is not null))
            if (rules?.ValidateFoe(new AdventureFoe(npc.Creature!)) is { } creatureError)
                errors.Add($"{Id}: NPC \"{npc.Id}\": {creatureError.English}");
        if (rules is not null)
            foreach (var npc in Npcs.Where(n => n.Recruit is not null))
                errors.AddRange(npc.Recruit!.Errors(rules, $"{Id}: NPC \"{npc.Id}\"", Languages.All.Where(Supports)));
        if (rules is not null)
            foreach (var npc in Npcs.Where(n => n.Shop is not null))
                errors.AddRange(npc.Shop!.Errors(rules, $"{Id}: NPC \"{npc.Id}\""));
        var items = new HashSet<string>(StringComparer.Ordinal);
        foreach (var scene in Scenes)
        {
            var where = $"{Id}/{scene.Id}";
            foreach (var npc in scene.Npcs.Where(n => !KnowsNpc(n, setting)))
                errors.Add($"{where}: unknown NPC \"{npc}\"" + (World is null ? " (a world's NPCs can be referred to only when the adventure names its \"world\")." : "."));
            foreach (var npc in scene.Follows.Where(n => FindNpc(n) is null))
                errors.Add($"{where}: \"follows\" names \"{npc}\", who is not an NPC of the adventure.");
            if (scene.Place is { } place)
            {
                if (scene.Location is not null)
                    errors.Add($"{where}: a scene has either a \"place\" of the world or a \"location\" of its own, not both.");
                if (World is null)
                    errors.Add($"{where}: the place \"{place}\" refers to a world, but the adventure names no \"world\".");
                else if (setting is not null && setting.FindLocation(place) is null)
                    errors.Add($"{where}: unknown place \"{place}\" in the world \"{World}\".");
            }
            foreach (var exit in scene.Exits)
            {
                if (exit.Scene == scene.Id)
                    errors.Add($"{where}: exit toward itself.");
                else if (FindScene(exit.Scene) is null)
                    errors.Add($"{where}: exit toward unknown scene \"{exit.Scene}\".");
            }
            foreach (var encounter in scene.Encounters.Where(e => e.Map is not null))
                errors.AddRange(encounter.Map!.Problems().Select(p => $"{where}: map of \"{encounter.Label.English}\": {p}."));
            foreach (var foe in scene.Encounters.SelectMany(e => e.Foes))
            {
                if (foe.Count is < 1 or > 10)
                    errors.Add($"{where}: {foe.Count} × {foe.Creature} (count must be 1 to 10).");
                if (foe.Npc is { } npc)
                {
                    if (!KnowsNpc(npc, setting))
                        errors.Add($"{where}: the foe {foe.Creature} is the unknown NPC \"{npc}\".");
                    if (foe.Count != 1)
                        errors.Add($"{where}: the foe NPC \"{npc}\" must have a count of 1.");
                    if (FindNpc(npc) is null && setting?.FindNpc(npc)?.Creature is { } creature && creature != foe.Creature)
                        errors.Add($"{where}: the foe NPC \"{npc}\" is a {creature} in the world, not a {foe.Creature}.");
                }
                if (rules?.ValidateFoe(foe) is { } error)
                    errors.Add($"{where}: {error.English}");
            }
            foreach (var check in scene.Checks.Where(c => c.Roll is not null))
            {
                if (check.Roll!.Value.ValueKind != JsonValueKind.Object || !check.Roll.Value.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
                {
                    errors.Add($"{where}: the roll of \"{check.Action.English}\" must be an object with a \"type\".");
                    continue;
                }
                if (rules is null)
                    continue;
                var definition = actions.Value.FirstOrDefault(a => a.Type == type.GetString());
                if (definition is null)
                    errors.Add($"{where}: unknown roll action \"{type.GetString()}\" for \"{check.Action.English}\".");
                else
                {
                    var missing = definition.Parameters.Where(p => !p.Optional).Select(p => p.Name).Where(p => p != "reason" && !check.Roll.Value.TryGetProperty(p, out _)).ToList();
                    foreach (var parameter in missing)
                        errors.Add($"{where}: the roll of \"{check.Action.English}\" lacks \"{parameter}\".");
                    if (missing.Count == 0 && rules.ValidateRoll(new GmAction(type.GetString()!, check.Roll.Value)) is { } error)
                        errors.Add($"{where}: the roll of \"{check.Action.English}\": {error.English}");
                }
            }
            foreach (var check in scene.Checks.Where(c => c.OnFailure is { Count: > 0 }))
            {
                if (check.Roll is null)
                    errors.Add($"{where}: \"{check.Action.English}\" has consequences on failure but no roll.");
                foreach (var consequence in check.OnFailure!)
                {
                    if (consequence.ValueKind != JsonValueKind.Object || !consequence.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
                    {
                        errors.Add($"{where}: a consequence of \"{check.Action.English}\" must be an object with a \"type\".");
                        continue;
                    }
                    if (rules is null)
                        continue;
                    var definition = actions.Value.FirstOrDefault(a => a.Type == type.GetString());
                    if (definition is null)
                    {
                        errors.Add($"{where}: unknown consequence action \"{type.GetString()}\" for \"{check.Action.English}\".");
                        continue;
                    }
                    var missing = definition.Parameters.Where(p => !p.Optional).Select(p => p.Name).Where(p => p != "reason" && !consequence.TryGetProperty(p, out _)).ToList();
                    foreach (var parameter in missing)
                        errors.Add($"{where}: a consequence of \"{check.Action.English}\" lacks \"{parameter}\".");
                    if (missing.Count == 0 && rules.ValidateConsequence(new GmAction(type.GetString()!, consequence)) is { } error)
                        errors.Add($"{where}: a consequence of \"{check.Action.English}\": {error.English}");
                }
            }
            foreach (var check in scene.Checks.Where(c => c.Distance is not null))
            {
                if (scene.Encounters.Count == 0)
                    errors.Add($"{where}: \"{check.Action.English}\" sets a fight distance but the scene has no fight.");
                foreach (var foe in scene.Encounters.SelectMany(e => e.Foes))
                    if (rules?.ValidateFoe(foe with { Distance = check.Distance }) is { } error)
                        errors.Add($"{where}: \"{check.Action.English}\": {error.English}");
            }
            foreach (var check in scene.Checks.Where(c => c.Surprise is not null))
            {
                if (scene.Encounters.Count == 0)
                    errors.Add($"{where}: \"{check.Action.English}\" sets a surprise but the scene has no fight.");
                if (check.Roll is null)
                    errors.Add($"{where}: \"{check.Action.English}\" sets a surprise but has no roll.");
            }
            foreach (var encounter in scene.Encounters)
            {
                if (encounter.Foes.Count == 0)
                    errors.Add($"{where}: an encounter has no foe.");
                else if (rules is not null && encounter.Foes.All(f => rules.ValidateFoe(f) is null) && rules.ValidateEncounter(encounter.Foes) is { } error)
                    errors.Add($"{where}: \"{encounter.Label.English}\": {error.English}");
            }
            SettingItem.Validate(scene.Items, where, items, errors,
                [.. scene.Npcs, .. scene.Encounters.SelectMany(e => e.Foes).Select(f => f.Npc).OfType<string>()]);
            ValidateRewards(scene, where, rules, actions, setting, errors);
            foreach (var check in scene.Checks.Where(c => c.Reveals is { Count: > 0 }))
            {
                if (check.Roll is null)
                    errors.Add($"{where}: \"{check.Action.English}\" reveals items but has no roll.");
                foreach (var id in check.Reveals!.Where(id => !scene.Items.Any(i => i.Id == id && i.Hidden)))
                    errors.Add($"{where}: \"{check.Action.English}\" reveals \"{id}\", which is not a hidden item of the scene.");
            }
        }

        errors.AddRange(AdventureTasks.Errors(this));
        foreach (var id in Known.Where(id => !KnowsAtStart(id, setting)))
            errors.Add($"{Id}: known \"{id}\" is neither an NPC of the adventure, a scene with a place, nor a place or NPC of its world.");
        Duplicates(Known, "known", errors);
        if (!Scenes.Any(s => s.IsFinal))
            errors.Add($"{Id}: no final scene (a scene without exits).");
        else if (Scenes.All(s => !s.IsFinal || s.Fails))
            errors.Add($"{Id}: every final scene \"fails\": the adventure cannot be completed.");
        foreach (var scene in Scenes.Where(s => s.Fails && !s.IsFinal))
            errors.Add($"{Id}/{scene.Id}: only a final scene (without exits) may be one that \"fails\".");
        var reachable = new HashSet<string> { Scenes[0].Id };
        var queue = new Queue<AdventureScene>([Scenes[0]]);
        while (queue.TryDequeue(out var scene))
        {
            foreach (var next in scene.Exits.Select(e => FindScene(e.Scene)).OfType<AdventureScene>())
            {
                if (reachable.Add(next.Id))
                    queue.Enqueue(next);
            }
        }
        foreach (var scene in Scenes.Where(s => !reachable.Contains(s.Id)))
            errors.Add($"{Id}/{scene.Id}: unreachable from the first scene.");
        return errors;
    }

    /// <summary>Errors of a scene's planned rewards: labels, grants (checked by the rules), item and fight references.</summary>
    private void ValidateRewards(AdventureScene scene, string where, IGameRules? rules, Lazy<IReadOnlyList<GmActionDefinition>> actions, ResolvedSetting? setting, List<string> errors)
    {
        foreach (var language in Languages.All.Where(Supports))
            foreach (var label in scene.PlannedRewards.Select(r => r.Label[language]).GroupBy(TextKeys.Normalize).Where(g => g.Count() > 1))
                errors.Add($"{where}: two planned rewards are named \"{label.First()}\".");
        foreach (var reward in scene.PlannedRewards)
        {
            var name = reward.Label.English.Length > 0 ? reward.Label.English : reward.Label.French;
            if (reward.Grants.Count == 0 && !reward.Achieves)
                errors.Add($"{where}: the planned reward \"{name}\" grants nothing.");
            foreach (var grant in reward.Grants)
            {
                if (grant.ValueKind != JsonValueKind.Object || !grant.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
                {
                    errors.Add($"{where}: a grant of \"{name}\" must be an object with a \"type\".");
                    continue;
                }
                if (rules is null)
                    continue;
                var definition = actions.Value.FirstOrDefault(a => a.Type == type.GetString());
                if (definition is null || WorldActions.Types.Contains(type.GetString()!))
                    errors.Add($"{where}: \"{name}\" grants \"{type.GetString()}\", which is not an action of the rule system.");
                else
                {
                    var missing = definition.Parameters.Where(p => !p.Optional).Select(p => p.Name).Where(p => p != "reason" && !grant.TryGetProperty(p, out _)).ToList();
                    foreach (var parameter in missing)
                        errors.Add($"{where}: a grant of \"{name}\" lacks \"{parameter}\".");
                    if (missing.Count == 0 && rules.ValidateReward(new GmAction(type.GetString()!, grant)) is { } error)
                        errors.Add($"{where}: a grant of \"{name}\": {error.English}");
                }
            }
            if (reward.Item is { } item && FindItem(item) is null && setting?.Locations.SelectMany(l => l.Items).Any(i => i.Id == item) != true)
                errors.Add($"{where}: the planned reward \"{name}\" needs the unknown item \"{item}\".");
            if (reward.Choice is { } choice && scene.PlannedRewards.Count(r => r.Choice == choice) < 2)
                errors.Add($"{where}: the planned reward \"{name}\" is the only one of the choice \"{choice}\".");
            if (reward.Avoids is { } avoided && !scene.Encounters.Any(e => SameLabel(e.Label, avoided)))
                errors.Add($"{where}: the planned reward \"{name}\" avoids \"{avoided}\", which is not a planned fight of the scene.");
        }
    }

    /// <summary>A text equal to one of the languages of <paramref name="label"/> (case, accents and punctuation ignored).</summary>
    public static bool SameLabel(LocalizedText label, string text) =>
        WorldState.SameName(label.French, text) || WorldState.SameName(label.English, text);

    /// <summary>An item of the adventure's scenes, by id.</summary>
    public SettingItem? FindItem(string id) => Scenes.SelectMany(s => s.Items).FirstOrDefault(i => i.Id == id);

    /// <summary>An id <see cref="Known"/> may hold (the world's are not checked without the world).</summary>
    private bool KnowsAtStart(string id, ResolvedSetting? setting) =>
        FindNpc(id) is not null || FindScene(id) is { } scene && (scene.Location is not null || scene.Place is not null)
        || (World is not null && (setting is null || setting.FindNpc(id) is not null || setting.FindLocation(id) is not null));

    /// <summary>An NPC of the adventure, or of its world (assumed when the world was not given).</summary>
    private bool KnowsNpc(string id, ResolvedSetting? setting) =>
        FindNpc(id) is not null || (World is not null && (setting is null || setting.FindNpc(id) is not null));

    private void Duplicates(IEnumerable<string> ids, string kind, List<string> errors)
    {
        foreach (var id in ids.GroupBy(i => i).Where(g => g.Count() > 1).Select(g => g.Key))
            errors.Add($"{Id}: duplicate {kind} id \"{id}\".");
    }
}

public sealed record AdventureQuest(LocalizedText Title, LocalizedText Goal);

public sealed record AdventureNpc
{
    public required string Id { get; init; }
    /// <summary>Exact name the GM must use (create_npc), per language.</summary>
    public required LocalizedText Name { get; init; }
    public required LocalizedText Description { get; init; }
    public NpcAttitude Attitude { get; init; } = NpcAttitude.Indifferent;
    /// <summary>What the NPC knows or hides, for the GM.</summary>
    public LocalizedText? Secret { get; init; }
    /// <summary>
    /// Id of a creature of the rule system giving the NPC's statistics (a guard who may follow the character and fight at
    /// their side, a foe met before the fight): given to the world's NPC when the GM introduces it. Null: none.
    /// </summary>
    public string? Creature { get; init; }
    /// <summary>
    /// The NPC would join the hero as a companion if asked, as a world NPC's <see cref="SettingNpc.Recruit"/> (class, terms,
    /// price): the GM is told so in the scenes where they are, and recruit_companion gives them the content's class. Null: not
    /// looking for a party.
    /// </summary>
    public SettingRecruit? Recruit { get; init; }
    /// <summary>
    /// The NPC keeps a shop (a village's innkeeper, a temple's priest), as a world NPC's <see cref="SettingNpc.Shop"/>: given to
    /// the world's NPC when it enters the world, so that the engine's trade actions sell for them. Null: not a merchant.
    /// </summary>
    public SettingShop? Shop { get; init; }
    /// <summary>An NPC of the world added by <see cref="Adventure.Bind"/> (never written in adventure files).</summary>
    [JsonIgnore]
    public bool FromWorld { get; init; }
}

public sealed record AdventureLocation(LocalizedText Name, LocalizedText Description);

public sealed record AdventureScene
{
    public required string Id { get; init; }
    public required LocalizedText Title { get; init; }
    /// <summary>What the character has to achieve or find out in this scene.</summary>
    public required LocalizedText Goal { get; init; }
    /// <summary>Id of the task (<see cref="Adventure.Tasks"/>) this scene belongs to: no way leads into it any more once that task is settled. Null: none.</summary>
    public string? Task { get; init; }
    /// <summary>For the GM: situation, what happens, how NPCs behave, ways to succeed.</summary>
    public required LocalizedText Notes { get; init; }
    public AdventureLocation? Location { get; init; }
    /// <summary>Id of a place of the adventure's world (<see cref="Adventure.World"/>) where the scene happens, instead of <see cref="Location"/>.</summary>
    public string? Place { get; init; }
    /// <summary>
    /// The light where the scene happens (<c>dim</c>, <c>darkness</c>…), when it differs from its place's: it becomes the
    /// light of the place the character reaches in the scene. Null: the place's light.
    /// </summary>
    public World.LightLevel? Light { get; init; }
    /// <summary>Ids of the NPCs met in this scene: the adventure's, or its world's.</summary>
    public IReadOnlyList<string> Npcs { get; init; } = [];
    /// <summary>
    /// Ids of the adventure's NPCs who go along with the character from this scene on (the carter of an escort, someone freed and
    /// brought home): the engine makes them follow, without counting on the GM, until they leave or the adventure ends.
    /// </summary>
    public IReadOnlyList<string> Follows { get; init; } = [];
    /// <summary>Checks planned for actions the character may attempt here.</summary>
    public IReadOnlyList<AdventureCheck> Checks { get; init; } = [];
    /// <summary>Clues and secrets the character can discover here.</summary>
    public IReadOnlyList<LocalizedText> Clues { get; init; } = [];
    public IReadOnlyList<AdventureEncounter> Encounters { get; init; } = [];
    /// <summary>
    /// Notable items lying where the scene happens, visible or hidden: they are put in the scene's place (its world place, else
    /// the place the character reaches or is at in the scene) and taken from there.
    /// </summary>
    public IReadOnlyList<SettingItem> Items { get; init; } = [];
    /// <summary>
    /// Rewards of the scene's objectives (XP, money…), known to the engine: the GM names one in the "rewards" field of its
    /// answer once its objective is reached, the engine applies its actions, once.
    /// </summary>
    public IReadOnlyList<AdventureReward> PlannedRewards { get; init; } = [];
    /// <summary>
    /// Other rewards for the GM, in words: what NPCs hand over (their carried items), promises, quest updates, companions
    /// who follow. XP and money planned for an objective go in <see cref="PlannedRewards"/>.
    /// </summary>
    public LocalizedText? Rewards { get; init; }
    public IReadOnlyList<AdventureExit> Exits { get; init; } = [];
    /// <summary>A final scene that is the adventure's failure (the caravan is lost, the prisoner dead): the adventure ends failed there.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Fails { get; init; }

    /// <summary>A scene without exits concludes the adventure.</summary>
    [JsonIgnore]
    public bool IsFinal => Exits.Count == 0;
}

/// <summary>A check the GM requests when the character attempts <paramref name="Action"/>.</summary>
/// <param name="Check">The roll in the rule system's terms, e.g. "Intimidation, DC 12".</param>
/// <param name="Roll">
/// The system's GM action requesting it (e.g. <c>{ "type": "request_check", "test": "Intimidation", "dc": 12, "mode": "normal" }</c>;
/// a missing "reason" parameter is filled with <paramref name="Action"/>). When set, the GM only names the check
/// (the "check" field of its answer) and the engine requests the roll itself.
/// </param>
/// <param name="Distance">
/// Where the attempt leaves the character relative to the scene's foes, in the rule system's terms (e.g. "melee" for a
/// pickpocketing): the scene's next planned fight starts at this distance. Holds until a fight starts, the scene changes
/// or another planned check is rolled.
/// </param>
/// <param name="Surprise">
/// Who the check can catch off guard in the scene's next planned fight: <see cref="Surprised.Foes"/> when it succeeds (sneaking
/// up on them), <see cref="Surprised.Character"/> when it fails (missing an ambush). Holds until a fight starts, the scene
/// changes or another planned check is rolled; the rule system applies it (SRD: Disadvantage on Initiative).
/// </param>
/// <param name="Reveals">Ids of hidden items of the scene (<see cref="AdventureScene.Items"/>) the check finds when it succeeds.</param>
/// <param name="OnFailure">
/// The rule system's actions the engine applies when the roll fails (SRD: a hazard — the fall down a shaft, the current
/// throwing the character against the stones), checked by <see cref="Rules.IGameRules.ValidateConsequence"/>; their own dice
/// are rolled at once (the player already confirmed the roll). A missing "reason" is filled with <paramref name="Action"/>.
/// </param>
public sealed record AdventureCheck(LocalizedText Action, LocalizedText Check, LocalizedText? Success = null, LocalizedText? Failure = null,
    JsonElement? Roll = null, string? Distance = null, Surprised? Surprise = null, IReadOnlyList<string>? Reveals = null,
    IReadOnlyList<JsonElement>? OnFailure = null)
{
    /// <summary>Who is surprised after this check's roll, by its result; null when nobody is.</summary>
    public Surprised? SurpriseAfter(bool success) => Surprise switch
    {
        Surprised.Foes when success => Surprised.Foes,
        Surprised.Character when !success => Surprised.Character,
        _ => null,
    };
}

/// <summary>Who is caught unawares by the start of a fight.</summary>
public enum Surprised
{
    /// <summary>The foes (the character sneaked up on them).</summary>
    Foes,
    /// <summary>The character (ambushed).</summary>
    Character,
}

/// <summary>A fight that may break out, if the situation turns violent.</summary>
/// <param name="Name">Short neutral name ("Fight against the wolf"), the value the GM gives in the "fight" field; defaults to the description.</param>
public sealed record AdventureEncounter(LocalizedText Description, IReadOnlyList<AdventureFoe> Foes, LocalizedText? Name = null)
{
    [JsonIgnore]
    public LocalizedText Label => Name ?? Description;

    /// <summary>The ground of this fight, when it is played on a map; missing: that of the place (<see cref="SettingLocation.Map"/>), else drawn by the rule system.</summary>
    public TacticalMapDefinition? Map { get; init; }
}

/// <param name="Creature">Id of a creature of the rule system.</param>
/// <param name="Distance">Starting distance in the rule system's terms (null: the system's default).</param>
/// <param name="Npc">
/// Id of the NPC this foe is (the adventure's or its world's; <paramref name="Count"/> 1): the fight names it after the
/// NPC, and the engine records the NPC's death when the fight kills it.
/// </param>
public sealed record AdventureFoe(string Creature, int Count = 1, string? Distance = null, string? Npc = null);

/// <summary>
/// A reward planned for an objective of a scene: the GM names it (<paramref name="Label"/>, a value of the "rewards" field of its
/// answer) once the objective is reached, the engine applies <paramref name="Grants"/>; given once, and lost when the character
/// leaves the scene without it.
/// </summary>
/// <param name="Label">The objective, short ("Chalice put back on the altar"): the value the GM gives.</param>
/// <param name="Grants">The rule system's actions applied (e.g. <c>{ "type": "award_xp", "amount": 75 }</c>; a missing "reason"
/// is filled with <paramref name="Label"/>), checked by <see cref="IGameRules.ValidateReward"/>.</param>
/// <param name="Item">Id of an item of the adventure that must lie where the character is (put down there, e.g. a chalice put
/// back on its altar) for the reward to be given.</param>
/// <param name="Avoids">Name of a planned fight of the scene (<see cref="AdventureEncounter.Label"/>, in either language): the reward
/// of getting past it without fighting, lost once that fight starts (a won fight already grants its XP).</param>
/// <param name="Choice">Name shared by the scene's rewards that are the ways of one decision of the player (tell the truth or keep
/// quiet): the engine grants only one of them, and the final scene does not conclude before the player was asked.</param>
/// <param name="Achieves">Its objective is the task of the scene (<see cref="AdventureScene.Task"/>): given, the task is done. It may grant nothing else.</param>
public sealed record AdventureReward(LocalizedText Label, IReadOnlyList<JsonElement> Grants, string? Item = null, string? Avoids = null, string? Choice = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Achieves = false)
{
    /// <summary>What was promised, when an advance was taken off <see cref="Grants"/> or the reward was negotiated (<see cref="QuestAdvance"/>); null: neither.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<JsonElement>? Promised { get; init; }

    /// <summary>What the content wrote, when haggling raised <see cref="Promised"/>; null: it did not.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<JsonElement>? Written { get; init; }
}

/// <param name="When">For the GM: when the story moves on to <paramref name="Scene"/>.</param>
/// <param name="Needs">What must be done before this way opens; null: nothing.</param>
public sealed record AdventureExit(string Scene, LocalizedText When, ExitNeeds? Needs = null);

/// <summary>Where a game stands in its adventure (persisted in <see cref="GameSession.Adventure"/>).</summary>
public sealed class AdventureProgress
{
    public required string AdventureId { get; init; }
    /// <summary>Current scene.</summary>
    public required string SceneId { get; set; }
    /// <summary>Scenes reached so far, in order (the current one included).</summary>
    public List<string> Visited { get; init; } = [];
    /// <summary>Planned checks and fights already used ("check:&lt;scene&gt;:&lt;index&gt;", "fight:&lt;scene&gt;:&lt;index&gt;"): each happens once.</summary>
    public List<string> Used { get; init; } = [];
    /// <summary>Planned rewards given (<see cref="RewardKey"/>), unlike those forgone: a free action repeating one is spotted.</summary>
    public List<string> Rewarded { get; init; } = [];
    /// <summary>Scene the GM moved to in an answer that also requested rolls: entered once their result is narrated.</summary>
    public string? PendingScene { get; set; }
    /// <summary>
    /// Starting distance of the next planned fight, after a planned check (<see cref="AdventureCheck.Distance"/>); cleared
    /// when a fight starts, by a scene change and by the next planned check.
    /// </summary>
    public string? FightDistance { get; set; }
    /// <summary>
    /// Who the next planned fight catches off guard, after a planned check (<see cref="AdventureCheck.Surprise"/>); cleared when
    /// a fight starts, by a scene change and by the next planned check.
    /// </summary>
    public Surprised? FightSurprise { get; set; }
    /// <summary>
    /// Id of the scene whose own light (<see cref="AdventureScene.Light"/>) was given to the place the character reached
    /// there; until then the scene's light holds wherever the character is.
    /// </summary>
    public string? LitScene { get; set; }
    /// <summary>Scenes whose items (<see cref="AdventureScene.Items"/>) were put in their place: once per scene.</summary>
    public List<string> Furnished { get; init; } = [];
    /// <summary>The adventure is over, well or badly (<see cref="Failure"/>).</summary>
    public bool Completed { get; set; }
    /// <summary>The choice its final scene leaves to the player (<see cref="AdventureReward.Choice"/>) was put to them: the adventure may conclude without an answer.</summary>
    public bool ChoicePut { get; set; }
    /// <summary>Why it was failed, once over; null: it was not.</summary>
    public AdventureFailure? Failure { get; set; }
    /// <summary>Game time past which it is failed, unless its final scene is reached; null: none.</summary>
    public long? Deadline { get; set; }

    /// <summary>Ids of the NPCs who already went along with the character when it began: they do not leave with its people.</summary>
    public List<string> Accompanied { get; init; } = [];

    /// <summary>Progress at the start of an adventure: its first scene.</summary>
    public static AdventureProgress Start(Adventure adventure, IEnumerable<string>? accompanied = null) => new()
    {
        AdventureId = adventure.Id,
        SceneId = adventure.Scenes[0].Id,
        Visited = [adventure.Scenes[0].Id],
        Accompanied = [.. accompanied ?? []],
    };

    public static string CheckKey(string sceneId, int index) => $"check:{sceneId}:{index}";

    public static string FightKey(string sceneId, int index) => $"fight:{sceneId}:{index}";

    /// <summary>Key of a planned reward in <see cref="Used"/>: given, or forgone when the character left the scene without it.</summary>
    public static string RewardKey(string sceneId, int index) => $"reward:{sceneId}:{index}";
}

/// <summary>Why an adventure was failed.</summary>
public enum AdventureFailure
{
    /// <summary>The story ended badly: a final scene that <see cref="AdventureScene.Fails"/>, or the GM closed its quest as failed.</summary>
    Story,
    /// <summary>Its deadline went by.</summary>
    Expired,
    /// <summary>The player gave it up on the way.</summary>
    Abandoned,
    /// <summary>The player refused it before it began.</summary>
    Refused,
}
