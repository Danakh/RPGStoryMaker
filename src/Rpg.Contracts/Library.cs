namespace Rpg.Contracts;

/// <summary>A written adventure of a rule system (shipped, or written by a player), to start a game with.</summary>
/// <param name="Summary">Pitch without spoilers.</param>
/// <param name="Level">Character level it is written for.</param>
/// <param name="Language">"fr" or "en" for content written by a player in one language; null when bilingual.</param>
/// <param name="PartySize">Recommended number of party members (hero and companions).</param>
/// <param name="WorldId">
/// The world it is played in: written for it, or the world of the open-world campaign it belongs to; null: any world, or none.
/// </param>
/// <param name="InStoryCampaign">
/// Part of a campaign whose adventures follow one another: played through it, not offered alone in the new game form (those of an
/// open-world campaign are independent of each other, and are).
/// </param>
public sealed record AdventureSummaryDto(string Id, string Title, string Summary, int Level, int SceneCount, string? Language = null, int PartySize = 1,
    string? WorldId = null, bool InStoryCampaign = false);

/// <summary>A world of a rule system (shipped, or written by a player), to play a campaign or freely in.</summary>
/// <param name="Language">"fr" or "en" for content written by a player in one language; null when bilingual.</param>
/// <param name="Version">Version number set by the author; null when unversioned.</param>
public sealed record WorldSummaryDto(string Id, string Title, string Summary, string? Language, int Locations, int Npcs, string? Version = null);

/// <summary>A campaign: a world and adventures played in order.</summary>
/// <param name="Adventures">Titles of its adventures, in order.</param>
/// <param name="Version">Version number set by the author; null when unversioned.</param>
/// <param name="WorldVersion">Version of the world the campaign was written for.</param>
/// <param name="PartySize">Recommended number of party members (hero and companions).</param>
public sealed record CampaignSummaryDto(string Id, string Title, string Summary, string WorldId, string World, int Level, string? Language, IReadOnlyList<string> Adventures,
    string? Version = null, string? WorldVersion = null, int PartySize = 1)
{
    /// <summary>Ids of its adventures, in the order of their titles.</summary>
    public IReadOnlyList<string> AdventureIds { get; init; } = [];

    /// <summary>Ids of the independent adventures its open world offers as quests: played in it, not part of it.</summary>
    public IReadOnlyList<string> QuestIds { get; init; } = [];

    /// <summary>The character lives in a town and chooses among quests, instead of adventures played in order.</summary>
    public bool OpenWorld { get; init; }
}

// Detailed views of worlds, campaigns and adventures (library pages). They describe the content, not where it is
// stored (shipped with the system, player files, a database later). Secrets (for the GM) are only filled when asked
// for (?spoilers=true); otherwise they are null and adventures send no scenes.

/// <summary>Another piece of content referred to: id and title (null when unknown).</summary>
public sealed record ContentRefDto(string Id, string? Title);

/// <param name="Kind">Localized label ("Région", "Bâtiment"…).</param>
/// <param name="Parent">Containing place.</param>
/// <param name="Items">Notable items lying there (spoilers only).</param>
/// <param name="Terrain">The land there, in the rule system's words ("forêt"); null when the content names none.</param>
public sealed record LocationViewDto(string Id, string Name, string Description, string Kind, ContentRefDto? Parent, IReadOnlyList<LinkViewDto> Links, string? Secret,
    IReadOnlyList<ItemViewDto> Items, string? Terrain = null, DrawnMapDto? Map = null);

/// <summary>A notable item written in the content (a place's or a scene's).</summary>
/// <param name="Spot">Where exactly; for a hidden item, where searching finds it.</param>
/// <param name="Hidden">Found only by searching the spot (or by a planned check: <c>RevealedBy</c>).</param>
/// <param name="Holder">The NPC carrying it, who gives, sells or loses it.</param>
/// <param name="RevealedBy">Actions of the planned checks that find it.</param>
public sealed record ItemViewDto(string Id, string Name, int Quantity, string? Spot, bool Hidden, ContentRefDto? Holder, IReadOnlyList<string> RevealedBy);

/// <param name="Travel">Narrative travel time and means.</param>
/// <param name="Terrain">The land the way crosses, in the rule system's words; null: that of the place reached.</param>
public sealed record LinkViewDto(ContentRefDto To, string Travel, string? Terrain = null);

public sealed record FactionViewDto(string Id, string Name, string Description, string? Secret);

/// <param name="Attitude">Localized attitude toward the character.</param>
/// <param name="Status">Localized status (alive, dead, missing).</param>
/// <param name="Creature">The system's statistics, described by the system (e.g. "Bandit (CR 1/8, 25 XP)").</param>
public sealed record NpcViewDto(string Id, string Name, string Description, string Attitude, string Status, bool Alive, ContentRefDto? Location,
    IReadOnlyList<ContentRefDto> Factions, string? Creature, IReadOnlyList<RelationViewDto> Relations, string? Secret, PortraitRefDto? Portrait = null);

public sealed record RelationViewDto(ContentRefDto Npc, string Relation);

/// <param name="Own">The player's own content (can be edited or deleted); false for the rule system's.</param>
/// <param name="Description">For the GM: tone, themes, history.</param>
/// <param name="Campaigns">Campaigns played in this world.</param>
/// <param name="Adventures">Adventures written for this world.</param>
/// <param name="Version">Version number set by the author; null when unversioned.</param>
public sealed record WorldDetailDto(string Id, string Title, string Summary, string? Language, bool Own, string Description,
    IReadOnlyList<LocationViewDto> Locations, IReadOnlyList<FactionViewDto> Factions, IReadOnlyList<NpcViewDto> Npcs, IReadOnlyList<string> Facts,
    IReadOnlyList<ContentRefDto> Campaigns, IReadOnlyList<ContentRefDto> Adventures, string? Version = null)
{
    /// <summary>The map of the whole world, as drawn by its author and the engine.</summary>
    public WorldMapDto? Map { get; init; }
}

/// <param name="Locations">The campaign's own places, factions and NPCs (same id as one of the world's = replaces it: see <c>Replaces</c>).</param>
/// <param name="Replaces">Ids of the world's entities the campaign replaces.</param>
/// <param name="Adventures">In the order they are played.</param>
/// <param name="Version">Version number set by the author; null when unversioned.</param>
/// <param name="WorldVersion">Version of the world the campaign was written for.</param>
/// <param name="WorldVersionWarning">The installed world has another version than <c>WorldVersion</c> (or one of them is missing).</param>
/// <param name="OwnWorld">Its world is the player's (it can be exported with it).</param>
/// <param name="PartySize">Recommended number of party members (hero and companions).</param>
public sealed record CampaignDetailDto(string Id, string Title, string Summary, string? Language, bool Own, ContentRefDto World, int Level,
    string? Hook, string? Background, ContentRefDto? Start, IReadOnlyList<LocationViewDto> Locations, IReadOnlyList<FactionViewDto> Factions,
    IReadOnlyList<NpcViewDto> Npcs, IReadOnlyList<string> Facts, IReadOnlyList<string> Replaces, IReadOnlyList<ContentRefDto> Adventures,
    string? Version = null, string? WorldVersion = null, string? WorldVersionWarning = null, bool OwnWorld = false, int PartySize = 1)
{
    /// <summary>The map of its world with the campaign's own places; null when the world is not installed or the campaign adds no place.</summary>
    public WorldMapDto? Map { get; init; }

    /// <summary>The independent adventures its open world offers as quests.</summary>
    public IReadOnlyList<ContentRefDto> Quests { get; init; } = [];
}

/// <param name="Hook">How the adventure starts (spoilers).</param>
/// <param name="Scenes">Empty without spoilers (see <c>SceneCount</c>).</param>
/// <param name="Campaigns">Campaigns playing this adventure.</param>
/// <param name="OwnWorld">Its world is the player's (it can be exported with it).</param>
/// <param name="PartySize">Recommended number of party members (hero and companions).</param>
public sealed record AdventureDetailDto(string Id, string Title, string Summary, string? Language, bool Own, ContentRefDto? World, int Level,
    int SceneCount, string? Hook, string? Background, QuestViewDto? Quest, IReadOnlyList<AdventureNpcViewDto> Npcs, IReadOnlyList<SceneViewDto> Scenes,
    IReadOnlyList<ContentRefDto> Campaigns, bool OwnWorld = false, int PartySize = 1, IReadOnlyList<TaskViewDto>? Tasks = null);

/// <summary>Something the adventure asks for in any order, or one way among those of the same choice.</summary>
public sealed record TaskViewDto(string Id, string Title, string? Choice);

public sealed record QuestViewDto(string Title, string Goal);

/// <param name="FromWorld">An NPC of the adventure's world, referred to by the scenes.</param>
public sealed record AdventureNpcViewDto(string Id, string Name, string Description, string Attitude, string? Secret, bool FromWorld, PortraitRefDto? Portrait = null);

/// <param name="PlaceId">Id of the world's place where it happens; null when the scene describes its own place.</param>
/// <param name="Npcs">NPCs met there (adventure's or world's).</param>
public sealed record SceneViewDto(string Id, string Title, string Goal, string Notes, string? PlaceId, string? PlaceName, string? PlaceDescription,
    IReadOnlyList<ContentRefDto> Npcs, IReadOnlyList<CheckViewDto> Checks, IReadOnlyList<string> Clues, IReadOnlyList<EncounterViewDto> Encounters,
    string? Rewards, IReadOnlyList<ExitViewDto> Exits, IReadOnlyList<ItemViewDto> Items, IReadOnlyList<RewardViewDto>? PlannedRewards = null, string? Task = null);

/// <summary>A planned reward of a scene: its objective, what it grants, the item it needs put down there, the fight it avoids.</summary>
public sealed record RewardViewDto(string Label, string Grants, string? Item, string? Avoids, bool Achieves = false);

/// <param name="Check">The roll in the system's terms ("Intimidation, DC 12").</param>
/// <param name="Planned">The engine requests the roll itself (planned roll).</param>
/// <param name="OnFailure">What the engine applies when the roll fails (<c>AdventureCheck.OnFailure</c>), in words.</param>
public sealed record CheckViewDto(string Action, string Check, string? Success, string? Failure, bool Planned, string? Distance, IReadOnlyList<string>? OnFailure = null);

/// <param name="Foes">One line per group ("2 × Wolf (CR 1/4, 50 XP)").</param>
public sealed record EncounterViewDto(string Name, string Description, IReadOnlyList<string> Foes, DrawnMapDto? Map = null);

/// <summary>A map drawn in the content (see Rpg.Game.Settings.TacticalMapDefinition), squares written "c3:e5, g2".</summary>
public sealed record DrawnMapDto(IReadOnlyList<string> Rows, string Party, string? Foes, IReadOnlyList<DrawnMapFeatureDto> Features, string? Lights = null);

public sealed record DrawnMapFeatureDto(string Name, string Squares);

/// <param name="When">When the story moves on to the scene.</param>
public sealed record ExitViewDto(ContentRefDto Scene, string When);
