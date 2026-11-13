using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Systems.Srd521.Game;

/// <summary>
/// A failed check or saving throw held out of fights (<see cref="Characters.CharacterSheet.HeldRoll"/>, preference "ask"): the
/// player rerolls it with Heroic Inspiration or keeps the failure; confirming the roll then gives the final result.
/// </summary>
internal sealed class Srd521InspirationChoice(Srd521PlayerCharacter character) : ICharacterChoices
{
    public const string Reroll = "reroll";
    public const string Keep = "keep";

    public LocalizedText Title => new("Jet raté : Inspiration héroïque ?", "Failed roll: Heroic Inspiration?");

    public CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        if (answers.Count > 0)
        {
            return answers[0] is [Reroll or Keep]
                ? new CreationStep(1, null, null, null)
                : new CreationStep(0, Question(), new("Choisissez une option.", "Choose an option."), null);
        }
        return new CreationStep(0, Question(), null, null);
    }

    private CreationQuestion Question()
    {
        var held = character.Sheet.HeldRoll!;
        return new CreationQuestion(new("Inspiration héroïque", "Heroic Inspiration"), new($"{held.DetailFr} — relancer le dé ?", $"{held.DetailEn} — reroll the die?"),
            CreationInputKind.Choice)
        {
            Options =
            [
                new(Reroll, new("Relancer (dépense l’Inspiration héroïque)", "Reroll (expends Heroic Inspiration)")),
                new(Keep, new("Garder l’échec (et l’Inspiration)", "Keep the failure (and the Inspiration)")),
            ],
        };
    }

    public LocalizedText Apply(IReadOnlyList<IReadOnlyList<string>> answers)
    {
        if (Next(answers) is { Error: { } error })
            throw new LocalizedException(error);
        bool reroll = answers[0][0] == Reroll;
        character.Update(character.Sheet with { HeldRoll = character.Sheet.HeldRoll! with { Reroll = reroll } });
        return reroll
            ? new("Le dé sera relancé avec l’Inspiration héroïque : confirmez le jet.", "The die will be rerolled with Heroic Inspiration: confirm the roll.")
            : new("L’échec est gardé, l’Inspiration héroïque aussi : confirmez le jet.", "The failure stands, and the Heroic Inspiration is kept: confirm the roll.");
    }
}
