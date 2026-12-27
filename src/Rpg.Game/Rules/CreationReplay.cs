using Rpg.Localization;

namespace Rpg.Game.Rules;

/// <summary>
/// Replays the answers of a creation (<see cref="ICharacterCreator"/>) or of pending choices (<see cref="ICharacterChoices"/>):
/// the system writes its questions in order as plain code, and the replay stops at the first answer missing or refused.
/// </summary>
/// <typeparam name="TSheet">The system's character sheet.</typeparam>
public sealed class CreationReplay<TSheet> where TSheet : class
{
    // Null: the questions are answered without a player (Automatic).
    private readonly IReadOnlyList<IReadOnlyList<string>>? _answers;
    private readonly List<AnsweredQuestion> _answered = [];
    private int _index;

    private CreationReplay(IReadOnlyList<IReadOnlyList<string>>? answers) => _answers = answers;

    /// <summary>Where the creation stands after <paramref name="answers"/>.</summary>
    /// <param name="preview">The character so far as shown to the player; it receives null while there is nothing to show.</param>
    public static CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers, Func<CreationReplay<TSheet>, TSheet> build, Func<TSheet?, CharacterView?> preview)
    {
        var replay = new CreationReplay<TSheet>(answers);
        try
        {
            return new CreationStep(answers.Count, null, null, preview(build(replay))) { Answered = replay._answered };
        }
        catch (AnswerNeeded needed)
        {
            return new CreationStep(needed.Index, needed.Question, needed.Error, preview(needed.Sheet)) { Answered = replay._answered };
        }
    }

    /// <summary>The finished character; throws <see cref="LocalizedException"/> on a refused answer, or <paramref name="unfinished"/> when some are missing.</summary>
    public static TSheet Complete(IReadOnlyList<IReadOnlyList<string>> answers, Func<CreationReplay<TSheet>, TSheet> build, LocalizedText unfinished)
    {
        try
        {
            return build(new(answers));
        }
        catch (AnswerNeeded needed)
        {
            throw new LocalizedException(needed.Error ?? unfinished);
        }
    }

    /// <summary>
    /// The character finished without a player, or null when a question refuses every answer: the picks of
    /// <see cref="AutoPlay.AutoChoices.Answer"/>, but each question is asked once instead of the whole creation being replayed
    /// for each answer (what a character of a high level, with a hundred choices, cannot afford).
    /// </summary>
    public static TSheet? Automatic(Func<CreationReplay<TSheet>, TSheet> build)
    {
        try
        {
            return build(new(null));
        }
        catch (AnswerNeeded)
        {
            return null;
        }
    }

    /// <param name="parse">The value of a valid answer, or null.</param>
    /// <param name="invalid">Message when <paramref name="parse"/> refuses the answer.</param>
    /// <param name="detail">A more precise message set by <paramref name="parse"/>, if any.</param>
    /// <param name="sheet">The character so far, for the preview.</param>
    public TValue Ask<TValue>(CreationQuestion question, Func<IReadOnlyList<string>, TValue?> parse,
        LocalizedText? invalid = null, Func<LocalizedText?>? detail = null, TSheet? sheet = null)
    {
        if (_answers is null)
        {
            for (int attempt = 0; attempt <= AutoPlay.AutoChoices.MaxAttempts(question); attempt++)
                if (parse(AutoPlay.AutoChoices.Pick(question, attempt)) is { } accepted)
                    return accepted;
            throw new AnswerNeeded(_index, question, null, sheet);
        }
        if (_index >= _answers.Count)
            throw new AnswerNeeded(_index, question, null, sheet);
        var value = parse(_answers[_index]);
        if (value is null)
            throw new AnswerNeeded(_index, question, detail?.Invoke() ?? invalid ?? new("Réponse invalide.", "Invalid answer."), sheet);
        _answered.Add(new(question, _answers[_index]));
        _index++;
        return value;
    }

    /// <summary>
    /// The answer to a <see cref="CreationInputKind.Choice"/>, <see cref="CreationInputKind.Text"/> or
    /// <see cref="CreationInputKind.Numbers"/> question, checked against the question itself, then by <paramref name="check"/>
    /// (what is wrong, or null).
    /// </summary>
    public IReadOnlyList<string> Answer(CreationQuestion question, Func<IReadOnlyList<string>, LocalizedText?>? check = null, TSheet? sheet = null)
    {
        LocalizedText? error = null;
        return Ask(question, answer => (error = Mismatch(question, answer) ?? check?.Invoke(answer)) is null ? answer : null, detail: () => error, sheet: sheet);
    }

    /// <summary>Longest free text.</summary>
    public const int MaximumTextLength = 300;

    private static LocalizedText? Mismatch(CreationQuestion question, IReadOnlyList<string> answer) => question.Kind switch
    {
        CreationInputKind.Choice when answer.Count != 1 || question.Options.All(o => o.Id != answer[0]) => new("Choisissez une des propositions.", "Choose one of the options."),
        CreationInputKind.Text when answer.Count != 1 || string.IsNullOrWhiteSpace(answer[0]) || answer[0].Length > MaximumTextLength
            => new($"Un texte est attendu ({MaximumTextLength} caractères au plus).", $"A text is expected ({MaximumTextLength} characters at most)."),
        CreationInputKind.Numbers when answer.Count != question.Options.Count || answer.Any(a => !int.TryParse(a, out int n) || n < question.Minimum || n > question.Maximum)
            => new($"{question.Options.Count} nombres de {question.Minimum} à {question.Maximum}.", $"{question.Options.Count} numbers from {question.Minimum} to {question.Maximum}."),
        CreationInputKind.Numbers when question.Total is { } total && answer.Sum(int.Parse) != total => new($"Le total doit faire {total}.", $"The total must be {total}."),
        CreationInputKind.Numbers when question.Options.Zip(answer).FirstOrDefault(p => p.First.Costs is { } costs && int.Parse(p.Second) >= costs.Count) is { First: { } over }
            => LocalizedText.Create(l => l.Pick($"{over.Label[l]} : {over.Costs!.Count - 1} au plus.", $"{over.Label[l]}: {over.Costs!.Count - 1} at most.")),
        CreationInputKind.Numbers when question.Budget is { } budget && question.Options.Zip(answer).Sum(p => p.First.Costs?[int.Parse(p.Second)] ?? 0) is var spent && spent > budget
            => new($"{spent} points dépensés pour {budget}.", $"{spent} points spent out of {budget}."),
        _ => null,
    };

    /// <summary>The answer at <see cref="Index"/> is missing, or was refused (<see cref="Error"/>).</summary>
    private sealed class AnswerNeeded(int index, CreationQuestion question, LocalizedText? error, TSheet? sheet) : Exception
    {
        public int Index { get; } = index;
        public CreationQuestion Question { get; } = question;
        public LocalizedText? Error { get; } = error;
        public TSheet? Sheet { get; } = sheet;
    }
}
