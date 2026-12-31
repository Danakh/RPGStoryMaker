namespace Rpg.Contracts;

/// <summary>An open campaign being written step by step.</summary>
/// <param name="Title">Null before its first step.</param>
/// <param name="Next">Id of the first step to write, or to go over again because an earlier one changed; null: ready to be finished.</param>
public sealed record CampaignDraftDto(string Id, string Language, string WorldId, string WorldTitle, string? Title, IReadOnlyList<DraftStepDto> Steps, string? Next);

/// <param name="Id">"concept", "powers", "standings", "goals", "companions", "events" or "quests".</param>
/// <param name="Status">"missing", "done", or "review": an earlier step was written again, and this one no longer agrees with it.</param>
/// <param name="ByModel">The author model wrote it: its content is kept from the player unless they ask for it.</param>
/// <param name="Outline">What the player may read of it without spoiling the game.</param>
/// <param name="Json">Its content; null when it is not written, or when the model wrote it and the player did not ask to see it.</param>
public sealed record DraftStepDto(string Id, string Name, string Description, string Status, bool ByModel, IReadOnlyList<string> Outline, string? Json);

public sealed record NewCampaignDraftRequest(string WorldId, string? Language = null);

/// <param name="Step">Id of the step.</param>
/// <param name="Wish">What the player asks the author model for, or the idea they picked; null or empty: it is free.</param>
/// <param name="Json">The step as the player wrote it; null: the author model writes it.</param>
public sealed record DraftStepRequest(string Step, string? Wish = null, string? Json = null);

/// <param name="Errors">Why the step was refused; empty when it was accepted. What the model got wrong is only counted: it would give the story away.</param>
public sealed record DraftStepResultDto(CampaignDraftDto Draft, bool Accepted, IReadOnlyList<string> Errors);

/// <summary>An idea for a step, to choose from.</summary>
public sealed record StepIdeaDto(string Title, string Pitch);
