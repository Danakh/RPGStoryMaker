using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// The choices a character in play still has to make, as reported by <see cref="CharacterEvaluator"/> (spells, Expertise…
/// of a new level), asked with the questions of <see cref="Srd521CharacterCreator"/>.
/// </summary>
internal sealed class Srd521PendingChoices(Srd521PlayerCharacter character) : ICharacterChoices
{
    private readonly Srd521CharacterCreator _creator = new(new Srd521GameRules(character.Catalog), null);

    public LocalizedText Title => LocalizedText.Create(l => l.Pick($"Niveau {character.Sheet.Level} : choix à faire", $"Level {character.Sheet.Level}: choices to make"));

    public CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers) => _creator.NextChoice(character.Sheet, answers);

    public LocalizedText Apply(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        var before = character.Sheet;
        // Each answer is named by the label of its option in the question it answered (a subclass, a feat, "+2 to one score"…).
        var chosen = answers.SelectMany((answer, index) =>
        {
            var options = _creator.NextChoice(before, answers.Take(index).ToList()).Question?.Options ?? [];
            return answer.Select(id => options.FirstOrDefault(o => o.Id == id)?.Label ?? Name(id));
        }).ToList();
        var sheet = _creator.ResolveChoices(before, answers);
        character.Update(sheet);
        return LocalizedText.Create(l => l.Pick($"Choix du niveau {sheet.Level} : ", $"Level {sheet.Level} choices: ")
            + (chosen.Count > 0 ? string.Join(", ", chosen.Select(c => c[l])) : "—") + ".");
    }

    /// <summary>The name of a chosen option without a question: a spell, a skill, an ability, or its id.</summary>
    private LocalizedText Name(string id) =>
        character.Catalog.Spells.TryGetValue(id, out var spell) ? spell.Name
        : Enum.TryParse<Abilities.Skill>(id, out var skill) ? Text.RulesText.Name(skill)
        : Enum.TryParse<Abilities.Ability>(id, out var ability) ? Text.RulesText.Name(ability)
        : LocalizedText.Invariant(id);
}
