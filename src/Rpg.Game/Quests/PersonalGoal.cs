namespace Rpg.Game.Quests;

/// <summary>
/// The goal a quest answers when the player set it for their own character ("find my brother"): nobody asks for it nor pays for
/// it. The player reads it, corrects it or confirms it before the quest is written (<see cref="QuestState.Goal"/>).
/// </summary>
/// <param name="Wish">What the player wants, in a few words.</param>
/// <param name="Lead">What the character has to begin with, where they are.</param>
/// <param name="Assumes">What the quest takes for granted about the character, their past and their family, that the player had not said: theirs to confirm.</param>
/// <param name="FirstStep">The wish is too large for one quest: this one is a first step towards it.</param>
public sealed record PersonalGoal(string Wish, string Lead, IReadOnlyList<string> Assumes, bool FirstStep);
