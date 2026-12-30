using Rpg.Contracts;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.Settings;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Hosting;

/// <summary>
/// Detailed views of worlds, campaigns and adventures for the library pages. Built from the content definitions only,
/// whatever stores them (<see cref="SettingLibrary"/> reads the system's content and the player's files today): another
/// storage only has to provide the same definitions. Secrets for the GM (and the scenes of adventures) are left out
/// unless <c>spoilers</c> is set.
/// </summary>
internal static class ContentViews
{
    public static WorldDetailDto World(SettingLibrary library, IGameRules rules, NpcPortraits portraits, string id, Language l, bool spoilers)
    {
        var world = library.FindWorld(id);
        var setting = new ResolvedSetting(world, null);
        return new WorldDetailDto(world.Id, world.Title[l], world.Summary[l], world.Language?.Code(), IsOwn(library, ContentKind.World, world.Id),
            world.Description[l],
            [.. world.Locations.Select(x => Location(x, setting, rules, l, spoilers))],
            [.. world.Factions.Select(x => Faction(x, l, spoilers))],
            [.. world.Npcs.Select(x => Npc(x, setting, rules, l, spoilers, portraits.Where(ContentKind.World, world.Id, x.Id)))],
            [.. world.Facts.Select(f => f[l])],
            [.. library.Campaigns.Where(c => c.World == world.Id).Select(c => new ContentRefDto(c.Id, c.Title[l]))],
            [.. library.Adventures.Where(a => a.World == world.Id).Select(a => new ContentRefDto(a.Id, a.Title[l]))],
            world.Version)
        {
            Map = PlayerViews.Map(world.Locations, rules, l),
        };
    }

    public static CampaignDetailDto Campaign(SettingLibrary library, IGameRules rules, NpcPortraits portraits, string id, Language l, bool spoilers)
    {
        var campaign = library.FindCampaign(id);
        var world = library.Worlds.FirstOrDefault(w => w.Id == campaign.World);
        var setting = world is null ? null : new ResolvedSetting(world, campaign);
        var worldIds = world is null
            ? []
            : world.Locations.Select(x => x.Id).Concat(world.Factions.Select(x => x.Id)).Concat(world.Npcs.Select(x => x.Id)).ToHashSet();
        var own = campaign.Locations.Select(x => x.Id).Concat(campaign.Factions.Select(x => x.Id)).Concat(campaign.Npcs.Select(x => x.Id));
        return new CampaignDetailDto(campaign.Id, campaign.Title[l], campaign.Summary[l], campaign.Language?.Code(), IsOwn(library, ContentKind.Campaign, campaign.Id),
            new ContentRefDto(campaign.World, world?.Title[l]), campaign.Level,
            campaign.Hook?[l], spoilers ? campaign.Background?[l] : null,
            campaign.Start is { } start ? new ContentRefDto(start, setting?.FindLocation(start)?.Name[l]) : null,
            [.. campaign.Locations.Select(x => Location(x, setting, rules, l, spoilers))],
            [.. campaign.Factions.Select(x => Faction(x, l, spoilers))],
            [.. campaign.Npcs.Select(x => Npc(x, setting, rules, l, spoilers, portraits.Where(ContentKind.Campaign, campaign.Id, x.Id)))],
            [.. campaign.Facts.Select(f => f[l])],
            [.. own.Where(worldIds.Contains)],
            [.. campaign.Adventures.Select(a => new ContentRefDto(a, library.Adventures.FirstOrDefault(x => x.Id == a)?.Title[l]))],
            campaign.Version, campaign.WorldVersion, world is null ? null : campaign.WorldVersionWarning(world)?[l],
            IsOwn(library, ContentKind.World, campaign.World), campaign.PartySize)
        {
            Map = setting is null || campaign.Locations.Count == 0 ? null : PlayerViews.Map(setting.Locations, rules, l),
            Quests = [.. (campaign.OpenWorld?.Quests ?? []).Select(a => new ContentRefDto(a, library.Adventures.FirstOrDefault(x => x.Id == a)?.Title[l]))],
        };
    }

    public static AdventureDetailDto Adventure(SettingLibrary library, IGameRules rules, NpcPortraits portraits, string id, Language l, bool spoilers)
    {
        var written = library.FindAdventure(id);
        var world = written.World is { } worldId ? library.Worlds.FirstOrDefault(w => w.Id == worldId) : null;
        var setting = world is null ? null : new ResolvedSetting(world, null);
        // Bound to its world: scenes get the world's places, and the world's NPCs they refer to are listed.
        var adventure = written.Bind(setting);
        return new AdventureDetailDto(adventure.Id, adventure.Title[l], adventure.Summary[l], adventure.Language?.Code(), IsOwn(library, ContentKind.Adventure, adventure.Id),
            adventure.World is { } w ? new ContentRefDto(w, world?.Title[l]) : null, adventure.Level, adventure.Scenes.Count,
            spoilers ? adventure.Hook[l] : null, spoilers ? adventure.Background[l] : null,
            adventure.Quest is { } quest ? new QuestViewDto(quest.Title[l], quest.Goal[l]) : null,
            spoilers ? [.. adventure.Npcs.Select(n => new AdventureNpcViewDto(n.Id, n.Name[l], n.Description[l], WorldActions.Label(n.Attitude)[l], n.Secret?[l], n.FromWorld,
                n.FromWorld ? portraits.Where(ContentKind.World, adventure.World!, n.Id) : portraits.Where(ContentKind.Adventure, adventure.Id, n.Id)))] : [],
            spoilers ? [.. adventure.Scenes.Select(s => Scene(adventure, s, rules, l))] : [],
            [.. library.Campaigns.Where(c => c.AllAdventures().Contains(adventure.Id)).Select(c => new ContentRefDto(c.Id, c.Title[l]))],
            adventure.World is { } own && IsOwn(library, ContentKind.World, own), adventure.PartySize,
            [.. adventure.Tasks.Select(t => new TaskViewDto(t.Id, t.Title[l], t.Choice))]);
    }

    private static bool IsOwn(SettingLibrary library, ContentKind kind, string id) => library.IsPlayerContent(kind, id);

    private static LocationViewDto Location(SettingLocation location, ResolvedSetting? setting, IGameRules rules, Language l, bool spoilers) =>
        new(location.Id, location.Name[l], location.Description[l], KindLabel(location.Kind)[l],
            location.Parent is { } parent ? PlaceRef(parent, setting, l) : null,
            [.. location.Links.Select(link => new LinkViewDto(PlaceRef(link.To, setting, l), link.Travel[l], TerrainName(link.Terrain, rules, l)))],
            spoilers ? location.Secret?[l] : null,
            spoilers ? [.. location.Items.Select(i => Item(i, [], id => setting?.FindNpc(id)?.Name[l], l))] : [],
            TerrainName(location.Terrain, rules, l), spoilers ? DrawnMap(location.Map, l) : null);

    private static DrawnMapDto? DrawnMap(TacticalMapDefinition? map, Language l) => map is null ? null
        : new(map.Rows, map.Party, map.Foes, [.. map.Features.Select(f => new DrawnMapFeatureDto(f.Name[l], f.Squares))],
            map.Lights.Count == 0 ? null : string.Join(", ", map.Lights.Select(x => x.Squares)));

    /// <summary>A terrain id in the rule system's words (the id itself when the system does not know it).</summary>
    private static string? TerrainName(string? terrain, IGameRules rules, Language l) =>
        terrain is null ? null : rules.Terrains.FirstOrDefault(t => t.Id == terrain)?.Name[l] ?? terrain;

    private static ItemViewDto Item(SettingItem item, IEnumerable<AdventureCheck> checks, Func<string, string?> npcName, Language l) =>
        new(item.Id, item.Name[l], item.Quantity, item.Spot?[l], item.Hidden,
            item.Holder is { } holder ? new ContentRefDto(holder, npcName(holder)) : null,
            [.. checks.Where(c => c.Reveals?.Contains(item.Id) == true).Select(c => c.Action[l])]);

    private static FactionViewDto Faction(SettingFaction faction, Language l, bool spoilers) =>
        new(faction.Id, faction.Name[l], faction.Description[l], spoilers ? faction.Secret?[l] : null);

    private static NpcViewDto Npc(SettingNpc npc, ResolvedSetting? setting, IGameRules rules, Language l, bool spoilers, PortraitRefDto? portrait) =>
        new(npc.Id, npc.Name[l], npc.Description[l], WorldActions.Label(npc.Attitude)[l], WorldActions.Label(npc.Status)[l], npc.Status == NpcStatus.Alive,
            npc.Location is { } location ? PlaceRef(location, setting, l) : null,
            [.. npc.Factions.Select(f => new ContentRefDto(f, setting?.Factions.FirstOrDefault(x => x.Id == f)?.Name[l]))],
            npc.Creature is { } creature ? rules.DescribeCreature(creature)[l] : null,
            [.. npc.Relations.Select(r => new RelationViewDto(new ContentRefDto(r.Npc, setting?.FindNpc(r.Npc)?.Name[l]), r.Relation[l]))],
            spoilers ? npc.Secret?[l] : null, portrait);

    private static ContentRefDto PlaceRef(string id, ResolvedSetting? setting, Language l) => new(id, setting?.FindLocation(id)?.Name[l]);

    /// <summary>A planned check's consequences on failure, in the rule system's words (its action type when it has none).</summary>
    private static IReadOnlyList<string>? Consequences(AdventureCheck check, IGameRules rules, Language l) =>
        check.OnFailure is not { Count: > 0 } actions ? null
        : [.. actions.Select(a => a.TryGetProperty("type", out var type) && type.ValueKind == System.Text.Json.JsonValueKind.String
            ? rules.DescribeAction(new GmAction(type.GetString()!, a))?[l] ?? type.GetString()!
            : a.GetRawText())];

    private static SceneViewDto Scene(Adventure adventure, AdventureScene scene, IGameRules rules, Language l) =>
        new(scene.Id, scene.Title[l], scene.Goal[l], scene.Notes[l], scene.Place, scene.Location?.Name[l], scene.Location?.Description[l],
            [.. scene.Npcs.Select(n => new ContentRefDto(n, adventure.FindNpc(n)?.Name[l]))],
            [.. scene.Checks.Select(c => new CheckViewDto(c.Action[l], c.Check[l], c.Success?[l], c.Failure?[l], c.Roll is not null, c.Distance, Consequences(c, rules, l)))],
            [.. scene.Clues.Select(c => c[l])],
            [.. scene.Encounters.Select(e => new EncounterViewDto(e.Label[l], e.Description[l], [.. e.Foes.Select(f => Foe(adventure, f, rules, l))], DrawnMap(e.Map, l)))],
            scene.Rewards?[l],
            [.. scene.Exits.Select(e => new ExitViewDto(new ContentRefDto(e.Scene, adventure.FindScene(e.Scene)?.Title[l]), e.When[l] + Needs(adventure, e, l)))],
            [.. scene.Items.Select(i => Item(i, scene.Checks, id => adventure.FindNpc(id)?.Name[l], l))],
            [.. scene.PlannedRewards.Select(r => new RewardViewDto(r.Label[l], AdventureActions.DescribeGrants(r),
                r.Item is { } item ? adventure.FindItem(item)?.Name[l] ?? item : null, r.Avoids, r.Achieves))],
            AdventureTasks.TaskOf(adventure, scene)?.Title[l]);

    /// <summary>" (once done: A, B)": what must be done before an exit opens.</summary>
    private static string Needs(Adventure adventure, AdventureExit exit, Language l)
    {
        if (exit.Needs is null)
            return "";
        var (tasks, count) = AdventureTasks.Missing(adventure, exit.Needs, new HashSet<string>());
        var titles = string.Join(", ", tasks.Select(t => t.Title[l]));
        return count >= tasks.Count ? l.Pick($" (une fois fait : {titles})", $" (once done: {titles})")
            : l.Pick($" (une fois {count} fait parmi : {titles})", $" (once {count} done among: {titles})");
    }

    private static string Foe(Adventure adventure, AdventureFoe foe, IGameRules rules, Language l)
    {
        var text = $"{foe.Count} × {rules.DescribeCreature(foe.Creature)[l]}";
        if (foe.Npc is { } npc)
            text += $" — {adventure.FindNpc(npc)?.Name[l] ?? npc}";
        if (foe.Distance is { } distance)
            text += l.Pick($", distance : {distance}", $", distance: {distance}");
        return text;
    }

    internal static LocalizedText KindLabel(LocationKind kind) => kind switch
    {
        LocationKind.Region => new("Région", "Region"),
        LocationKind.Settlement => new("Localité", "Settlement"),
        LocationKind.District => new("Quartier", "District"),
        LocationKind.Building => new("Bâtiment", "Building"),
        LocationKind.Route => new("Route", "Route"),
        LocationKind.Site => new("Site", "Site"),
        _ => new("Lieu", "Place"),
    };
}
