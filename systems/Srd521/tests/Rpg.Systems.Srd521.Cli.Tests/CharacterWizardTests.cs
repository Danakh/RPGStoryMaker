using Rpg.Systems.Srd521.Content;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Core.Dice;

namespace Rpg.Systems.Srd521.Cli.Tests;

public class CharacterWizardTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static (CharacterSheet Sheet, string Transcript) Run(params string[] answers)
    {
        var output = new StringWriter();
        var wizard = new CharacterWizard(Catalog, new StringReader(string.Join('\n', answers) + '\n'), output, new SeededRandomSource(42), Language.French);
        return (wizard.Run("pip"), output.ToString());
    }

    /// <summary>Halfling Rogue (Criminal) with point buy, including a few invalid answers that must be asked again.</summary>
    private static readonly string[] HalflingRogueAnswers =
    [
        "Pip",
        "10", "4",                 // species: invalid, then Halfelin
        "2",                       // background: Criminel
        "2",                       // class: Roublard
        "2",                       // point buy
        "15 15 15 15 8 8",         // over budget
        "8 15 14 12 13 10",        // FOR DEX CON INT SAG CHA
        "8 4",                     // creation languages: Halfelin, Elfique
        "1 1 7 6",                 // rogue skills: duplicate number
        "1 7 6 3",                 // Acrobaties, Perception, Investigation, Tromperie
        "2",                       // Thieves' Cant extra language: Draconique
        "6 4",                     // expertise: Discrétion, Perception
        "2 13",                    // weapon mastery: Dague, Arc court
        "1", "1", "1",             // +2 DEX, +1 CON
        "1", "1",                  // equipment A / A
        "2",                       // pronouns: il
        "2", "",                   // origin: our world, then an empty line for the default way
    ];

    [Fact]
    public void Run_BuildsACompleteCharacter()
    {
        var (sheet, transcript) = Run(HalflingRogueAnswers);

        var evaluation = CharacterEvaluator.Evaluate(sheet, Catalog);
        Assert.True(evaluation.IsComplete, string.Join("\n", evaluation.Errors) + "\n" + transcript);
        var stats = evaluation.Stats!;

        Assert.Equal("Pip", sheet.Name);
        // An empty line took the default: the way this system proposes first.
        Assert.Equal(Rpg.Game.Rules.HeroOriginKind.Reincarnated, sheet.Origin?.Kind);
        Assert.Equal(("halfling", "criminal", "rogue"), (sheet.SpeciesId, sheet.BackgroundId, sheet.ClassId));
        Assert.Equal(new AbilityScores(8, 15, 14, 12, 13, 10), sheet.BaseAbilityScores);
        Assert.Equal(17, stats.Abilities.Dexterity);
        Assert.Equal(7, stats.SkillModifier(Skill.Stealth));
        Assert.Equal(["common", "draconic", "elvish", "halfling", "thieves-cant"], stats.Languages.Order());
        Assert.Equal(["dagger", "shortbow"], stats.WeaponMasteries.Order());
        Assert.Equal(stats.MaxHitPoints, sheet.CurrentHitPoints);
        Assert.Equal(11 + 3, stats.ArmorClass.Total); // leather armor + DEX
        Assert.Equal(Money.Gp(8 + 16), sheet.Purse);
    }

    [Fact]
    public void Run_ReasksInvalidAnswers()
    {
        var (_, transcript) = Run(HalflingRogueAnswers);

        Assert.Contains("entrez un numéro entre 1 et 9", transcript);
        Assert.Contains("points dépensés pour un budget de 27", transcript);
        Assert.Contains("numéros distincts", transcript);
    }

    [Fact]
    public void Run_RollMethod_IsReproducibleWithASeed()
    {
        string[] answers =
        [
            "Elora", "3", "3", "4",       // Elfe, Sage, Magicien
            "3",                          // roll 4d6kh3
            "4", "2", "2", "2", "1",      // highest to lowest: INT, DEX, CON, SAG, FOR (CHA gets the last one)
            "4 3",                        // languages: Elfique, Nain
            "3",                          // lineage: elfe sylvestre
            "1",                          // lineage spellcasting ability: Intelligence
            "2",                          // keen senses: Perception
            "1",                          // Magic Initiate (Wizard) ability: Intelligence
            "2 3",                        // wizard skills: Investigation, Médecine
            "1 2",                        // Magic Initiate cantrips
            "1",                          // Magic Initiate level 1 spell
            "1 2 3",                      // wizard cantrips
            "2 3 4 5 6 7",                // spellbook
            "1 2 3 4",                    // prepared spells
            "2",                          // +1/+1/+1
            "1", "1",                     // equipment A / A
            "1",                          // pronouns: elle
            "",                           // origin: the default, this world
        ];

        var (first, transcript) = Run(answers);
        var second = Run(answers).Sheet;

        var evaluation = CharacterEvaluator.Evaluate(first, Catalog);
        Assert.True(evaluation.IsComplete, string.Join("\n", evaluation.Errors) + "\n" + transcript);
        Assert.Equal(first.BaseAbilityScores, second.BaseAbilityScores);
        Assert.Equal(3, first.AbilityIncreases.Count);
        Assert.Equal(AbilityScores.All.Max(a => first.BaseAbilityScores[a]), first.BaseAbilityScores.Intelligence);
        Assert.Equal(AbilityScores.All.Min(a => first.BaseAbilityScores[a]), first.BaseAbilityScores.Charisma);
        Assert.Equal(35, evaluation.Stats!.Speed);
    }

    [Fact]
    public void Run_EndOfInput_Throws()
    {
        Assert.Throws<LocalizedException>(() => Run("Pip", "4"));
    }
}
