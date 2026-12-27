namespace Rpg.Contracts;

/// <param name="Summary">One line, e.g. "Dwarf, level 1 Fighter".</param>
/// <param name="Pregenerated">Shipped with the rule system (after the player's own characters), cannot be changed nor deleted.</param>
/// <param name="SuggestedCompanions">
/// Ids of the characters the rule system suggests as this one's companions (Rpg.Game.Rules.ICharacterStore.SuggestedCompanions),
/// offered by the new game form when the party is smaller than the advised one; null or empty: none.
/// </param>
public sealed record CharacterSummaryDto(string Id, string Name, string Summary, bool Pregenerated = false, IReadOnlyList<string>? SuggestedCompanions = null);

/// <summary>A character of the library: its sheet and what can be done with it.</summary>
/// <param name="Answers">The answers it was created with, to go back on a choice; null: not kept (an older character), it is created again from its name.</param>
/// <param name="CanRecreate">Its creation can be done again: a character of the player, in a system with a creation in the interface.</param>
public sealed record CharacterDetailDto(string Id, string Name, string Summary, bool Pregenerated, CharacterViewDto Sheet,
    IReadOnlyList<IReadOnlyList<string>>? Answers, bool CanRecreate);

public sealed record CharacterNameRequest(string? Name);

// ───────────── Character creation ─────────────

/// <param name="Tooltip">What the option is for, shown on demand; null: nothing more to say.</param>
/// <param name="Costs">Numbers paid from a budget: the total cost of each number, from 0 to the highest allowed; null: nothing is paid.</param>
/// <param name="Group">Heading the option is listed under; null: none.</param>
public sealed record CreationOptionDto(string Id, string Label, string? Description, string? Tooltip = null, IReadOnlyList<int>? Costs = null, string? Group = null);

/// <param name="Kind">"text", "choice", "multichoice", "assign" or "numbers" (see Rpg.Game.Rules.CreationInputKind).</param>
/// <param name="Default">Id of the option proposed by default, for a choice; null: none.</param>
/// <param name="Suggestions">Texts proposed as an answer, for a text.</param>
/// <param name="Suggested">The answer the inputs start from, for a multichoice, assign or numbers; null: none.</param>
/// <param name="Budget">The most the numbers may cost together; null: nothing is paid.</param>
public sealed record CreationQuestionDto(
    string Section,
    string Prompt,
    string Kind,
    IReadOnlyList<CreationOptionDto> Options,
    int Count,
    IReadOnlyList<string> Values,
    int Minimum,
    int Maximum,
    string? Help,
    string? Default = null,
    IReadOnlyList<string>? Suggestions = null,
    IReadOnlyList<string>? Suggested = null,
    int? Budget = null);

/// <summary>Next question of the creation (null when complete), or the error on the answer at <see cref="AnswerIndex"/>.</summary>
public sealed record CreationStepDto(int AnswerIndex, CreationQuestionDto? Question, string? Error, CharacterViewDto? Preview,
    IReadOnlyList<AnsweredQuestionDto>? Answered = null);

/// <summary>A question already answered, and its answer in words.</summary>
public sealed record AnsweredQuestionDto(string Section, string Prompt, string Answer);

/// <summary>Every answer given so far, in order; each answer is a list of strings (option ids, text or numbers).</summary>
/// <param name="Portrait">On creation: the portrait drawn meanwhile, kept with the character; null: none.</param>
public sealed record CreationRequest(IReadOnlyList<IReadOnlyList<string>> Answers, PortraitDto? Portrait = null);
