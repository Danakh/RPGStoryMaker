using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.AutoPlay;

/// <summary>An input chosen by an automatic player, and where it comes from (<see cref="AutoPlayInputSource"/>).</summary>
public sealed record AutoPlayerInput(string Text, string Source);

/// <summary>Where an automatic player's input comes from.</summary>
public static class AutoPlayInputSource
{
    /// <summary>What the GM left for later in the previous input (<see cref="GameSession.Remaining"/>).</summary>
    public const string Remaining = "remaining";
    /// <summary>One of the GM's suggestions (<see cref="GameSession.Suggestions"/>).</summary>
    public const string Suggestion = "suggestion";
    /// <summary>A generic input when the GM offered nothing.</summary>
    public const string Fallback = "fallback";
}

/// <summary>
/// How an automatic player decides (<see cref="AutoPlayer"/>): what to say to the GM when free to act, and how to answer the
/// character's pending choices. Rolls and encounters are handled by the runner itself.
/// </summary>
public interface IAutoPlayerPolicy
{
    /// <summary>The next input to the GM; called only when the player may act (<see cref="GameEngine.AwaitsPlayer"/>).</summary>
    Task<AutoPlayerInput> ChooseInputAsync(GameEngine engine, CancellationToken cancellationToken = default);

    /// <summary>Complete answers to the character's pending choices (a new level…), or null when none could be found.</summary>
    IReadOnlyList<IReadOnlyList<string>>? AnswerChoices(GameEngine engine, ICharacterChoices choices);
}

/// <summary>
/// Follows the GM: what it left for later first (unless it was just sent and left again), else one of its suggestions (the
/// first, or with <paramref name="vary"/> one picked from the seed and the turn), else a generic input. Pending choices take
/// the first valid option of each question (rotated from the seed with <paramref name="vary"/>). Deterministic: the same
/// game state and seed give the same decisions, across resumed runs.
/// </summary>
public sealed class SuggestionPolicy(ulong seed, bool vary = false) : IAutoPlayerPolicy
{
    public Task<AutoPlayerInput> ChooseInputAsync(GameEngine engine, CancellationToken cancellationToken = default)
    {
        var session = engine.Session;
        var last = session.Log.OfType<PlayerActed>().LastOrDefault()?.Text;
        var remaining = session.Remaining.FirstOrDefault(r => last is null || TextKeys.Normalize(r) != TextKeys.Normalize(last));
        if (remaining is not null)
            return Task.FromResult(new AutoPlayerInput(remaining, AutoPlayInputSource.Remaining));
        if (session.Suggestions.Count > 0)
        {
            int index = vary ? (int)(Mix(seed, (ulong)session.Turn) % (ulong)session.Suggestions.Count) : 0;
            return Task.FromResult(new AutoPlayerInput(session.Suggestions[index], AutoPlayInputSource.Suggestion));
        }
        return Task.FromResult(new AutoPlayerInput(FallbackInput(session.Language), AutoPlayInputSource.Fallback));
    }

    public IReadOnlyList<IReadOnlyList<string>>? AnswerChoices(GameEngine engine, ICharacterChoices choices) =>
        AutoChoices.Answer(choices.Next, vary ? (int)(Mix(seed, (ulong)engine.Session.Turn + 7919) % 997) : 0);

    /// <summary>The input sent when the GM offers nothing.</summary>
    public static string FallbackInput(Language language) =>
        language.Pick("Je continue d'avancer vers mon objectif.", "I keep moving toward my goal.");

    /// <summary>SplitMix64 of the seed and a counter: a well spread number, the same for the same pair.</summary>
    private static ulong Mix(ulong seed, ulong counter)
    {
        ulong z = seed + (counter + 1) * 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}

/// <summary>Answers creation-like questions (<see cref="CreationStep"/>) without a player.</summary>
public static class AutoChoices
{
    /// <summary>
    /// Answers every question: the first option (rotated by <paramref name="offset"/>), and when the rule system refuses an answer,
    /// the next one. Assign questions place the values on the options in order; Numbers questions start at the minimum.
    /// Returns null when no accepted answers were found.
    /// </summary>
    /// <param name="next">The questions (<see cref="ICharacterChoices.Next"/>, <see cref="ICharacterCreator.Next"/>).</param>
    public static List<IReadOnlyList<string>>? Answer(Func<IReadOnlyList<IReadOnlyList<string>>, CreationStep> next, int offset = 0, int maxSteps = 500)
    {
        var answers = new List<IReadOnlyList<string>>();
        var attempts = new Dictionary<int, int>();
        for (int guard = 0; guard < maxSteps; guard++)
        {
            var step = next(answers);
            if (step.AnswerIndex < answers.Count)
                answers.RemoveRange(step.AnswerIndex, answers.Count - step.AnswerIndex);
            int index = answers.Count;
            if (step.Error is not null)
            {
                attempts[index] = attempts.GetValueOrDefault(index) + 1;
                foreach (var later in attempts.Keys.Where(k => k > index).ToList())
                    attempts.Remove(later);
            }
            if (step.Question is not { } question)
                return step.Error is null ? answers : null;
            int attempt = attempts.GetValueOrDefault(index);
            if (attempt > Math.Max(question.Options.Count, question.Maximum - question.Minimum + 1) + 1)
                return null;
            answers.Add(Pick(question, attempt + offset));
        }
        return null;
    }

    private static IReadOnlyList<string> Pick(CreationQuestion question, int n)
    {
        var options = question.Options;
        List<CreationOption> Rotated() => options.Count == 0 ? [] : [.. options.Skip(n % options.Count), .. options.Take(n % options.Count)];
        return question.Kind switch
        {
            CreationInputKind.Choice when options.Count > 0 => [options[n % options.Count].Id],
            CreationInputKind.MultiChoice => [.. Rotated().Take(question.Count).Select(o => o.Id)],
            CreationInputKind.Assign => [.. Rotated().Take(question.Values.Count).Select(o => o.Id)],
            CreationInputKind.Numbers => [.. options.Select(_ => Math.Clamp(question.Minimum + n, question.Minimum, Math.Max(question.Minimum, question.Maximum)).ToString(System.Globalization.CultureInfo.InvariantCulture))],
            _ => ["Auto"],
        };
    }
}
