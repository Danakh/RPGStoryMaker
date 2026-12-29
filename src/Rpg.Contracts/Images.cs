namespace Rpg.Contracts;

// ───────────── Portraits ─────────────

/// <summary>A portrait: the picture (base64 of <paramref name="MediaType"/>) and the prompt the image model was given.</summary>
public sealed record PortraitDto(string MediaType, string Data, string? Prompt = null);

/// <summary>Draws the portrait of a character being created, from the answers given so far; <paramref name="Appearance"/>: what the player wants to see.</summary>
public sealed record CreationPortraitRequest(IReadOnlyList<IReadOnlyList<string>> Answers, string? Appearance = null);

/// <summary>Draws a portrait: in a game, the hero's (<paramref name="Npc"/> null) or an NPC's; <paramref name="Appearance"/>: what the player wants to see.</summary>
public sealed record PortraitRequest(string? Npc = null, string? Appearance = null);

/// <summary>The portraits of a game: the hero's, the ids of the NPCs drawn, and whether a portrait can be drawn now (an image model is set up).</summary>
/// <param name="Owners">The same people by the name a fight calls them.</param>
public sealed record GamePortraitsDto(bool Hero, IReadOnlyList<string> Npcs, bool CanDraw, IReadOnlyList<PortraitOwnerDto> Owners);

/// <param name="Npc">The NPC's id; null: the hero.</param>
public sealed record PortraitOwnerDto(string Name, string? Npc);

// ───────────── The image model (the page's, or local Soroto's) ─────────────

/// <summary>
/// The image model set up: preset (<c>sd-webui</c>, <c>sd-cpp</c>, <c>openai-images</c>, <c>openai</c>), address, model (empty: the
/// server's own), size, steps (null: the model's own), style added to every prompt (null: Soroto's), and whether the local chat
/// models (LM Studio, Ollama) are unloaded while a picture is drawn, then loaded again. <paramref name="Models"/>: what the
/// server offered at the last test; <paramref name="Current"/>: the model it has loaded now; <paramref name="ModelName"/>: the
/// name of the model drawing (the one chosen, else the server's own).
/// </summary>
public sealed record ImageModelDto(string Preset, string BaseUrl, string? Model, bool HasKey, int Width, int Height, int? Steps, string? Style,
    bool FreeGpu, bool Ready, string? Problem, IReadOnlyList<ImageModelOptionDto> Models, string? Current, string? ModelName);

/// <summary>A model an image server offers: id, name, what it is, the size and steps it draws best at, where it comes from.</summary>
public sealed record ImageModelOptionDto(string Id, string Name, string? Description = null, int? Width = null, int? Height = null, int? Steps = null, string? Link = null);

/// <summary>The image model set up (null: none), and the models recommended for stable-diffusion.cpp, with their files and recipes.
/// <paramref name="ServerManaged"/>: local Soroto starts stable-diffusion.cpp's server itself (null: the page, which cannot).</summary>
public sealed record ImageSetupDto(ImageModelDto? Model, IReadOnlyList<RecommendedImageModelDto> Recommended, string ReleasesUrl,
    bool? ServerManaged = null);

/// <summary>A file of a recommended image model: where it goes under sd-server's model folder, and where to download it.</summary>
public sealed record ImageModelFileDto(string Path, string Url, double SizeGb);

/// <summary>An image model recommended for the portraits: what it is, its files, and the recipe that makes it ready in sd-server.</summary>
public sealed record RecommendedImageModelDto(string Id, string Name, string Description, string License, string Link, double SizeGb, int Steps,
    IReadOnlyList<ImageModelFileDto> Files, string Recipe);

/// <summary>Sets the image model; <paramref name="ApiKey"/> null keeps the saved key; <paramref name="Steps"/> null: the model's own.</summary>
public sealed record ImageModelRequest(string Preset, string? BaseUrl, string? Model = null, string? ApiKey = null, int? Width = null, int? Height = null,
    int? Steps = null, string? Style = null, bool FreeGpu = true);

/// <summary>Asks an image server for its models without saving anything; <paramref name="ApiKey"/> null: the saved one.</summary>
public sealed record ImageModelScanRequest(string Preset, string? BaseUrl, string? ApiKey = null);

/// <summary>What an image server answered: its ready models and the one loaded now, or why it did not answer.</summary>
public sealed record ImageModelScanDto(IReadOnlyList<ImageModelOptionDto> Models, string? Current, string? Problem);
