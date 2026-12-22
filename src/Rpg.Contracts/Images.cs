namespace Rpg.Contracts;

// ───────────── Portraits ─────────────

/// <summary>A portrait: the picture (base64 of <paramref name="MediaType"/>) and the prompt the image model was given.</summary>
public sealed record PortraitDto(string MediaType, string Data, string? Prompt = null);

/// <summary>Draws the portrait of a character being created, from the answers given so far; <paramref name="Appearance"/>: what the player wants to see.</summary>
public sealed record CreationPortraitRequest(IReadOnlyList<IReadOnlyList<string>> Answers, string? Appearance = null);

/// <summary>Draws a portrait: in a game, the hero's (<paramref name="Npc"/> null) or an NPC's; <paramref name="Appearance"/>: what the player wants to see.</summary>
public sealed record PortraitRequest(string? Npc = null, string? Appearance = null);

/// <summary>The portraits of a game: the hero's, the ids of the NPCs drawn, and whether a portrait can be drawn now (an image model is set up).</summary>
public sealed record GamePortraitsDto(bool Hero, IReadOnlyList<string> Npcs, bool CanDraw);

// ───────────── The page's image model ─────────────

/// <summary>
/// The image model of Soroto in the browser: preset (<c>sd-webui</c>, <c>sd-cpp</c>, <c>openai-images</c>, <c>openai</c>), address,
/// model (empty: the server's own), size, steps, style added to every prompt (null: Soroto's), and whether the page's local chat
/// models (LM Studio, Ollama) are unloaded while a picture is drawn, then loaded again.
/// </summary>
public sealed record PageImageModelDto(string Preset, string BaseUrl, string? Model, bool HasKey, int Width, int Height, int Steps, string? Style,
    bool FreeGpu, bool Ready, string? Problem);

/// <summary>Sets the page's image model; <paramref name="ApiKey"/> null keeps the saved key.</summary>
public sealed record PageImageModelRequest(string Preset, string? BaseUrl, string? Model = null, string? ApiKey = null, int? Width = null, int? Height = null,
    int? Steps = null, string? Style = null, bool FreeGpu = true);
