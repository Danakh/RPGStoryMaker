using System.Text;

namespace Rpg.Game.GameMaster;

/// <summary>
/// A GM system prompt in parts, in order: a part with a section name (<see cref="PromptBudget"/>) may be left out when the prompt
/// does not fit the model's context; the others always stay.
/// </summary>
public sealed class PromptParts
{
    private readonly List<(string? Section, string Text)> _parts = [];

    public void Add(string text, string? section = null)
    {
        if (text.Length > 0)
            _parts.Add((section, text));
    }

    public void Add(PromptParts other) => _parts.AddRange(other._parts);

    /// <summary>The sections present.</summary>
    public IEnumerable<string> Sections => _parts.Select(p => p.Section).OfType<string>().Distinct(StringComparer.Ordinal);

    /// <summary>The text without the sections <paramref name="without"/>.</summary>
    public string Text(IReadOnlyCollection<string>? without = null)
    {
        var sb = new StringBuilder();
        foreach (var (section, text) in _parts)
            if (section is null || without is null || !without.Contains(section))
                sb.Append(text);
        return sb.ToString();
    }

    public int Length(IReadOnlyCollection<string>? without = null) =>
        _parts.Where(p => p.Section is null || without is null || !without.Contains(p.Section)).Sum(p => p.Text.Length);

    public override string ToString() => Text();
}

/// <summary>
/// Keeps the GM's prompt within the model's context (a local model loaded with 24k tokens; LM Studio silently cut the start of
/// longer prompts): the size is estimated in characters per token, measured on the server's answers
/// (<see cref="AI.LlmUsage.PromptTokens"/>), and the least useful sections are left out first (<see cref="CutOrder"/>).
/// A prompt the server read much shorter than it was sent was cut by the server (<see cref="Observe"/>).
/// </summary>
public sealed class PromptBudget
{
    /// <summary>Past scenes recalled because they name the current subjects (<see cref="Story.StoryMemory.Recall"/>).</summary>
    public const string Memories = "memories";
    /// <summary>The world's names listed without details: places and NPCs elsewhere, closed quests, facts on distant subjects.</summary>
    public const string Distant = "distant";
    /// <summary>The chronicle and the summaries of the past chapters.</summary>
    public const string Chronicle = "chronicle";
    /// <summary>The oldest exchanges of the current scene (the latest ones always stay).</summary>
    public const string Transcript = "transcript";
    /// <summary>The digest and the scene summaries of the current chapter.</summary>
    public const string Scenes = "scenes";

    /// <summary>The sections left out, least useful first.</summary>
    public static IReadOnlyList<string> CutOrder { get; } = [Memories, Distant, Chronicle, Transcript, Scenes];

    /// <summary>Exchanges of the current scene always kept, whatever the budget.</summary>
    public const int MinTranscriptEntries = 4;

    /// <summary>A safe guess before the first measure: French text and JSON run between 3 and 4 characters per token.</summary>
    public const double DefaultCharactersPerToken = 3.0;

    /// <summary>Beyond this many characters per token, the server did not read the whole prompt (no tokenizer packs that much).</summary>
    public const double MaxCharactersPerToken = 6.0;

    /// <summary>Part of the context left for the prompt once the answer's tokens are set aside (the estimate is not exact).</summary>
    public const double Margin = 0.9;

    /// <param name="contextTokens">The model's context; null: unknown, nothing is cut until the server shows it cut a prompt.</param>
    public PromptBudget(int? contextTokens, int answerTokens)
    {
        ContextTokens = contextTokens;
        AnswerTokens = answerTokens;
    }

    public int? ContextTokens { get; private set; }

    public int AnswerTokens { get; }

    public double CharactersPerToken { get; private set; } = DefaultCharactersPerToken;

    /// <summary>The characters a prompt may hold; null when the context is unknown.</summary>
    public int? Characters => ContextTokens is { } context
        ? (int)(Math.Max(context / 4, (context - AnswerTokens) * Margin) * CharactersPerToken)
        : null;

    /// <summary>The estimated tokens of a prompt of <paramref name="characters"/> characters.</summary>
    public int Tokens(int characters) => (int)Math.Ceiling(characters / CharactersPerToken);

    /// <summary>
    /// Takes the server's count of a prompt's tokens: measures the characters per token, or finds the prompt was cut (read much
    /// shorter than sent, or filling the whole context). A cut prompt with an unknown context sets the context to what the server
    /// read plus the answer, so that the next prompts fit.
    /// </summary>
    /// <returns>True when the server cut the prompt.</returns>
    public bool Observe(int characters, int promptTokens)
    {
        if (promptTokens <= 0 || characters <= 0)
            return false;
        var ratio = (double)characters / promptTokens;
        bool truncated = ratio > MaxCharactersPerToken || ContextTokens is { } context && promptTokens >= context * 0.98;
        if (truncated)
        {
            if (ContextTokens is null)
                ContextTokens = promptTokens + AnswerTokens;
            else
                // Cut although it was estimated to fit: the text runs fewer characters per token than measured.
                CharactersPerToken = Math.Max(1.5, CharactersPerToken * 0.8);
            return true;
        }
        // Short prompts (a correction alone, a narration) say little of the whole prompt's ratio.
        if (characters >= 2000)
            CharactersPerToken = Math.Clamp(ratio, 1.5, MaxCharactersPerToken);
        return false;
    }
}
