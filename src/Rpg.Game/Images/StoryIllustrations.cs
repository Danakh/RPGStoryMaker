using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Rpg.AI;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Images;

/// <summary>A written story to illustrate.</summary>
/// <param name="Text">The story: a paragraph per line that is not blank.</param>
/// <param name="Count">How many pictures (at most one per paragraph is drawn).</param>
/// <param name="Context">The world and the place, as given to the writer; null: nothing.</param>
public sealed record StoryToIllustrate(Language Language, string? Title, string Text, int Count, IReadOnlyList<StoryPerson> People, string? Context = null);

/// <summary>A moment of a story to draw.</summary>
/// <param name="After">The paragraph the picture goes after, counted from 1.</param>
/// <param name="Caption">A few words in the story's language.</param>
/// <param name="Prompt">What the image model is asked, in English.</param>
public sealed record PlannedIllustration(int After, string Caption, string Prompt);

/// <summary>
/// Illustrations of a told story (<see cref="StoryMaker"/>): once the story is written, the author model reads it again with its
/// paragraphs numbered, chooses the moments worth a picture and where each goes, and writes their prompts; the image model then
/// draws them in the order of the story.
/// </summary>
public static partial class StoryIllustrations
{
    public const int MaxCount = 6;

    /// <summary>Longest story taken (characters): well over <see cref="StoryMaker.MaxWords"/> words.</summary>
    public const int MaxStoryLength = 80_000;

    /// <summary>How much of the context the author is given (its start: the world and the place).</summary>
    private const int ContextLength = 1500;

    private const int MaxCaptionLength = 200;

    /// <summary>The look of every illustration when the player set no style.</summary>
    public const string DefaultStyle = "fantasy book illustration, full scene, painterly digital art, atmospheric lighting";

    public const string NegativePrompt = "text, letters, watermark, signature, frame, border, blurry, lowres, deformed, extra limbs, extra fingers, bad anatomy";

    /// <summary>The paragraphs of a story, as its interface shows them: the lines that are not blank.</summary>
    public static IReadOnlyList<string> Paragraphs(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Checks what is asked; throws <see cref="LocalizedException"/> when it cannot be drawn.</summary>
    public static void Check(StoryToIllustrate story)
    {
        if (story.Count is < 1 or > MaxCount)
            throw new LocalizedException($"Entre 1 et {MaxCount} images.", $"Between 1 and {MaxCount} pictures.");
        if (Paragraphs(story.Text).Count == 0)
            throw new LocalizedException("Il n’y a pas d’histoire à illustrer.", "There is no story to illustrate.");
        if (story.People.Count > StoryMaker.MaxPeople)
            throw new LocalizedException($"{StoryMaker.MaxPeople} personnes au plus.", $"{StoryMaker.MaxPeople} people at most.");
        if (story.Text.Length > MaxStoryLength || story.Title?.Length > StoryMaker.MaxTextLength || story.Context?.Length > StoryMaker.MaxContextLength
            || story.People.Any(p => p.Name.Length > StoryMaker.MaxTextLength || p.Description.Length > StoryMaker.MaxTextLength))
            throw new LocalizedException("Texte trop long.", "Text too long.");
    }

    /// <summary>The author's request: which moments, where, and the English prompt of each. One line per picture: every model can write it.</summary>
    public static LlmRequest Prompt(StoryToIllustrate story)
    {
        var paragraphs = Paragraphs(story.Text);
        var count = Math.Min(story.Count, paragraphs.Count);
        var system = $"""
            You choose the illustrations of a short fantasy story, and write their prompts for an image generation model (Stable Diffusion, Flux).
            The paragraphs of the story are numbered [1], [2]… Choose exactly {count} moment(s) that make good pictures, spread along the story, each in a different paragraph.
            Answer with one line per picture and nothing else, in the order of the story:
            paragraph number | caption | prompt
            - Paragraph number: the paragraph that tells the moment. The picture is shown right after it, so it must show nothing that is told later.
            - Caption: a few words in {(story.Language == Language.French ? "French" : "English")}, the language of the story.
            - Prompt: in English, at most 60 words, comma-separated phrases, the most important first: who is there and what they are doing, then the place, the light, the mood.
            - The image model knows neither the story nor the other pictures: never write a name in a prompt; describe each person by what can be seen (species, apparent age, hair, build, clothing), with the same words in every picture they appear in. Three people at most in a picture.
            - When a person's portrait is given, their looks come from it: take its species, face, hair, build and clothing, in its words, in every picture they appear in; leave out its pose, expression and background. The story wins where it says otherwise (other clothes, a wound).
            - Never ask for words to be drawn, game figures nor anything sexual.
            Example of a line:
            4 | {(story.Language == Language.French ? "Le colporteur au coin du feu" : "The pedlar by the fire")} | old pedlar with a white beard and patched coat telling a tale, young red-haired woman in a grey cloak listening, small campfire, dark pine forest at night, warm glow
            """;
        var user = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(story.Context))
        {
            var context = story.Context.Trim();
            user.Append("## The world\n").Append(context.Length > ContextLength ? context[..ContextLength] + "…" : context).Append("\n\n");
        }
        if (story.People.Count > 0)
        {
            user.Append("## The people\n");
            foreach (var person in story.People)
            {
                user.Append("- ").Append(person.Name.Trim()).Append(": ").Append(person.Description.Trim()).Append('\n');
                if (!string.IsNullOrWhiteSpace(person.Portrait))
                    user.Append("  Portrait: ").Append(Portraits.Read(person.Portrait)).Append('\n');
            }
            user.Append('\n');
        }
        user.Append("## The story\n");
        if (!string.IsNullOrWhiteSpace(story.Title))
            user.Append("# ").Append(story.Title.Trim()).Append('\n');
        for (int i = 0; i < paragraphs.Count; i++)
            user.Append('[').Append(i + 1).Append("] ").Append(paragraphs[i]).Append('\n');
        return new LlmRequest([LlmMessage.System(system), LlmMessage.User(user.ToString())]) { Temperature = 0.7 };
    }

    /// <summary>
    /// The pictures in the author's answer, in the order of the story: lines that are not "number | caption | prompt", paragraphs
    /// that do not exist and a second picture for a paragraph are left out. Throws <see cref="LlmException"/> when none is left.
    /// </summary>
    public static IReadOnlyList<PlannedIllustration> Read(string answer, int paragraphs, int count)
    {
        var plan = new List<PlannedIllustration>();
        foreach (var line in StoryMaker.Visible(answer).Split('\n'))
        {
            // A model may answer with a Markdown table.
            var parts = line.Trim().Trim('|').Split('|', 3, StringSplitOptions.TrimEntries);
            if (parts.Length < 3 || Number().Matches(parts[0]) is not { Count: > 0 } numbers
                || !int.TryParse(numbers[^1].Value, out var after) || after < 1 || after > paragraphs || plan.Any(p => p.After == after))
                continue;
            var prompt = Portraits.Read(parts[2]);
            if (prompt.Length == 0)
                continue;
            var caption = parts[1].Trim('"', '“', '”', '«', '»', '*', ' ', '\u00A0', '\u202F');
            plan.Add(new PlannedIllustration(after, caption.Length > MaxCaptionLength ? caption[..MaxCaptionLength] + "…" : caption, prompt));
        }
        return plan.Count == 0
            ? throw new LlmException("Le modèle n’a pas su choisir les images de l’histoire : réessayez.", "The model could not choose the story's pictures: try again.")
            : [.. plan.Take(count).OrderBy(p => p.After)];
    }

    /// <summary>Has <paramref name="author"/> choose the moments to draw.</summary>
    public static async Task<IReadOnlyList<PlannedIllustration>> PlanAsync(StoryToIllustrate story, ILlmProvider author, CancellationToken cancellationToken = default)
    {
        Check(story);
        var answer = await author.CompleteAsync(Prompt(story), cancellationToken);
        return Read(answer.Content, Paragraphs(story.Text).Count, story.Count);
    }

    /// <summary>Draws the planned pictures one after the other, in landscape (the size set up for the portraits, turned).</summary>
    public static async IAsyncEnumerable<GeneratedImage> DrawAsync(IReadOnlyList<PlannedIllustration> plan, IImageProvider images, string? style,
        int width, int height, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var look = string.IsNullOrWhiteSpace(style) ? DefaultStyle : style.Trim();
        var requests = plan.Select(p => new ImageRequest($"{p.Prompt}, {look}", NegativePrompt, Math.Max(width, height), Math.Min(width, height))).ToList();
        await foreach (var image in images.GenerateAllAsync(requests, cancellationToken))
            yield return image;
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Number();
}
