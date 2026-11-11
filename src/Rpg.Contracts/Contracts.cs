namespace Rpg.Contracts;

// DTOs shared by Rpg.Server and Rpg.Web. They must stay free of any game logic.

public sealed record ErrorResponse(string Error);

/// <param name="Mode">"normal", "advantage" or "disadvantage".</param>
/// <param name="Seed">Optional, for reproducible rolls.</param>
public sealed record DiceRollRequest(string Expression, string Mode = "normal", ulong? Seed = null);

public sealed record DieDto(int Sides, int Value, bool Kept);

public sealed record DiceTermDto(string Term, int Sign, IReadOnlyList<DieDto> Dice, int Value);

public sealed record DiceRollResponse(
    string Expression,
    string Mode,
    int Total,
    int? NaturalD20,
    string Description,
    IReadOnlyList<DiceTermDto> Terms);

public sealed record ReferenceDocumentDto(string Language, string Title, string Path);

/// <summary>A rule system, with texts already in the requested language.</summary>
public sealed record RuleSystemDto(
    string Id,
    string Name,
    string Description,
    string Attribution,
    bool IsDefault,
    IReadOnlyList<ReferenceDocumentDto> Documents);

// ───────────── Games ─────────────

/// <param name="Summary">One line, e.g. "Dwarf, level 1 Fighter".</param>
/// <param name="Pregenerated">Shipped with the rule system (after the player's own characters), cannot be changed nor deleted.</param>
public sealed record CharacterSummaryDto(string Id, string Name, string Summary, bool Pregenerated = false);

/// <param name="Adventure">Title of the written adventure the game follows, if any.</param>
/// <param name="Campaign">Title of the campaign the game follows, if any.</param>
public sealed record GameSummaryDto(string Id, string Title, string Language, int Turn, int Scene, string? Location, DateTimeOffset LastPlayed, string? Adventure = null,
    string? Campaign = null);

/// <summary>A written adventure of a rule system (shipped, or written by a player), to start a game with.</summary>
/// <param name="Summary">Pitch without spoilers.</param>
/// <param name="Level">Character level it is written for.</param>
/// <param name="Language">"fr" or "en" for content written by a player in one language; null when bilingual.</param>
public sealed record AdventureSummaryDto(string Id, string Title, string Summary, int Level, int SceneCount, string? Language = null);

/// <summary>A world of a rule system (shipped, or written by a player), to play a campaign or freely in.</summary>
/// <param name="Language">"fr" or "en" for content written by a player in one language; null when bilingual.</param>
/// <param name="Version">Version number set by the author; null when unversioned.</param>
public sealed record WorldSummaryDto(string Id, string Title, string Summary, string? Language, int Locations, int Npcs, string? Version = null);

/// <summary>A campaign: a world and adventures played in order.</summary>
/// <param name="Adventures">Titles of its adventures, in order.</param>
/// <param name="Version">Version number set by the author; null when unversioned.</param>
/// <param name="WorldVersion">Version of the world the campaign was written for.</param>
public sealed record CampaignSummaryDto(string Id, string Title, string Summary, string WorldId, string World, int Level, string? Language, IReadOnlyList<string> Adventures,
    string? Version = null, string? WorldVersion = null);

// Detailed views of worlds, campaigns and adventures (library pages). They describe the content, not where it is
// stored (shipped with the system, player files, a database later). Secrets (for the GM) are only filled when asked
// for (?spoilers=true); otherwise they are null and adventures send no scenes.

/// <summary>Another piece of content referred to: id and title (null when unknown).</summary>
public sealed record ContentRefDto(string Id, string? Title);

/// <param name="Kind">Localized label ("Région", "Bâtiment"…).</param>
/// <param name="Parent">Containing place.</param>
/// <param name="Items">Notable items lying there (spoilers only).</param>
public sealed record LocationViewDto(string Id, string Name, string Description, string Kind, ContentRefDto? Parent, IReadOnlyList<LinkViewDto> Links, string? Secret,
    IReadOnlyList<ItemViewDto> Items);

/// <summary>A notable item written in the content (a place's or a scene's).</summary>
/// <param name="Spot">Where exactly; for a hidden item, where searching finds it.</param>
/// <param name="Hidden">Found only by searching the spot (or by a planned check: <c>RevealedBy</c>).</param>
/// <param name="Holder">The NPC carrying it, who gives, sells or loses it.</param>
/// <param name="RevealedBy">Actions of the planned checks that find it.</param>
public sealed record ItemViewDto(string Id, string Name, int Quantity, string? Spot, bool Hidden, ContentRefDto? Holder, IReadOnlyList<string> RevealedBy);

/// <param name="Travel">Narrative travel time and means.</param>
public sealed record LinkViewDto(ContentRefDto To, string Travel);

public sealed record FactionViewDto(string Id, string Name, string Description, string? Secret);

/// <param name="Attitude">Localized attitude toward the character.</param>
/// <param name="Status">Localized status (alive, dead, missing).</param>
/// <param name="Creature">The system's statistics, described by the system (e.g. "Bandit (CR 1/8, 25 XP)").</param>
public sealed record NpcViewDto(string Id, string Name, string Description, string Attitude, string Status, bool Alive, ContentRefDto? Location,
    IReadOnlyList<ContentRefDto> Factions, string? Creature, IReadOnlyList<RelationViewDto> Relations, string? Secret);

public sealed record RelationViewDto(ContentRefDto Npc, string Relation);

/// <param name="Own">The player's own content (can be edited or deleted); false for the rule system's.</param>
/// <param name="Description">For the GM: tone, themes, history.</param>
/// <param name="Campaigns">Campaigns played in this world.</param>
/// <param name="Adventures">Adventures written for this world.</param>
/// <param name="Version">Version number set by the author; null when unversioned.</param>
public sealed record WorldDetailDto(string Id, string Title, string Summary, string? Language, bool Own, string Description,
    IReadOnlyList<LocationViewDto> Locations, IReadOnlyList<FactionViewDto> Factions, IReadOnlyList<NpcViewDto> Npcs, IReadOnlyList<string> Facts,
    IReadOnlyList<ContentRefDto> Campaigns, IReadOnlyList<ContentRefDto> Adventures, string? Version = null);

/// <param name="Locations">The campaign's own places, factions and NPCs (same id as one of the world's = replaces it: see <c>Replaces</c>).</param>
/// <param name="Replaces">Ids of the world's entities the campaign replaces.</param>
/// <param name="Adventures">In the order they are played.</param>
/// <param name="Version">Version number set by the author; null when unversioned.</param>
/// <param name="WorldVersion">Version of the world the campaign was written for.</param>
/// <param name="WorldVersionWarning">The installed world has another version than <c>WorldVersion</c> (or one of them is missing).</param>
/// <param name="OwnWorld">Its world is the player's (it can be exported with it).</param>
public sealed record CampaignDetailDto(string Id, string Title, string Summary, string? Language, bool Own, ContentRefDto World, int Level,
    string? Hook, string? Background, ContentRefDto? Start, IReadOnlyList<LocationViewDto> Locations, IReadOnlyList<FactionViewDto> Factions,
    IReadOnlyList<NpcViewDto> Npcs, IReadOnlyList<string> Facts, IReadOnlyList<string> Replaces, IReadOnlyList<ContentRefDto> Adventures,
    string? Version = null, string? WorldVersion = null, string? WorldVersionWarning = null, bool OwnWorld = false);

/// <param name="Hook">How the adventure starts (spoilers).</param>
/// <param name="Scenes">Empty without spoilers (see <c>SceneCount</c>).</param>
/// <param name="Campaigns">Campaigns playing this adventure.</param>
/// <param name="OwnWorld">Its world is the player's (it can be exported with it).</param>
public sealed record AdventureDetailDto(string Id, string Title, string Summary, string? Language, bool Own, ContentRefDto? World, int Level,
    int SceneCount, string? Hook, string? Background, QuestViewDto? Quest, IReadOnlyList<AdventureNpcViewDto> Npcs, IReadOnlyList<SceneViewDto> Scenes,
    IReadOnlyList<ContentRefDto> Campaigns, bool OwnWorld = false);

public sealed record QuestViewDto(string Title, string Goal);

/// <param name="FromWorld">An NPC of the adventure's world, referred to by the scenes.</param>
public sealed record AdventureNpcViewDto(string Id, string Name, string Description, string Attitude, string? Secret, bool FromWorld);

/// <param name="PlaceId">Id of the world's place where it happens; null when the scene describes its own place.</param>
/// <param name="Npcs">NPCs met there (adventure's or world's).</param>
public sealed record SceneViewDto(string Id, string Title, string Goal, string Notes, string? PlaceId, string? PlaceName, string? PlaceDescription,
    IReadOnlyList<ContentRefDto> Npcs, IReadOnlyList<CheckViewDto> Checks, IReadOnlyList<string> Clues, IReadOnlyList<EncounterViewDto> Encounters,
    string? Rewards, IReadOnlyList<ExitViewDto> Exits, IReadOnlyList<ItemViewDto> Items, IReadOnlyList<RewardViewDto>? PlannedRewards = null);

/// <summary>A planned reward of a scene: its objective, what it grants, the item it needs put down there, the fight it avoids.</summary>
public sealed record RewardViewDto(string Label, string Grants, string? Item, string? Avoids);

/// <param name="Check">The roll in the system's terms ("Intimidation, DC 12").</param>
/// <param name="Planned">The engine requests the roll itself (planned roll).</param>
/// <param name="OnFailure">What the engine applies when the roll fails (<c>AdventureCheck.OnFailure</c>), in words.</param>
public sealed record CheckViewDto(string Action, string Check, string? Success, string? Failure, bool Planned, string? Distance, IReadOnlyList<string>? OnFailure = null);

/// <param name="Foes">One line per group ("2 × Wolf (CR 1/4, 50 XP)").</param>
public sealed record EncounterViewDto(string Name, string Description, IReadOnlyList<string> Foes);

/// <param name="When">When the story moves on to the scene.</param>
public sealed record ExitViewDto(ContentRefDto Scene, string When);

/// <summary>Instructions for a chatbot that will write a world, a campaign or an adventure.</summary>
/// <param name="Kind">"world", "campaign" or "adventure".</param>
/// <param name="Language">"fr" or "en": the language of the content; defaults to the request's language.</param>
/// <param name="Request">The player's wishes.</param>
/// <param name="WorldId">The world of a campaign (required) or of an adventure (optional).</param>
/// <param name="Example">Include an example of the format (longer instructions).</param>
/// <param name="ReviseId">Id of an existing content of this kind to change (the request says how) instead of writing a new one.</param>
public sealed record AuthoringPromptRequest(string Kind, string? Language = null, string? Request = null, string? WorldId = null, string? CampaignId = null, bool Example = true,
    string? ReviseId = null);

public sealed record AuthoringPromptDto(string Prompt);

/// <summary>A chatbot's answer pasted by the player.</summary>
/// <param name="Kind">"world", "campaign" or "adventure"; guessed from the content when null.</param>
/// <param name="Language">"fr" or "en": the language the content is written in; defaults to the request's language.</param>
public sealed record ContentImportRequest(string Text, string? Kind = null, string? Language = null);

/// <param name="Errors">Problems found by the engine (in English, also understood by the chatbot).</param>
/// <param name="Correction">Message to paste back to the chatbot; null when valid.</param>
/// <param name="Replaces">Saving replaces a piece of the player's content with the same id.</param>
/// <param name="Summary">What it holds, in one line.</param>
/// <param name="Saved">The content was saved.</param>
/// <param name="Changes">When it replaces a content: what changed, one line per part (removals marked ⚠).</param>
/// <param name="Warnings">What does not prevent saving (a campaign written for another version of its world).</param>
public sealed record ContentImportDto(string Kind, bool Valid, string? Id, string? Title, IReadOnlyList<string> Errors, string? Correction, bool Replaces,
    string? Summary, bool Saved = false, IReadOnlyList<string>? Changes = null, IReadOnlyList<string>? Warnings = null);

/// <summary>A content file to import: an exported package (worlds, campaigns, adventures) or a single content file.</summary>
/// <param name="Language">"fr" or "en": for content that does not declare its language; defaults to the request's language.</param>
public sealed record ContentPackageRequest(string Text, string? Language = null);

/// <param name="Valid">Every piece of content can be saved (nothing is saved otherwise).</param>
/// <param name="Saved">Everything was saved.</param>
/// <param name="Errors">Problems with the file itself (not JSON, another rule system…).</param>
/// <param name="Items">Each piece of content, in the order it is saved (worlds, adventures, campaigns).</param>
public sealed record ContentPackageImportDto(bool Valid, bool Saved, IReadOnlyList<string> Errors, IReadOnlyList<ContentImportDto> Items);

/// <summary>Content written by the configured author model (not saved: check <see cref="Import"/>, then save <see cref="Text"/>).</summary>
/// <param name="Text">The model's last answer (the content's JSON).</param>
/// <param name="Attempts">Model calls made (errors are sent back to the model).</param>
public sealed record ContentGenerationDto(string Text, int Attempts, ContentImportDto Import);

/// <param name="Kind">"world", "campaign" or "adventure".</param>
/// <param name="Version">Version number set by the author (worlds, campaigns).</param>
/// <param name="OwnWorld">A campaign or an adventure whose world is the player's too: it can be exported with it.</param>
public sealed record PlayerContentDto(string Kind, string Id, string Title, string Language, string? Version = null, bool OwnWorld = false);

/// <summary>A piece of the player's content as written in its file (texts as plain strings), for the form editor.</summary>
public sealed record ContentFileDto(string Kind, string Id, string Language, string Json);

/// <param name="Rejected">Player files that could not be loaded, with the reason.</param>
public sealed record PlayerContentListDto(IReadOnlyList<PlayerContentDto> Items, IReadOnlyList<string> Rejected);

/// <param name="Language">"fr" or "en": the language the GM narrates in; defaults to the request's language.</param>
/// <param name="Seed">Optional, for a reproducible game.</param>
/// <param name="AdventureId">Written adventure the GM follows (see <see cref="AdventureSummaryDto"/>); null for free play. With a campaign: the one to start with.</param>
/// <param name="WorldId">World to play in (see <see cref="WorldSummaryDto"/>); implied by a campaign.</param>
/// <param name="CampaignId">Campaign to play (see <see cref="CampaignSummaryDto"/>): its world and adventures.</param>
/// <param name="Companions">Other characters of the player going along with the character (copies), fighting at their side.</param>
public sealed record NewGameRequest(string CharacterId, string? Title = null, string? Premise = null, string? Language = null, ulong? Seed = null, string? AdventureId = null,
    string? WorldId = null, string? CampaignId = null, IReadOnlyList<NewCompanionDto>? Companions = null);

/// <summary>A companion for a new game: one of the player's characters, and its tactics (a preset id; null: the system's default).</summary>
public sealed record NewCompanionDto(string CharacterId, string? Tactics = null);

/// <summary>Ready-made tactics of companions (see Rpg.Game.Rules.CompanionTacticsOption).</summary>
public sealed record CompanionTacticsDto(string Id, string Name, string Description);

/// <summary>A companion of the game's character.</summary>
/// <param name="Summary">One line: class, level, Hit Points…</param>
/// <param name="Tactics">The tactics' preset id, or the system's own format for custom tactics; null: the default.</param>
/// <param name="TacticsName">How it fights, in words.</param>
public sealed record CompanionDto(string Id, string Name, string Summary, string? Tactics, string TacticsName, bool Dead);

/// <summary>New tactics for a companion (a preset id, or the system's own format).</summary>
public sealed record CompanionTacticsRequest(string Tactics);

/// <summary>Where a game stands in its written adventure (upcoming scenes are not revealed).</summary>
/// <param name="Scene">Number of scenes reached so far (the current one included).</param>
/// <param name="Number">Position of the adventure in the game's campaign (from 1); null outside a campaign.</param>
/// <param name="Count">Number of adventures of the campaign; null outside a campaign.</param>
public sealed record AdventureProgressDto(string Title, int Scene, int SceneCount, bool Completed, int? Number = null, int? Count = null);

/// <param name="Kind">"narration", "note", "roll", "warning", "encounter" or "player".</param>
public sealed record GameOutputDto(string Kind, string Text);

public sealed record GaugeDto(string Label, int Value, int Maximum);

/// <summary>A button of a sheet line (see Rpg.Game.Rules.SheetCommand): out of encounters <see cref="Command"/> goes to
/// <c>POST games/{id}/command</c>, during one it is sent as the player's input.</summary>
public sealed record SheetCommandDto(string Label, string Command, string? Hint, string? Color = null);

public sealed record SheetEntryDto(string Label, string Value, string? Hint, IReadOnlyList<SheetCommandDto>? Commands = null);

public sealed record SheetSectionDto(string Title, IReadOnlyList<SheetEntryDto> Entries);

/// <summary>Structured character sheet (see Rpg.Game.Rules.CharacterView).</summary>
public sealed record CharacterViewDto(string Subtitle, IReadOnlyList<GaugeDto> Gauges, IReadOnlyList<SheetEntryDto> Stats, IReadOnlyList<SheetSectionDto> Sections);

public sealed record EncounterParticipantDto(string Name, bool IsPlayer, int HitPoints, int MaxHitPoints, string State, bool IsActive, bool IsDown);

/// <param name="Command">Text sent as the player's input when the button is clicked.</param>
/// <param name="Color">Color chosen by the rule system ("red", "orange", "yellow", "green", "blue", "purple"); null = none.</param>
public sealed record EncounterCommandDto(string Label, string Command, string? Hint, string? Color = null);

public sealed record EncounterCommandGroupDto(string Title, IReadOnlyList<EncounterCommandDto> Commands);

/// <summary>An encounter in progress (a fight): the player's inputs are commands.</summary>
/// <param name="Status">Situation and options, as text.</param>
/// <param name="Help">List of the commands, as text.</param>
/// <param name="Commands">Buttons available now (empty when it is not the player's turn, or for systems without them).</param>
public sealed record EncounterDto(
    string Status,
    string Help,
    string Title,
    IReadOnlyList<EncounterParticipantDto> Participants,
    IReadOnlyList<SheetEntryDto> Resources,
    IReadOnlyList<EncounterCommandGroupDto> Commands);

/// <summary>A game as shown to the player. Texts are in the request's language, except the GM's narration (game language).</summary>
/// <param name="Character">Character sheet, as text.</param>
/// <param name="Sheet">Character sheet, structured.</param>
/// <param name="PendingRolls">Rolls requested by the GM, waiting for the player's confirmation.</param>
/// <param name="Remaining">What the GM left for later in the player's last input (game language), offered as suggestions.</param>
/// <param name="Suggestions">Short actions the GM suggests next (game language), not repeating <paramref name="Remaining"/>.</param>
/// <param name="PendingChoices">Title of the choices the character still has to make (e.g. after gaining a level), or null.</param>
/// <param name="Time">Game time in words ("jour 2, après-midi (vers 14 h)"), moved by scenes, rests and journeys.</param>
public sealed record GameStateDto(
    string SystemId,
    string Id,
    string Title,
    string Language,
    bool IsStarted,
    string CharacterName,
    string Character,
    CharacterViewDto Sheet,
    string? Location,
    IReadOnlyList<GameOutputDto> History,
    IReadOnlyList<string> PendingRolls,
    EncounterDto? Encounter,
    AdventureProgressDto? Adventure = null,
    bool IsOver = false,
    IReadOnlyList<string>? Remaining = null,
    IReadOnlyList<string>? Suggestions = null,
    string? PendingChoices = null,
    IReadOnlyList<CompanionDto>? Companions = null,
    string? Time = null);

/// <summary>
/// Sent by the game hub ("EncounterUpdated") during a turn, before the GM is asked: the encounter as it stands (also an
/// ended one, in its last state) and the character's sheet.
/// </summary>
public sealed record EncounterUpdateDto(EncounterDto Encounter, CharacterViewDto Sheet);

/// <summary>The player's text: an action or a line of their character, or a command during an encounter.</summary>
public sealed record PlayerInputRequest(string Text);

/// <summary>What happened during one turn, then the new state of the game.</summary>
public sealed record GameTurnResponse(IReadOnlyList<GameOutputDto> Outputs, GameStateDto State);

// ───────────── Character creation ─────────────

public sealed record CreationOptionDto(string Id, string Label, string? Description);

/// <param name="Kind">"text", "choice", "multichoice", "assign" or "numbers" (see Rpg.Game.Rules.CreationInputKind).</param>
public sealed record CreationQuestionDto(
    string Section,
    string Prompt,
    string Kind,
    IReadOnlyList<CreationOptionDto> Options,
    int Count,
    IReadOnlyList<string> Values,
    int Minimum,
    int Maximum,
    string? Help);

/// <summary>Next question of the creation (null when complete), or the error on the answer at <see cref="AnswerIndex"/>.</summary>
public sealed record CreationStepDto(int AnswerIndex, CreationQuestionDto? Question, string? Error, CharacterViewDto? Preview);

/// <summary>Every answer given so far, in order; each answer is a list of strings (option ids, text or numbers).</summary>
public sealed record CreationRequest(IReadOnlyList<IReadOnlyList<string>> Answers);

// ───────────── Administration (only for clients on the server's machine) ─────────────

/// <param name="ShowLlmTrace">Records the exchanges with the models during games and shows them under the player's input.</param>
public sealed record AdminSettingsDto(bool ShowLlmTrace);

/// <summary>The model calls made during one turn of a game.</summary>
/// <param name="Kind">"start", "input", "roll", "choices" or "command".</param>
/// <param name="Input">The player's text for an input, else null.</param>
/// <param name="Error">The turn's failure, if any.</param>
public sealed record LlmTraceTurnDto(long Id, string Kind, string? Input, DateTimeOffset Time, IReadOnlyList<LlmTraceCallDto> Calls, string? Error);

/// <summary>One model call: the prompt, the raw answer (before the engine reads it) and its failure.</summary>
/// <param name="Source">"gm" or "summarizer".</param>
/// <param name="Correction">The call sends the previous answer back with the engine's errors: <see cref="Messages"/> only holds what was added.</param>
/// <param name="Schema">Name of the JSON schema constraining the answer, null for free text.</param>
public sealed record LlmTraceCallDto(string Source, bool Correction, string? Schema, IReadOnlyList<LlmTraceMessageDto> Messages,
    string Response, string? Error, bool Streamed, double Seconds);

/// <param name="Role">"system", "user" or "assistant".</param>
public sealed record LlmTraceMessageDto(string Role, string Content);

// ---- Accounts (cookie session for the web, bearer token for the ORACLE bridge) ----

/// <summary>The session of the browser: signed in or not, and as whom.</summary>
public sealed record SessionDto(bool SignedIn, string? Email = null, string? Language = null);

public sealed record SignInRequest(string Email, string Password);

/// <summary>The code of an invitation link (the part after "#" in /invite#code: it never appears in a URL sent to the server).</summary>
public sealed record InvitationCodeRequest(string Code);

/// <param name="State">"valid", "unknown", "used", "cancelled" or "expired".</param>
/// <param name="Message">Why the link cannot be used, in the request's language (null when valid).</param>
public sealed record InvitationDto(string State, string? Email, string? Message);

public sealed record AcceptInvitationRequest(string Code, string Password);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>The bridge exchanges the account's e-mail and password for a revocable token.</summary>
public sealed record BridgeTokenRequest(string Email, string Password, string MachineName);

public sealed record BridgeTokenDto(string Token, DateTime ExpiresAt);

/// <summary>What the bridge's token stands for.</summary>
public sealed record BridgeSessionDto(string Email);

// ---- Protocol of the ORACLE bridge (hub /hubs/bridge, bearer token of the bridge) ----
// The bridge connects to the server, calls Hello, then answers the server's "Complete" calls (SignalR client results);
// while streaming it sends the text chunks with the hub method StreamChunk(callId, text) before returning the result.

public static class BridgeProtocol
{
    /// <summary>Raised on every incompatible change of the messages below.</summary>
    public const int Version = 1;

    /// <summary>The oldest protocol version the server still accepts.</summary>
    public const int MinimumVersion = 1;

    public const string HubPath = "/hubs/bridge";

    /// <summary>Server → bridge: answer a model call (argument <see cref="BridgeCallDto"/>, result <see cref="BridgeResultDto"/>).</summary>
    public const string Complete = "Complete";

    /// <summary>Server → bridge: another bridge of the same account connected and replaced this one.</summary>
    public const string Replaced = "Replaced";
}

/// <summary>A model configured in the bridge.</summary>
/// <param name="Kind">Its type: "claude-code", "codex", "lmstudio", "ollama", "llamacpp", "anthropic", "openai-compatible"…</param>
/// <param name="Streaming">The bridge can stream its answers.</param>
/// <param name="JsonSchema">The model can be constrained by a JSON schema.</param>
/// <param name="Ready">Detected as usable (installed, server running, model loaded…).</param>
/// <param name="Problem">Why it is not ready, in the bridge's language.</param>
public sealed record BridgeModuleDto(string Id, string Name, string Kind, string Model, bool Streaming = true, bool JsonSchema = true,
    bool Ready = true, string? Problem = null);

/// <summary>First message of the bridge after connecting (hub method Hello). <paramref name="Language"/>: of its interface ("fr", "en"), for the errors.</summary>
public sealed record BridgeHelloDto(int ProtocolVersion, string BridgeVersion, string MachineName, IReadOnlyList<BridgeModuleDto> Modules,
    string Language = "fr");

/// <summary>The server's answer to Hello.</summary>
public sealed record BridgeWelcomeDto(string Email, int ProtocolVersion);

/// <param name="Role">"system", "user" or "assistant".</param>
public sealed record BridgeMessageDto(string Role, string Content);

/// <summary>A model request. <paramref name="Schema"/>: JSON text of the schema constraining the answer, with its name.</summary>
public sealed record BridgeRequestDto(IReadOnlyList<BridgeMessageDto> Messages, double? Temperature = null, int? MaxTokens = null,
    string? SchemaName = null, string? Schema = null, int? StableSystemPrefix = null);

public sealed record BridgeCallDto(string CallId, string Module, BridgeRequestDto Request, bool Stream);

/// <summary>The answer of a call, or its error (<paramref name="Failure"/> = name of the failure kind, messages in both languages).</summary>
public sealed record BridgeResultDto(string? Content, string? FinishReason = null, int? PromptTokens = null, int? CompletionTokens = null,
    string? Failure = null, string? ErrorFrench = null, string? ErrorEnglish = null)
{
    public bool IsError => Failure is not null;
}

/// <summary>What the server accepts from bridges (<c>GET /api/bridge/version</c>, no account needed): checked before signing in.</summary>
public sealed record BridgeServerInfoDto(int ProtocolVersion, int MinimumProtocolVersion);

// ---- Management by ORACLE Server (local route, header X-Oracle-Manager = the key kept in the database) ----

public sealed record ManagerBridgeDto(int AccountId, string MachineName, string BridgeVersion, int Modules, DateTimeOffset ConnectedAt);

/// <param name="Players">Browser connections to the game hub (open play pages).</param>
public sealed record ManagerStatusDto(DateTimeOffset StartedAt, int Players, IReadOnlyList<ManagerBridgeDto> Bridges,
    int PendingCalls = 0, IReadOnlyList<ManagerErrorDto>? RecentErrors = null, bool ShowLlmTrace = false);

/// <summary>A recent error of the server: when, for which account (0 = none), what (in English, without game content).</summary>
public sealed record ManagerErrorDto(DateTimeOffset Time, int AccountId, string Message);

/// <summary>A recorded turn of a game for ORACLE Server's trace (<c>GET /api/manager/trace</c>, while the trace is on).</summary>
public sealed record ManagerTraceDto(int AccountId, string System, string Game, LlmTraceTurnDto Turn);

// ---- The player's models (web page Tools) ----

/// <summary>A model the player can pick: a module of their bridge, or Server Test Model (<see cref="ServerTest"/>).</summary>
public sealed record ModelOptionDto(string Id, string Name, string Kind, string Model, bool Ready, string? Problem, bool ServerTest = false);

/// <summary>
/// The account's models: its bridge (connected or not), what it offers, Server Test Model when offered and loaded, the choice per role
/// ("gm", "summarizer", "author"; null = default) and the module each role uses now (null = nothing available).
/// </summary>
public sealed record ModelsDto(bool BridgeConnected, string? BridgeMachine, IReadOnlyList<ModelOptionDto> Options,
    IReadOnlyDictionary<string, string?> Choices, IReadOnlyDictionary<string, string?> Effective)
{
    /// <summary>The game master has a model: games can be played.</summary>
    public bool Available => Effective.GetValueOrDefault("gm") is not null;
}

/// <param name="Module">A bridge module id, "server-test", or null for the default.</param>
public sealed record ModelChoiceRequest(string Role, string? Module);

/// <summary>A downloadable build of the bridge.</summary>
/// <param name="Platform">Runtime id: "win-x64", "linux-x64", "osx-x64", "osx-arm64".</param>
public sealed record BridgeDownloadDto(string Platform, string FileName, long Size);
