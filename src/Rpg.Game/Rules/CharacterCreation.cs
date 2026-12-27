using Rpg.Localization;

namespace Rpg.Game.Rules;

// Character creation for graphical interfaces, as a sequence of questions. Stateless: the client keeps the answers
// given so far and sends them all; the rule system replays them and returns the next question, or the error on an answer.

public enum CreationInputKind
{
    /// <summary>Free text (e.g. the name). Answer: one string.</summary>
    Text,
    /// <summary>One option. Answer: its id.</summary>
    Choice,
    /// <summary><see cref="CreationQuestion.Count"/> distinct options. Answer: their ids.</summary>
    MultiChoice,
    /// <summary>Place each of <see cref="CreationQuestion.Values"/> on a distinct option (slot). Answer: the slot ids, in the order of the values.</summary>
    Assign,
    /// <summary>One integer per option (slot), between <see cref="CreationQuestion.Minimum"/> and <see cref="CreationQuestion.Maximum"/>. Answer: the numbers, in the order of the options.</summary>
    Numbers,
}

public sealed record CreationOption(string Id, LocalizedText Label, LocalizedText? Description = null)
{
    /// <summary>What the option is for, for a player who does not know the rules: shown on demand, unlike <see cref="Description"/>.</summary>
    public LocalizedText? Tooltip { get; init; }

    /// <summary>
    /// <see cref="CreationInputKind.Numbers"/> paid from a <see cref="CreationQuestion.Budget"/>: the total cost of each number, from 0
    /// to the highest allowed for this option. Null: numbers are not bought.
    /// </summary>
    public IReadOnlyList<int>? Costs { get; init; }

    /// <summary>The heading the option is listed under, with its neighbors of the same group; null: none.</summary>
    public LocalizedText? Group { get; init; }
}

/// <param name="Section">Step of the creation, e.g. "Class".</param>
public sealed record CreationQuestion(LocalizedText Section, LocalizedText Prompt, CreationInputKind Kind)
{
    public IReadOnlyList<CreationOption> Options { get; init; } = [];

    /// <summary>Number of options to pick (<see cref="CreationInputKind.MultiChoice"/>).</summary>
    public int Count { get; init; } = 1;

    /// <summary>Id of the option proposed by default (<see cref="CreationInputKind.Choice"/>), shown as such; null: none.</summary>
    public string? Default { get; init; }

    /// <summary>Answers proposed to a <see cref="CreationInputKind.Text"/>: the player takes one, changes it or writes their own.</summary>
    public IReadOnlyList<LocalizedText> Suggestions { get; init; } = [];

    /// <summary>
    /// A sensible answer to a <see cref="CreationInputKind.MultiChoice"/>, <see cref="CreationInputKind.Assign"/> or
    /// <see cref="CreationInputKind.Numbers"/>, in the form of its answer: the inputs start from it. Null: none.
    /// </summary>
    public IReadOnlyList<string>? Suggested { get; init; }

    /// <summary>Values to place (<see cref="CreationInputKind.Assign"/>).</summary>
    public IReadOnlyList<string> Values { get; init; } = [];

    public int Minimum { get; init; }

    public int Maximum { get; init; }

    /// <summary>What the numbers must add up to (<see cref="CreationInputKind.Numbers"/>); null: the system checks them its own way.</summary>
    public int? Total { get; init; }

    /// <summary>The most the numbers may cost together (<see cref="CreationOption.Costs"/>); null: nothing is paid.</summary>
    public int? Budget { get; init; }

    /// <summary>Advice or context (rolled dice, current scores…).</summary>
    public LocalizedText? Help { get; init; }
}

/// <summary>
/// Where the creation stands after replaying the answers. When <see cref="Question"/> is null the character is complete
/// and can be created. Otherwise the client keeps the first <see cref="AnswerIndex"/> answers and asks <see cref="Question"/>.
/// </summary>
/// <param name="Error">Why the answer at <see cref="AnswerIndex"/> was refused.</param>
/// <param name="Preview">The character as it stands, when it can already be shown.</param>
public sealed record CreationStep(int AnswerIndex, CreationQuestion? Question, LocalizedText? Error, CharacterView? Preview)
{
    /// <summary>The questions answered so far with their accepted answers, in order, to show them and go back to one.</summary>
    public IReadOnlyList<AnsweredQuestion> Answered { get; init; } = [];
}

/// <summary>A question of a creation and the answer it was given.</summary>
public sealed record AnsweredQuestion(CreationQuestion Question, IReadOnlyList<string> Answer)
{
    /// <summary>The answer in words: the options chosen, the scores placed.</summary>
    public LocalizedText Text => LocalizedText.Create(l => string.Join(", ", Question.Kind switch
    {
        CreationInputKind.Assign => Answer.Select((slot, i) => $"{Label(slot)[l]} {Question.Values.ElementAtOrDefault(i)}"),
        CreationInputKind.Numbers => Answer.Select((number, i) => $"{Question.Options.ElementAtOrDefault(i)?.Label[l]} {number}"),
        CreationInputKind.Text => Answer,
        _ => Answer.Select(a => Label(a)[l]),
    }));

    /// <summary>An option may carry a value after a colon (the seed of a roll), another one each time it is asked.</summary>
    private LocalizedText Label(string id) =>
        (Question.Options.FirstOrDefault(o => o.Id == id)
            ?? Question.Options.FirstOrDefault(o => id.Contains(':') && o.Id.Contains(':') && o.Id.Split(':')[0] == id.Split(':')[0]))?.Label
        ?? LocalizedText.Invariant(id);
}

/// <summary>
/// Choices a character in play still has to make (<see cref="IPlayerCharacter.PendingChoices"/>), as a sequence of creation
/// questions: stateless like <see cref="ICharacterCreator"/>, the client sends every answer each time.
/// </summary>
public interface ICharacterChoices
{
    /// <summary>What the choices are for, e.g. "Level 2".</summary>
    LocalizedText Title { get; }

    /// <summary>The player may make them whenever they like, or never: nothing waits for them (a Character Reset). Not offered during an encounter.</summary>
    bool Optional => false;

    CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers);

    /// <summary>Applies complete answers to the character; returns what changed. Throws <see cref="LocalizedException"/> otherwise.</summary>
    LocalizedText Apply(IReadOnlyList<IReadOnlyList<string>> answers);
}

/// <summary>Creates characters of a rule system and saves them to its character store.</summary>
public interface ICharacterCreator
{
    CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers);

    /// <summary>Creates and saves the character. Throws <see cref="LocalizedException"/> if the answers are incomplete or invalid.</summary>
    CharacterSummary Create(IReadOnlyList<IReadOnlyList<string>> answers);

    /// <summary>
    /// Creates the character again in the place of the player's character <paramref name="id"/>, which keeps its id. Throws
    /// <see cref="LocalizedException"/> as <see cref="Create"/> does, and for a character that is not the player's.
    /// </summary>
    CharacterSummary Replace(string id, IReadOnlyList<IReadOnlyList<string>> answers);
}
