namespace Rpg.Contracts;

/// <param name="Adventure">Title of the written adventure the game follows, if any.</param>
/// <param name="Campaign">Title of the campaign the game follows, if any.</param>
public sealed record GameSummaryDto(string Id, string Title, string Language, int Turn, int Scene, string? Location, DateTimeOffset LastPlayed, string? Adventure = null,
    string? Campaign = null);

/// <param name="Language">"fr" or "en": the language the GM narrates in; defaults to the request's language.</param>
/// <param name="Seed">Optional, for a reproducible game.</param>
/// <param name="AdventureId">Written adventure the GM follows (see <see cref="AdventureSummaryDto"/>); null for free play. With a campaign: the one to start with.</param>
/// <param name="WorldId">World to play in (see <see cref="WorldSummaryDto"/>); implied by a campaign.</param>
/// <param name="CampaignId">Campaign to play (see <see cref="CampaignSummaryDto"/>): its world and adventures.</param>
/// <param name="Companions">Other characters of the player going along with the character (copies), fighting at their side.</param>
/// <param name="Options">The game options not off: "id" (a toggle on) or "id=value" (<see cref="GameOptionDto"/>); none: every option off.</param>
/// <param name="OptionsAttested">The player attested what an option asks (adult content: their majority).</param>
public sealed record NewGameRequest(string CharacterId, string? Title = null, string? Premise = null, string? Language = null, ulong? Seed = null, string? AdventureId = null,
    string? WorldId = null, string? CampaignId = null, IReadOnlyList<NewCompanionDto>? Companions = null, IReadOnlyList<string>? Options = null,
    bool OptionsAttested = false);

/// <summary>An option of a game (a solo play tool: oracle, session zero…; see Rpg.Game.GameOptions), off unless chosen.</summary>
/// <param name="Enabled">Not off (a toggle on, a choice other than the first, a text not empty).</param>
/// <param name="Kind">"toggle", "choice" or "text".</param>
/// <param name="Value">"on"/"off", a choice's id, or the text.</param>
/// <param name="Group">The group it is shown in (session zero…).</param>
/// <param name="OneWay">Once on, it cannot be turned off (iron mode).</param>
/// <param name="RequiresAttestation">Turning it on needs the player's attestation (adult content).</param>
public sealed record GameOptionDto(string Id, string Name, string Description, bool Enabled, string Kind = "toggle", string Value = "",
    IReadOnlyList<GameOptionChoiceDto>? Choices = null, string? Group = null, bool OneWay = false, bool RequiresAttestation = false);

/// <summary>A value a "choice" option may take.</summary>
public sealed record GameOptionChoiceDto(string Id, string Name);

/// <summary>Sets an option of a game (<see cref="GameOptionDto.Id"/>): <paramref name="Value"/> when given, else on or off.</summary>
public sealed record GameOptionRequest(string Option, bool Enabled, string? Value = null, bool Attested = false);

/// <summary>A companion for a new game: one of the player's characters, and its tactics (a preset id; null: the system's default).</summary>
public sealed record NewCompanionDto(string CharacterId, string? Tactics = null);

/// <summary>Ready-made tactics of companions (see Rpg.Game.Rules.CompanionTacticsOption).</summary>
public sealed record CompanionTacticsDto(string Id, string Name, string Description);

/// <summary>A companion of the game's character.</summary>
/// <param name="Summary">One line: class, level, Hit Points…</param>
/// <param name="Tactics">The tactics' preset id, or the system's own format for custom tactics; null: the default.</param>
/// <param name="TacticsName">How it fights, in words.</param>
/// <param name="Sheet">The companion's full sheet (what they hold, carry and can cast), shown on demand.</param>
public sealed record CompanionDto(string Id, string Name, string Summary, string? Tactics, string TacticsName, bool Dead, CharacterViewDto? Sheet = null);

/// <summary>New tactics for a companion (a preset id, or the system's own format).</summary>
public sealed record CompanionTacticsRequest(string Tactics);

/// <summary>Where a game stands in its written adventure (upcoming scenes are not revealed).</summary>
/// <param name="Scene">Number of scenes reached so far (the current one included).</param>
/// <param name="Number">Position of the adventure in the game's campaign (from 1); null outside a campaign.</param>
/// <param name="Count">Number of adventures of the campaign; null outside a campaign.</param>
public sealed record AdventureProgressDto(string Title, int Scene, int SceneCount, bool Completed, int? Number = null, int? Count = null);

/// <summary>A term of the compendium the line names (see Rpg.Game.Rules.CompendiumLink): the article to open and the term
/// as it is written in the line, for the interface to turn into a link.</summary>
public sealed record CompendiumLinkDto(string Category, string Id, string Name);

/// <param name="Kind">"narration", "note", "roll", "warning", "encounter" or "player".</param>
/// <param name="Links">The glossary terms the line names; null when it names none.</param>
public sealed record GameOutputDto(string Kind, string Text, IReadOnlyList<CompendiumLinkDto>? Links = null);

public sealed record GaugeDto(string Label, int Value, int Maximum, string? Hint = null);

/// <summary>A button of a sheet line (see Rpg.Game.Rules.SheetCommand): out of encounters <see cref="Command"/> goes to
/// <c>POST games/{id}/command</c>, during one it is sent as the player's input.</summary>
public sealed record SheetCommandDto(string Label, string Command, string? Hint, string? Color = null);

public sealed record SheetEntryDto(string Label, string Value, string? Hint, IReadOnlyList<SheetCommandDto>? Commands = null,
    IReadOnlyList<CompendiumLinkDto>? Links = null);

public sealed record SheetSectionDto(string Title, IReadOnlyList<SheetEntryDto> Entries, bool HintTips = false);

/// <summary>Structured character sheet (see Rpg.Game.Rules.CharacterView).</summary>
public sealed record CharacterViewDto(string Subtitle, IReadOnlyList<GaugeDto> Gauges, IReadOnlyList<SheetEntryDto> Stats, IReadOnlyList<SheetSectionDto> Sections);

/// <param name="Row">"front", "back" or "reserve" in a fight in formation; null: no rows.</param>
public sealed record EncounterParticipantDto(string Name, bool IsPlayer, int HitPoints, int MaxHitPoints, string State, bool IsActive, bool IsDown,
    IReadOnlyList<CompendiumLinkDto>? Links = null, string? Row = null)
{
    /// <summary>What <see cref="EncounterCommandDto.Target"/> calls them.</summary>
    public string? Id { get; init; }
    /// <summary>Place among those who still act this round, 0 for whoever acts now; null: not told, or already acted.</summary>
    public int? Turn { get; init; }
    /// <summary>What they spend besides their hit points (MP).</summary>
    public GaugeDto? Power { get; init; }
    /// <summary>Address of the picture of their kind, shown when they have no portrait of their own; null: none.</summary>
    public string? Picture { get; init; }
}

/// <param name="Command">Text sent as the player's input when the button is clicked.</param>
/// <param name="Color">Color chosen by the rule system ("red", "orange", "yellow", "green", "blue", "purple"); null = none.</param>
/// <param name="Cells">Squares of the map it can be aimed at ("e5"): the one chosen is added to the command.</param>
public sealed record EncounterCommandDto(string Label, string Command, string? Hint, string? Color = null, IReadOnlyList<string>? Cells = null, EncounterAreaDto? Area = null)
{
    /// <summary>The participant it is aimed at (<see cref="EncounterParticipantDto.Id"/>), and what is done to them, without their name; null: aimed at nobody.</summary>
    public string? Target { get; init; }
    public string? Action { get; init; }
}

/// <summary>An area to aim at a square of the map (see Rpg.Game.Rules.EncounterArea): the square chosen is added to the command.</summary>
public sealed record EncounterAreaDto(string Shape, int Size, int Width, bool FromSelf, int Range, int X, int Y, int Side, IReadOnlyList<string> Untouched, int Spared);

/// <param name="Token">On a map, the token these commands are about.</param>
public sealed record EncounterCommandGroupDto(string Title, IReadOnlyList<EncounterCommandDto> Commands, string? Token = null)
{
    /// <summary>What to know before choosing (what is worn now).</summary>
    public string? Note { get; init; }
}

public sealed record EncounterFeatureDto(string Name, IReadOnlyList<EncounterSquareDto> Squares);

/// <summary>A fight on a map (see Rpg.Game.Rules.EncounterMap); positions are 0-based, a square's name is "e5".</summary>
public sealed record EncounterMapDto(IReadOnlyList<string> Rows, IReadOnlyList<EncounterTokenDto> Tokens, IReadOnlyList<EncounterMoveDto> Moves,
    IReadOnlyList<EncounterSquareDto> Lights, IReadOnlyList<EncounterSquareDto> Areas)
{
    /// <summary>What the place is known by (the altar), with the squares it fills.</summary>
    public IReadOnlyList<EncounterFeatureDto> Features { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public int Height => Rows.Count;
    [System.Text.Json.Serialization.JsonIgnore] public int Width => Rows.Count == 0 ? 0 : Rows[0].Length;
}

public sealed record EncounterSquareDto(int X, int Y);

public sealed record EncounterTokenDto(string Id, string Name, string Mark, int X, int Y, int Side, bool IsPlayer, bool IsActive, bool IsDown, int HitPoints, int MaxHitPoints)
{
    /// <summary>How high above the ground it flies, as told; null on the ground.</summary>
    public string? Height { get; init; }
    /// <inheritdoc cref="EncounterParticipantDto.Picture"/>
    public string? Picture { get; init; }
}

public sealed record EncounterMoveDto(string Cell, string Cost, IReadOnlyList<string> Path, IReadOnlyList<string> Warnings, string Command);

/// <summary>An encounter in progress (a fight): the player's inputs are commands.</summary>
/// <param name="Status">Situation and options, as text.</param>
/// <param name="Help">List of the commands, as text.</param>
/// <param name="Menus">The groups of buttons are menus, opened one at a time.</param>
/// <param name="Map">The map, for a fight played on one.</param>
/// <param name="Commands">Buttons available now (empty when it is not the player's turn, or for systems without them).</param>
public sealed record EncounterDto(
    string Status,
    string Help,
    string Title,
    IReadOnlyList<EncounterParticipantDto> Participants,
    IReadOnlyList<SheetEntryDto> Resources,
    IReadOnlyList<EncounterCommandGroupDto> Commands,
    bool Menus = false,
    EncounterMapDto? Map = null)
{
    /// <summary>Two sides face to face in rows, drawn with their portraits.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool InFormation => Participants.Any(p => p.Row is not null);
}

/// <summary>A game as shown to the player. Texts are in the request's language, except the GM's narration (game language).</summary>
/// <param name="Character">Character sheet, as text.</param>
/// <param name="Sheet">Character sheet, structured.</param>
/// <param name="PendingRolls">Rolls requested by the GM, waiting for the player's confirmation.</param>
/// <param name="Remaining">What the GM left for later in the player's last input (game language), offered as suggestions.</param>
/// <param name="Suggestions">Short actions the GM suggests next (game language), not repeating <paramref name="Remaining"/>.</param>
/// <param name="PendingChoices">Title of the choices the character still has to make (e.g. after gaining a level), or null.</param>
/// <param name="ChoicesOptional">Nothing waits for these choices: the player makes them whenever they like (a Character Reset).</param>
/// <param name="Time">Game time in words ("jour 2, après-midi (vers 14 h)"), moved by scenes, rests and journeys.</param>
/// <param name="Recap">"Previously…" of a game whose scenes have ended (<c>GameHistory.Recap</c>), for a player coming back to it; null before.</param>
/// <param name="EarlierOutputs">Outputs of the start of a long game left out of <paramref name="History"/> (its last ones are sent).</param>
/// <param name="Options">The game's options, on or off (<c>POST games/{id}/options</c>).</param>
/// <param name="ProgressOptions">What the engine offers to move a stalled adventure scene on (<c>POST games/{id}/progress</c>); empty most of the time.</param>
/// <param name="CanUndo">The last turn can be undone (<c>POST games/{id}/undo</c>).</param>
/// <param name="CanSetGoal">The player may set their character a goal of their own, or correct <paramref name="Goal"/> (<c>POST games/{id}/goal</c>).</param>
/// <param name="Goal">That goal, waiting for the player's answer.</param>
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
    string? Time = null,
    string? Recap = null,
    int EarlierOutputs = 0,
    IReadOnlyList<ProgressOptionDto>? ProgressOptions = null,
    bool CanUndo = false,
    IReadOnlyList<GameOptionDto>? Options = null,
    bool CanRewrite = false,
    bool CanXCard = false,
    bool ChoicesOptional = false,
    bool CanSetGoal = false,
    PersonalGoalDto? Goal = null);

/// <summary>The goal the player set their own character, as the author model understood it (game language): to be confirmed or dropped with one of <see cref="GameStateDto.ProgressOptions"/>, or corrected.</summary>
/// <param name="Objective">What is to be reached.</param>
/// <param name="Lead">What the character has to begin with.</param>
/// <param name="Assumes">What the quest takes for granted about the character, that the player had not said.</param>
/// <param name="FirstStepOf">The larger goal this one is only a first step towards; null: it is the whole of it.</param>
/// <param name="Confirm">Id of the option that confirms it.</param>
/// <param name="Drop">Id of the option that drops it.</param>
public sealed record PersonalGoalDto(string Title, string Objective, string Lead, IReadOnlyList<string> Assumes, string? FirstStepOf, string Confirm, string Drop);

/// <summary>Tells the GM's last narration again: <paramref name="XCard"/> = struck with the X card (its subject never comes back), else another telling.</summary>
public sealed record RewriteRequest(bool XCard);

/// <summary>A way the engine offers to move a stalled adventure scene on (a planned fight, an exit, the conclusion), apart from the GM's suggestions.</summary>
/// <param name="Hint">What it means for the story, shown on demand.</param>
/// <param name="GivesUp">It fails a quest: given up, or refused.</param>
public sealed record ProgressOptionDto(string Id, string Label, string? Hint, bool GivesUp = false);

/// <summary>The player has the engine move the story on with one of <see cref="GameStateDto.ProgressOptions"/>.</summary>
public sealed record ProgressRequest(string Option);

/// <summary>The player sets out from the map on one of the journeys of <see cref="MapPlaceDto.Journeys"/>.</summary>
/// <param name="Journey">Its <see cref="JourneyDto.Id"/>.</param>
public sealed record TravelRequest(string Journey);

/// <summary>The game after its last turn was undone.</summary>
/// <param name="Input">What the player had typed for the undone turn (to put back in the input), or null.</param>
public sealed record UndoResponse(GameStateDto State, string? Input);

/// <summary>
/// Sent by the game hub ("EncounterUpdated") during a turn, before the GM is asked: the encounter as it stands (also an
/// ended one, in its last state) and the character's sheet.
/// </summary>
public sealed record EncounterUpdateDto(EncounterDto Encounter, CharacterViewDto Sheet);

/// <summary>The turns the web client plays (the game hub's methods of the same names, the REST routes in lower case).</summary>
public enum GameTurnKind
{
    Start,
    Input,
    Roll,
    Progress,
    Travel,
    Goal,
}

/// <summary>
/// What a turn being played sends the web client before its result: the game hub's messages of the same names, or the engine
/// running in the page (Soroto in the browser). The final <see cref="GameTurnResponse"/> still holds every output.
/// </summary>
public interface IGameTurnEvents
{
    /// <summary>A piece of the GM's narration, as the model generates it.</summary>
    void NarrationDelta(string text);

    /// <summary>The narration streamed since the last output is dropped (answer rejected).</summary>
    void NarrationDiscarded();

    /// <summary>The answer was rejected and the GM is asked again right away (its new narration often repeats the dropped one).</summary>
    void NarrationRetried();

    /// <summary>The answer announced a roll or a fight before its narration: that narration is not streamed.</summary>
    void NarrationWithheld();

    /// <summary>The encounter as it stands, before the GM narrates a fight's decisive moments or its end.</summary>
    void EncounterUpdated(EncounterUpdateDto update);

    /// <summary>An output of the turn, as soon as it is produced.</summary>
    void Output(GameOutputDto output);
}

/// <summary>The player's text: an action or a line of their character, or a command during an encounter.</summary>
public sealed record PlayerInputRequest(string Text);

/// <summary>What happened during one turn, then the new state of the game.</summary>
public sealed record GameTurnResponse(IReadOnlyList<GameOutputDto> Outputs, GameStateDto State);

/// <summary>
/// The campaign glossary of a game: the places and NPCs the character knows of (visited or met, or only heard of), as the
/// player may see them: names and descriptions in the game's language, labels in the language asked.
/// </summary>
public sealed record CampaignGlossaryDto(IReadOnlyList<GlossaryPlaceDto> Places, IReadOnlyList<GlossaryNpcDto> Npcs);

/// <param name="Kind">Kind of place, in words ("Localité").</param>
/// <param name="Visited">The character has been there; false: only heard of.</param>
/// <param name="Here">The character is there now.</param>
/// <param name="Within">The known place containing it.</param>
/// <param name="Ways">Known places reachable from it, with the travel when known ("Moulinet (une journée)").</param>
/// <param name="Contains">Known places inside it.</param>
/// <param name="Npcs">NPCs met who were last seen there.</param>
/// <param name="Facts">Facts recorded about it during the game.</param>
public sealed record GlossaryPlaceDto(string Id, string Name, string Description, string Kind, bool Visited, bool Here, bool Destroyed, string? Within,
    IReadOnlyList<string> Ways, IReadOnlyList<string> Contains, IReadOnlyList<string> Npcs, IReadOnlyList<string> Facts);

/// <param name="Met">The character has met them; false: only heard of.</param>
/// <param name="State">What the character knows of their state, in words: attitude once met, dead or missing, with the character.</param>
/// <param name="Alive">Neither dead nor missing.</param>
/// <param name="SeenAt">Known place where the character last saw them.</param>
/// <param name="Told">What they told the character.</param>
/// <param name="Facts">Facts recorded about them during the game.</param>
public sealed record GlossaryNpcDto(string Id, string Name, string Description, bool Met, string? State, bool Alive, string? SeenAt,
    IReadOnlyList<string> Told, IReadOnlyList<string> Facts);

/// <summary>
/// The player's journal of a game (<c>GET games/{id}/journal</c>): the campaign glossary, the quests, the story as it was
/// summarized, the player's own notes. Only what the player knows; texts in the game's language, labels in the language asked.
/// </summary>
/// <param name="Chronicle">The first <paramref name="ChronicledChapters"/> chapters told in one text; null when none were folded.</param>
/// <param name="Time">The game's clock now, in words.</param>
public sealed record JournalDto(CampaignGlossaryDto Glossary, IReadOnlyList<JournalQuestDto> Quests, string? Chronicle, int ChronicledChapters,
    IReadOnlyList<JournalChapterDto> Chapters, IReadOnlyList<PlayerNoteDto> Notes, string Time,
    SituationDto? Situation = null);

/// <summary>Where the hero stands in the world, as they know it (see Rpg.Game.PlayerSituation); null in the journal when there is nothing to say.</summary>
/// <param name="Rumors">What they heard of the threats.</param>
public sealed record SituationDto(IReadOnlyList<SituationGoalDto> Goals, IReadOnlyList<GaugeDto> Standings, IReadOnlyList<SituationLineDto> Reputations,
    IReadOnlyList<SituationLineDto> Deadlines, IReadOnlyList<string> Rumors);

/// <param name="Status">ahead, reached or lost.</param>
/// <param name="Final">The campaign ends with it.</param>
public sealed record SituationGoalDto(string Title, string Summary, bool Final, string Status, string StatusLabel);

/// <summary>A name and what is said of it (a faction and its opinion, a quest and its last day).</summary>
public sealed record SituationLineDto(string Name, string Text);

/// <param name="Status">active, completed or failed.</param>
/// <param name="StatusLabel">The status in words.</param>
/// <param name="Tasks">What the quest being followed asks for in any order; null: nothing of the kind.</param>
public sealed record JournalQuestDto(string Id, string Title, string Status, string StatusLabel, IReadOnlyList<string> Notes, IReadOnlyList<string> Facts,
    IReadOnlyList<JournalTaskDto>? Tasks = null);

/// <param name="Status">open, done or closed (another way was taken).</param>
public sealed record JournalTaskDto(string Title, string Status, string StatusLabel);

/// <param name="Summary">Null while the chapter goes on.</param>
/// <param name="Digest">Its first <paramref name="DigestedScenes"/> scenes told in one text; null when none were folded.</param>
public sealed record JournalChapterDto(int Number, string? Title, string? Summary, string? Digest, int DigestedScenes, IReadOnlyList<JournalSceneDto> Scenes);

/// <param name="Summary">Null while the scene goes on.</param>
/// <param name="Started">When it started in the game, in words; null when unknown.</param>
public sealed record JournalSceneDto(int Number, string? Title, string? Summary, string? Started);

/// <param name="Index">Its place in the list, to change it.</param>
/// <param name="Written">Game time when it was written, in words.</param>
public sealed record PlayerNoteDto(int Index, string Text, string Written);

/// <summary>Writes a note of the journal: <see cref="Index"/> null adds one, otherwise replaces it (removed when <see cref="Text"/> is empty).</summary>
public sealed record PlayerNoteRequest(int? Index, string? Text);

/// <summary>
/// The world map as the player knows it (<c>GET games/{id}/map</c>): known places, the ways between them, where the
/// character is. Positions are the engine's (<see cref="MapPlaceDto.X"/>, <see cref="MapPlaceDto.Y"/>).
/// </summary>
public sealed record WorldMapDto(IReadOnlyList<MapPlaceDto> Places, IReadOnlyList<MapWayDto> Ways, string? Here);

/// <param name="Kind">Kind of place, as an id (region, settlement…), for the drawing.</param>
/// <param name="KindLabel">The kind in words.</param>
/// <param name="Visited">The character has been there; false: only heard of.</param>
/// <param name="Within">Id of the closest known place containing it.</param>
/// <param name="X">Where it is on the map, from west (0) to east (100); null with <paramref name="Y"/>: inside <paramref name="Within"/>.</param>
/// <param name="Y">From north (0) to south (100).</param>
public sealed record MapPlaceDto(string Id, string Name, string Kind, string KindLabel, bool Visited, bool Here, bool Destroyed, string? Within,
    double? X = null, double? Y = null)
{
    public string Description { get; init; } = "";

    /// <summary>The land there, in the rule system's words; null when unknown.</summary>
    public string? Terrain { get; init; }

    /// <summary>The color of the land on the map (CSS); null: none.</summary>
    public string? Color { get; init; }

    /// <summary>The journeys there from where the character is, one per pace, the usual one first; empty: no known way.</summary>
    public IReadOnlyList<JourneyDto> Journeys { get; init; } = [];

    /// <summary>The known places on the way there, the destination apart.</summary>
    public IReadOnlyList<string> Through { get; init; } = [];
}

/// <summary>A journey the player may set out on (<see cref="TravelRequest"/>).</summary>
/// <param name="Pace">The pace, in the rule system's words.</param>
/// <param name="Duration">How long it takes, nights included; null when no way says.</param>
/// <param name="Effect">What the pace changes on the way.</param>
public sealed record JourneyDto(string Id, string Pace, string? Duration, string? Effect);

/// <param name="Travel">Travel time and means, when known.</param>
public sealed record MapWayDto(string From, string To, string? Travel);

/// <summary>A game file (exported by <c>GET games/{id}/export</c>) to add as a new game.</summary>
public sealed record GameImportRequest(string Json);

/// <summary>One thing the GM remembers (option memory-editing): <see cref="Kind"/> = fact, npcNote, questNote, scene, chapter, digest, chronicle.</summary>
public sealed record MemoryEntryDto(string Id, string Kind, string Label, string Text, bool Removable);

/// <summary>Corrects what the GM remembers: <see cref="Text"/> replaces the entry; empty forgets a fact or a note.</summary>
public sealed record MemoryCorrectionRequest(string Id, string? Text);

/// <summary>A named save point of a game (option branches).</summary>
public sealed record SavePointDto(int Number, string Name, int Turn, string? Location, DateTime Created);

/// <summary>Makes a save point of the game as it is now.</summary>
public sealed record SavePointRequest(string Name);

/// <summary>A new game going on from this one (<see cref="Point"/> null = as it is now) under <see cref="Title"/>.</summary>
public sealed record BranchRequest(string Title, int? Point = null);

/// <summary>A merchant the character can trade with now (<c>GET games/{id}/merchants</c>): their stock and services.</summary>
/// <param name="Services">What else they offer, with its price, in the game's language; null: nothing.</param>
public sealed record MerchantDto(string Name, IReadOnlyList<MerchantItemDto> Stock, string? Services)
{
    /// <summary>The services the engine sells for them (a night at the inn, a spell), with their price ("per person" included); quantity null.</summary>
    public IReadOnlyList<MerchantItemDto> Offers { get; init; } = [];
}

/// <param name="Name">The item in the game's language.</param>
/// <param name="Price">Its price in words, in the game's language.</param>
/// <param name="Quantity">How many are left; null: as many as wanted.</param>
public sealed record MerchantItemDto(string Name, string Price, int? Quantity);
