namespace Rpg.Game.Rules;

/// <summary>
/// A required field of the GM's answer provided by a rule system, after the narration and the actions (the model sums up
/// what it has just narrated): small models forget optional actions, not a field imposed by the JSON schema. The model
/// picks one of the values; the engine applies the matching action unless the answer already contains an action of that type.
/// </summary>
/// <param name="Name">Property name in the answer (e.g. "rest"); must not clash with the engine's own fields.</param>
/// <param name="Instruction">How to fill the field, in the game's language, appended to the GM's reminder.</param>
/// <param name="Choices">Allowed values in the game's language, usually "none" (no action) first.</param>
public sealed record GmDecision(string Name, string Instruction, IReadOnlyList<GmDecisionChoice> Choices)
{
    /// <summary>The choice named <paramref name="value"/> (case and accents ignored), or null.</summary>
    public GmDecisionChoice? Find(string? value) =>
        value is null ? null : Choices.FirstOrDefault(c => World.WorldState.SameName(c.Value, value));
}

/// <summary>A value of a <see cref="GmDecision"/> and the action it stands for (null: nothing to do).</summary>
public sealed record GmDecisionChoice(string Value, GmAction? Action);
