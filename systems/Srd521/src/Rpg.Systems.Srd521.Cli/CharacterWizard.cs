using Rpg.Cli.Abstractions;
using Rpg.Core.Dice;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Cli;

/// <summary>
/// Interactive character creation in the console: the steps of <see cref="Srd521CharacterCreator"/> (the same as the web
/// wizard), asked by <see cref="ConsoleCreationWizard"/>. Reads answers line by line, so it can be scripted by piping input.
/// </summary>
/// <param name="random">Gives the seed of a random generation of the ability scores (reproducible with --seed).</param>
public sealed class CharacterWizard(RulesCatalog catalog, TextReader input, TextWriter output, IRandomSource random, Language language)
{
    /// <summary>The answers given to <see cref="Run"/>, kept with the character (<see cref="CharacterRepository"/>).</summary>
    public IReadOnlyList<IReadOnlyList<string>> Answers { get; private set; } = [];

    public CharacterSheet Run(string id)
    {
        var creator = new Srd521CharacterCreator(new Srd521GameRules(catalog), null, () => random.NextInt(1, int.MaxValue));
        Answers = new ConsoleCreationWizard(input, output, language).Run(creator.Next);
        return creator.Build(Answers) with { Id = id };
    }
}
