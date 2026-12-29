using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Rpg.AI;
using Rpg.Game.Settings;
using Rpg.Game.Storage;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Images;

/// <summary>Someone to draw.</summary>
/// <param name="Description">Who they are, without game figures (the hero's <see cref="Rules.IPlayerCharacter.Portrait"/>, an NPC's description).</param>
/// <param name="Appearance">What the player wants to see (hair, clothes, mood…); null: the author's choice.</param>
/// <param name="Context">The world they live in, in a line or two; null: none.</param>
public sealed record PortraitSubject(string Name, string Description, string? Appearance = null, string? Context = null);

/// <summary>A drawn portrait and the prompt it was drawn from.</summary>
public sealed record Portrait(GeneratedImage Image, string Prompt);

/// <summary>
/// Portraits of the hero and of the NPCs: the author model turns who they are (in the game's language) into a short English
/// prompt for the image model, which draws it. Nothing of the game changes; the pictures are kept apart from the saves
/// (<see cref="PortraitStore"/>).
/// </summary>
public static partial class Portraits
{
    /// <summary>The look of every portrait, added after the author's prompt.</summary>
    public const string DefaultStyle = "fantasy character portrait, head and shoulders, painterly digital art, detailed face, soft dramatic lighting";

    public const string NegativePrompt = "text, letters, watermark, signature, frame, border, blurry, lowres, deformed, extra limbs, extra fingers, bad anatomy, cropped head";

    /// <summary>Longest appearance or style the player may write (characters).</summary>
    public const int MaxTextLength = 1000;

    /// <summary>Longest prompt kept from the author (characters): image models read about 75 tokens.</summary>
    public const int MaxPromptLength = 500;

    /// <summary>The hero of a game.</summary>
    public static PortraitSubject Hero(GameEngine engine, string? appearance = null) =>
        new(engine.Character.Name, engine.Character.Portrait[engine.Session.Language], Clean(appearance), Context(engine.Session));

    /// <summary>An NPC of a game; null when the game has none of this id the player knows of.</summary>
    public static PortraitSubject? Npc(GameEngine engine, string npcId, string? appearance = null) =>
        engine.Session.World.Npcs.FirstOrDefault(n => n.Id == npcId && n.InGlossary) is { } npc
            ? new(npc.Name, npc.Description, Clean(appearance), Context(engine.Session))
            : null;

    /// <summary>The world of the game in one line (its title and summary).</summary>
    private static string? Context(GameSession session) =>
        session.Setting?.World is { } world ? $"{world.Title[session.Language]}. {world.Summary[session.Language]}" : null;

    public static string? Clean(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null
        : text.Length > MaxTextLength ? throw new LocalizedException("Texte trop long.", "Text too long.")
        : text.Trim();

    /// <summary>The author's request: an English prompt for an image model, without names nor text.</summary>
    public static LlmRequest Prompt(PortraitSubject subject)
    {
        var system = """
            You write prompts for an image generation model (Stable Diffusion, Flux) that paints portraits of the characters of a fantasy roleplaying game.
            - Write ONE prompt in English, at most 60 words: comma-separated phrases, the most important first.
            - Describe what can be seen: species and apparent age, face, hair, build, clothing and gear, expression, a hint of their trade, a simple background that suits them.
            - Follow what the player asks for their appearance; make up the rest so that it fits who they are and their world.
            - Never write their name, any words to be drawn, game figures (levels, hit points) nor anything sexual.
            Answer with the prompt alone, on one line, without quotes nor comment.
            """;
        var lines = new List<string> { $"Name (do not write it in the prompt): {subject.Name}", $"Who they are: {subject.Description}" };
        if (subject.Appearance is { } appearance)
            lines.Add($"The appearance the player asks for: {appearance}");
        if (subject.Context is { } context)
            lines.Add($"Their world: {context}");
        return new LlmRequest([new LlmMessage(LlmRole.System, system), new LlmMessage(LlmRole.User, string.Join("\n", lines))])
        {
            Temperature = 0.8,
            MaxTokens = 2000,
        };
    }

    /// <summary>The prompt in the author's answer: reasoning, fences, quotes and labels dropped, one line, cut short.</summary>
    public static string Read(string answer)
    {
        var text = Think().Replace(answer, "");
        var open = text.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        if (open >= 0)
            text = text[..open];
        text = text.Replace("```", "", StringComparison.Ordinal);
        text = Label().Replace(text.Trim(), "");
        text = Spaces().Replace(text, " ").Trim().Trim('"', '“', '”', '\'', '`').Trim();
        if (text.Length > MaxPromptLength)
        {
            var cut = text.LastIndexOf(',', MaxPromptLength);
            text = text[..(cut > MaxPromptLength / 2 ? cut : MaxPromptLength)].TrimEnd(',', ' ');
        }
        return text;
    }

    /// <summary>A prompt without author (none set up): who they are, as written, which image models read less well outside English.</summary>
    public static string Fallback(PortraitSubject subject) =>
        Read(string.Join(", ", new[] { subject.Appearance, subject.Description }.Where(t => !string.IsNullOrWhiteSpace(t))));

    /// <summary>What the image model is asked: the prompt, then the style.</summary>
    public static ImageRequest Picture(string prompt, string? style, int width = 512, int height = 640) =>
        new($"{prompt}, {(string.IsNullOrWhiteSpace(style) ? DefaultStyle : style.Trim())}", NegativePrompt, width, height);

    /// <summary>
    /// Writes the prompt with <paramref name="author"/> (its own words when no author model is set up), then draws it with
    /// <paramref name="images"/>. Throws <see cref="LlmException"/> when a model fails.
    /// </summary>
    public static async Task<Portrait> DrawAsync(PortraitSubject subject, ILlmProvider author, IImageProvider images, string? style,
        int width = 512, int height = 640, CancellationToken cancellationToken = default)
    {
        var prompt = await WriteAsync(subject, author, cancellationToken);
        var image = await images.GenerateAsync(Picture(prompt, style, width, height), cancellationToken);
        return new Portrait(image, prompt);
    }

    /// <summary>
    /// Several people, each given as soon as they are drawn, in order. Every prompt is written first: with one graphics card, the
    /// author model is unloaded once for the whole series.
    /// </summary>
    public static async IAsyncEnumerable<Portrait> DrawAllAsync(IReadOnlyList<PortraitSubject> subjects, ILlmProvider author, IImageProvider images, string? style,
        int width = 512, int height = 640, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var prompts = new List<string>();
        foreach (var subject in subjects)
            prompts.Add(await WriteAsync(subject, author, cancellationToken));
        int drawn = 0;
        await foreach (var image in images.GenerateAllAsync([.. prompts.Select(p => Picture(p, style, width, height))], cancellationToken))
            yield return new Portrait(image, prompts[drawn++]);
    }

    private static async Task<string> WriteAsync(PortraitSubject subject, ILlmProvider author, CancellationToken cancellationToken)
    {
        string prompt;
        try
        {
            prompt = Read((await author.CompleteAsync(Prompt(subject), cancellationToken)).Content);
        }
        catch (LlmException ex) when (ex.Failure == LlmFailure.NotFound)
        {
            prompt = "";
        }
        if (prompt.Length == 0)
            prompt = Fallback(subject);
        return prompt;
    }

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Think();

    [GeneratedRegex(@"^(prompt|image prompt)\s*:\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Label();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>
/// Where the portraits are kept: collection <c>portraits</c> of a store of their own (the browser copies it apart from the
/// saves, so that a turn never copies the pictures again). Ids: <c>character.&lt;id&gt;</c> for a character of the player,
/// <c>game.&lt;id&gt;.hero</c> and <c>game.&lt;id&gt;.npc.&lt;npc id&gt;</c> for a game, <c>content.&lt;kind&gt;.&lt;id&gt;.npc.&lt;npc id&gt;</c>
/// for the named characters of the player's worlds, campaigns and adventures.
/// </summary>
public sealed class PortraitStore(IDocumentStore store)
{
    public const string Collection = "portraits";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>A portrait as kept: the picture in base64.</summary>
    public sealed record Saved(string MediaType, string Data, string? Prompt, DateTimeOffset Created);

    public static string Character(string characterId) => $"character.{characterId}";

    public static string GameHero(string gameId) => $"game.{gameId}.hero";

    public static string GameNpc(string gameId, string npcId) => $"game.{gameId}.npc.{npcId}";

    public Saved? Read(string id) =>
        DocumentIds.IsValid(id) && store.Read(Collection, id) is { } json ? JsonSerializer.Deserialize<Saved>(json, Json) : null;

    public void Write(string id, GeneratedImage image, string? prompt) =>
        Write(id, new Saved(image.MediaType, Convert.ToBase64String(image.Bytes), prompt, DateTimeOffset.UtcNow));

    public void Write(string id, Saved portrait)
    {
        DocumentIds.Check(id);
        store.Write(Collection, id, JsonSerializer.Serialize(portrait, Json));
    }

    public void Copy(string from, string to)
    {
        if (Read(from) is { } portrait)
            Write(to, portrait);
    }

    public void Delete(string id)
    {
        if (DocumentIds.IsValid(id))
            store.Delete(Collection, id);
    }

    public static string Written(WrittenIn person) => $"{ContentPrefix(person.Kind, person.Content)}{person.Npc}";

    private static string ContentPrefix(ContentKind kind, string content) => $"content.{kind.ToString().ToLowerInvariant()}.{content}.npc.";

    /// <summary>Deletes every portrait of a game.</summary>
    public void DeleteGame(string gameId) => DeleteAll($"game.{gameId}.");

    /// <summary>Deletes the portraits of the characters of a world, a campaign or an adventure.</summary>
    public void DeleteContent(ContentKind kind, string content) => DeleteAll(ContentPrefix(kind, content));

    private void DeleteAll(string prefix)
    {
        foreach (var document in store.List(Collection).Where(d => d.Id.StartsWith(prefix, StringComparison.Ordinal)))
            store.Delete(Collection, document.Id);
    }

    /// <summary>The ids of every portrait kept (to know who has one without reading the pictures).</summary>
    public IReadOnlySet<string> Ids() => store.List(Collection).Select(d => d.Id).ToHashSet(StringComparer.Ordinal);

    /// <summary>The ids of the NPCs of a game that have a portrait.</summary>
    public IReadOnlySet<string> GameNpcs(string gameId)
    {
        var prefix = $"game.{gameId}.npc.";
        return store.List(Collection).Where(d => d.Id.StartsWith(prefix, StringComparison.Ordinal)).Select(d => d.Id[prefix.Length..]).ToHashSet(StringComparer.Ordinal);
    }
}
