using Rpg.Systems.Srd521.Content;
using Rpg.Localization;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Checks;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Core.Dice;

namespace Rpg.Systems.Srd521.Cli.Tests;

/// <summary>The same flows as the French tests, in English: prompts, sheet and roll output use the English SRD terms and units.</summary>
public class EnglishTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();

    private static readonly string[] DwarfFighterAnswers =
    [
        "Thorin", "2", "4", "1",          // Dwarf, Soldier, Fighter
        "1",                              // standard array
        "1", "2", "1", "2", "1",          // STR 15, CON 14, DEX 13, WIS 12, INT 10 (CHA 8)
        "3 5",                            // languages: Dwarvish, Giant
        "1",                              // gaming set: dice
        "6 7",                            // Perception, Survival
        "2",                              // Defense
        "19 16 5",                        // greatsword, flail, javelin
        "1", "1", "2",                    // +2 STR, +1 CON
        "1", "1",                         // equipment A / A
        "2",                              // pronouns: he/him
        "1",                              // origin: this world
    ];

    private static (CharacterSheet Sheet, string Transcript) Create()
    {
        var output = new StringWriter();
        var wizard = new CharacterWizard(Catalog, new StringReader(string.Join('\n', DwarfFighterAnswers) + '\n'), output, new SeededRandomSource(1), Language.English);
        return (wizard.Run("thorin"), output.ToString());
    }

    [Fact]
    public void Wizard_AsksInEnglish()
    {
        var (sheet, transcript) = Create();

        Assert.True(CharacterEvaluator.Evaluate(sheet, Catalog).IsComplete, transcript);
        Assert.Contains("Character name >", transcript);
        Assert.Contains("Choose two standard languages", transcript);
        Assert.Contains("Weapon Mastery: choose three kinds of weapons", transcript);
        Assert.Contains("Dwarvish", transcript);
        Assert.DoesNotContain("Choisissez", transcript);
    }

    [Fact]
    public void Sheet_UsesEnglishTermsAndUnits()
    {
        var stats = CharacterEvaluator.Evaluate(Create().Sheet, Catalog).Stats!;

        var text = new SheetFormatter(Language.English).Format(stats, Catalog);

        Assert.Contains("Dwarf Fighter level 1 — Soldier background", text);
        Assert.Contains("Speed 30 ft., Darkvision 120 ft.", text);
        Assert.Contains("AC 17 (Chain Mail 16, Defense 1)", text);
        Assert.Contains("Dwarven Toughness", text);
        Assert.Contains("Greatsword (Graze)", text);
        Assert.Contains("lb.", text);
        Assert.Contains("purse: 18 GP", text);
        Assert.DoesNotContain("|", text); // a LocalizedText printed without choosing a language
    }

    [Fact]
    public void Sheet_UsesFrenchTermsAndUnits()
    {
        var stats = CharacterEvaluator.Evaluate(Create().Sheet, Catalog).Stats!;

        var text = new SheetFormatter(Language.French).Format(stats, Catalog);

        Assert.Contains("Nain Guerrier niveau 1 — historique Soldat", text);
        Assert.Contains("Vitesse 9 m, Vision dans le noir 36 m", text);
        Assert.Contains("CA 17 (Cotte de mailles 16, Défense 1)", text);
        Assert.Contains("Ténacité naine", text);
        Assert.Contains("Épée à deux mains (Écorchure)", text);
        Assert.Contains("kg", text);
        Assert.Contains("bourse : 18 po", text);
        Assert.DoesNotContain("|", text);
    }

    [Fact]
    public void RollResult_UsesEnglishTerms()
    {
        var stats = CharacterEvaluator.Evaluate(Create().Sheet, Catalog).Stats!;
        var result = D20TestResolver.Resolve(stats.BuildTest(D20TestSpec.Check(Abilities.Skill.Stealth, dc: 12)), new SeededRandomSource(3));

        var text = new SheetFormatter(Language.English).Format(result, "Stealth");

        Assert.StartsWith("Stealth [Disadvantage: Chain Mail]: [", text);
        Assert.Contains("+1 Dex", text);
        Assert.Contains("vs DC 12", text);
    }
}
