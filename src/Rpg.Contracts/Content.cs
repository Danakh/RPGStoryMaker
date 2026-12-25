namespace Rpg.Contracts;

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
/// <param name="CampaignId">For an adventure: the campaign it is added to when saved (a copy of it when it is not the player's).</param>
public sealed record ContentImportRequest(string Text, string? Kind = null, string? Language = null, string? CampaignId = null);

/// <summary>An existing adventure to add at the end of a campaign (<c>POST content/campaigns/{id}/adventures</c>).</summary>
public sealed record CampaignAdventureRequest(string AdventureId);

/// <param name="Errors">Problems found by the engine (in English, also understood by the chatbot).</param>
/// <param name="Correction">Message to paste back to the chatbot; null when valid.</param>
/// <param name="Replaces">Saving replaces a piece of the player's content with the same id.</param>
/// <param name="Summary">What it holds, in one line.</param>
/// <param name="Saved">The content was saved.</param>
/// <param name="Changes">When it replaces a content: what changed, one line per part (removals marked ⚠).</param>
/// <param name="Warnings">What does not prevent saving (a campaign written for another version of its world).</param>
/// <param name="Campaign">The campaign an adventure is added to when saved: the player's own or their new copy.</param>
public sealed record ContentImportDto(string Kind, bool Valid, string? Id, string? Title, IReadOnlyList<string> Errors, string? Correction, bool Replaces,
    string? Summary, bool Saved = false, IReadOnlyList<string>? Changes = null, IReadOnlyList<string>? Warnings = null,
    ContentRefDto? Campaign = null);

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

/// <summary>
/// What a content may refer to, for the editor's lists (<c>GET content/references[?world=id]</c>): the worlds of the system and
/// the player, the places and NPCs of a world, the system's creatures. The content's own places, NPCs and scenes are read by
/// the editor from the content itself.
/// </summary>
public sealed record ContentReferencesDto(IReadOnlyList<ContentReferenceDto> Worlds, IReadOnlyList<ContentReferenceDto> Places,
    IReadOnlyList<ContentReferenceDto> Npcs, IReadOnlyList<ContentReferenceDto> Creatures);

/// <param name="Id">What the content writes.</param>
/// <param name="Label">What the player reads in the list.</param>
public sealed record ContentReferenceDto(string Id, string Label);
