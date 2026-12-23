using System.Text.Json;
using Rpg.AI;
using Rpg.Game;
using Rpg.Game.Rules;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;
using Rpg.Systems.Srd521.Tests.Combat;
using Rpg.Systems.Srd521.Tests.Game;

namespace Rpg.Systems.Srd521.Tests.Characters;

/// <summary>Gaining a level: XP thresholds, Hit Points, level 2 features and the new choices made in play.</summary>
public class AdvancementTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly Srd521GameRules Rules = new(Catalog);

    private static CharacterStats Stats(CharacterSheet sheet) => CharacterEvaluator.Evaluate(sheet, Catalog).Stats!;

    private static GmAction AwardXp(int amount) => GmAction.Create(Srd521GameRules.AwardXp, new { amount, reason = "test" });

    [Fact]
    public void ReachingTheThreshold_GivesLevel2_WithItsHitPoints()
    {
        var mira = (Srd521PlayerCharacter)Rules.CreateCharacter(SpellActionTests.Mira() with { Experience = 290 });
        Assert.Equal(10, mira.Sheet.CurrentHitPoints);

        var result = Assert.IsType<GmActionApplied>(mira.Apply(AwardXp(20)));

        Assert.Equal(2, mira.Sheet.Level);
        // d8: 5 + CON +2 per level after the first.
        Assert.Equal(17, Stats(mira.Sheet).MaxHitPoints);
        Assert.Equal(17, mira.Sheet.CurrentHitPoints);
        Assert.Contains("Niveau 2 atteint ! +7 PV maximum ; nouvelles aptitudes : Sorts (niveau 2), Conduit divin ; des choix sont à faire", result.Note.French);
        var stats = Stats(mira.Sheet);
        Assert.Equal(3, stats.SpellSlots[0].Maximum);
        Assert.Equal(2, stats.ChannelDivinity!.Maximum);
        Assert.Equal(2, stats.MaxHitDice);
    }

    /// <summary>Each class declares the highest level its content covers: no feature beyond it, and the XP table goes that far.</summary>
    [Fact]
    public void EveryClass_DeclaresALevelCap_ThatItsFeaturesRespect()
    {
        foreach (var @class in Catalog.Classes.Values)
        {
            Assert.InRange(@class.MaxLevel, 1, Advancement.ExperienceThresholds.Count);
            Assert.Equal(@class.MaxLevel, Advancement.LevelCap(@class));
            Assert.All(@class.Features, f => Assert.InRange(f.Level, 1, @class.MaxLevel));
        }
    }

    /// <summary>
    /// A class at its cap is not offered for the next level; with no other class able to take it, advancement stops.
    /// Every SRD class now caps at 20, the character level cap itself, so the rule is checked against an in-memory
    /// catalog whose Fighter stops at level 15 (<see cref="ClassDefinition.MaxLevel"/> is what <see cref="Advancement.LevelCap(ClassDefinition)"/> reads).
    /// </summary>
    [Fact]
    public void MulticlassingCharacter_CannotChooseAClassAtItsCap()
    {
        var original = Catalog.Classes["fighter"];
        var capped = original with { MaxLevel = 15, Features = [.. original.Features.Where(f => f.Level <= 15)] };
        var catalog = new RulesCatalog(Catalog.Items.Values, Catalog.Species.Values, Catalog.Backgrounds.Values,
            Catalog.Classes.Values.Where(c => c.Id != "fighter").Append(capped),
            Catalog.Feats.Values, Catalog.Languages.Values, Catalog.Monsters.Values, Catalog.Spells.Values);

        int cap = Advancement.LevelCap(capped);
        Assert.Equal(15, cap);
        var fighter = Builds.AtLevel(Pregenerated.OfClass("fighter")!, cap, catalog);
        // Single class: stops at the class's cap.
        Assert.Equal(cap, Advancement.Apply(fighter with { Experience = 1000000 }, catalog).Sheet.Level);

        var multi = fighter with { Multiclassing = true, Experience = 1000000 };
        Assert.True(Advancement.CanGainLevel(multi, catalog));
        var (raised, _) = Advancement.Apply(multi, catalog);
        Assert.Equal(cap + 1, raised.Level); // one level, whose class is to be chosen
        var choice = CharacterEvaluator.Evaluate(raised, catalog).PendingChoices[0];
        Assert.Equal(CharacterSheet.ClassChoiceId(cap + 1), choice.ChoiceId);
        Assert.DoesNotContain(choice.Options, o => o.Id == "fighter"); // the class at its cap is not offered
        Assert.NotEmpty(choice.Options);
    }

    [Fact]
    public void Levels_StopAtTheHighestSupportedLevel_AndADownedCharacterStaysDown()
    {
        var (sheet, note) = Advancement.Apply(FightTests.Thorin() with { Experience = 1000000, CurrentHitPoints = 0 }, Catalog);

        Assert.Equal(Advancement.LevelCap(Catalog.Classes["fighter"]), sheet.Level);
        Assert.Equal(0, sheet.CurrentHitPoints);
        Assert.Contains("Fougue, Sens tactique", note!.French);
        Assert.Null(Advancement.Apply(sheet, Catalog).Note);
        var stats = Stats(sheet);
        Assert.Equal(2, stats.ActionSurge!.Maximum); // level 17's Action Surge (two uses), now that the Fighter reaches the cap
        Assert.NotNull(stats.TacticalMindSource);
    }

    [Fact]
    public void Level3Choices_AreNamedByTheirOptionLabels()
    {
        var mira = (Srd521PlayerCharacter)Rules.CreateCharacter(SpellActionTests.Mira() with { Experience = 899 });
        mira.Apply(AwardXp(1)); // level 2 then 3 at once: every new choice is pending
        var choices = mira.PendingChoices!;
        var answers = new List<IReadOnlyList<string>>();
        while (choices.Next(answers).Question is { } question)
            answers.Add([question.Options[0].Id]);

        var note = choices.Apply(answers);

        Assert.Contains("Domaine de la Vie", note.French);
        Assert.DoesNotContain("life-domain", note.French);
    }

    [Fact]
    public void Level2Cleric_PreparesOneMoreSpell_ThroughThePendingChoices()
    {
        var mira = (Srd521PlayerCharacter)Rules.CreateCharacter(SpellActionTests.Mira() with { Experience = 300 });
        Assert.Null(mira.PendingChoices);
        mira.Apply(AwardXp(1));

        var choices = mira.PendingChoices!;
        Assert.Equal("Niveau 2 : choix à faire", choices.Title.French);
        var step = choices.Next([]);
        var question = step.Question!;
        Assert.Equal(CreationInputKind.Choice, question.Kind);
        Assert.DoesNotContain(question.Options, o => o.Id is "cure-wounds" or "bless");
        Assert.Contains(question.Options, o => o.Id == "sanctuary");

        Assert.NotNull(choices.Next([["cure-wounds"]]).Error);
        var note = choices.Apply([["sanctuary"]]);

        Assert.Equal("Choix du niveau 2 : Sanctuaire.", note.French);
        // The level also offers to replace a cantrip: kept as it is.
        Assert.Equal("Niveau 2 : remplacement possible", mira.PendingChoices!.Title.French);
        mira.PendingChoices.Apply([["keep"]]);
        Assert.Null(mira.PendingChoices);
        Assert.Contains(Stats(mira.Sheet).Spells, s => s.Spell.Id == "sanctuary");
    }

    [Fact]
    public void Level2Wizard_ChoosesScholar_TwoSpellbookSpells_ThenOneMorePrepared()
    {
        var elora = (Srd521PlayerCharacter)Rules.CreateCharacter(MagicTests.Elora() with { Experience = 300 });
        elora.Apply(AwardXp(1));

        var answers = new List<IReadOnlyList<string>>();
        var asked = new List<string>();
        for (var step = elora.PendingChoices!.Next(answers); step.Question is { } question; step = elora.PendingChoices!.Next(answers))
        {
            asked.Add(question.Prompt.English);
            answers.Add(question.Options.Take(question.Count).Select(o => o.Id).ToList());
        }
        elora.PendingChoices!.Apply(answers);

        Assert.Equal([
            "Scholar: choose a skill for Expertise",
            "Wizard level 2: add two level 1 spells to your spellbook",
            "Wizard level 2: choose one more spell of your spellbook to prepare",
        ], asked);
        var stats = Stats(elora.Sheet);
        Assert.Null(elora.PendingChoices);
        Assert.Equal(8, stats.Spellbook.Count);
        Assert.Equal(5, stats.Spells.Count(s => s.Spell.Level == 1 && s.Source.English.StartsWith("Spellcasting")));
        Assert.Single(stats.Expertise);
        Assert.Contains(stats.Expertise.Single(), new[] { Skill.Arcana, Skill.History, Skill.Investigation, Skill.Medicine, Skill.Nature, Skill.Religion });
    }

    [Fact]
    public async Task InAGame_TheChoicesAreMadeWithoutTheGm_AndShownInTheHistory()
    {
        var session = GameSession.Create("mira", "Mira", Rules, Rules.CreateCharacter(SpellActionTests.Mira() with { Experience = 290 }), Language.French, 1, "Une chapelle.");
        var provider = new ScriptedProvider([
            JsonSerializer.Serialize(new { narration = "La chapelle.", actions = Array.Empty<object>() }),
            JsonSerializer.Serialize(new { narration = "Vous avez bien agi.", actions = new object[] { new { type = "award_xp", amount = 20, reason = "chapelle sauvée" } } }),
        ]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je bénis la chapelle.");
        Assert.NotNull(engine.Character.PendingChoices);

        var outcome = engine.Choose([["sanctuary"]]);

        Assert.Equal("Choix du niveau 2 : Sanctuaire.", Assert.Single(outcome.Outputs).Text.French);
        Assert.Equal("Niveau 2 : remplacement possible", engine.Character.PendingChoices!.Title.French);
        engine.Choose([["keep"]]);
        Assert.Null(engine.Character.PendingChoices);
        Assert.Contains(GameHistory.Replay(session), o => o.Text.French == "Choix du niveau 2 : Sanctuaire.");
        Assert.Equal(2, provider.Requests.Count);
        Assert.Throws<LocalizedException>(() => engine.Choose([["bless"]]));
        // Saved with the game.
        var reloaded = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(session)), Rules, provider);
        Assert.Null(reloaded.Character.PendingChoices);
        Assert.Contains("Sanctuaire", reloaded.Character.Describe().French);
    }

    [Theory]
    [InlineData(6, "Test de Force (Athlétisme) : [5] +3 For +2 Maîtrise +6 Sens tactique = 16 contre DD 15 → réussite (Sens tactique : 1d10 [6], Second souffle dépensé)", 1)]
    [InlineData(2, "Test de Force (Athlétisme) : [5] +3 For +2 Maîtrise +2 Sens tactique = 12 contre DD 15 → échec (Sens tactique : 1d10 [2], Second souffle conservé)", 0)]
    public void TacticalMind_AddsAD10ToAFailedCheck_ExpendingSecondWindOnlyOnASuccess(int d10, string detail, int expended)
    {
        var thorin = (Srd521PlayerCharacter)Rules.CreateCharacter(Level2Thorin());
        var check = GmAction.Create(Srd521GameRules.RequestCheck, new { test = "Athlétisme", dc = 15, mode = "normal", reason = "escalader" });

        var resolution = thorin.Roll(check, new Core.Dice.ScriptedRandomSource([5, d10]));

        Assert.Equal(detail, resolution.Detail.French);
        Assert.Equal(expended == 1, resolution.Success);
        Assert.Equal(expended, thorin.Sheet.ExpendedUses.GetValueOrDefault(CharacterStats.SecondWindId));
    }

    [Fact]
    public void TacticalMind_IsNotTried_WhenEvenA10WouldFail_OrAtLevel1()
    {
        var check = GmAction.Create(Srd521GameRules.RequestCheck, new { test = "Athlétisme", dc = 25, mode = "normal", reason = "escalader" });
        var thorin = (Srd521PlayerCharacter)Rules.CreateCharacter(Level2Thorin());
        Assert.DoesNotContain("Sens tactique", thorin.Roll(check, new Core.Dice.ScriptedRandomSource([5])).Detail.French);

        var level1 = (Srd521PlayerCharacter)Rules.CreateCharacter(FightTests.Thorin());
        var easier = GmAction.Create(Srd521GameRules.RequestCheck, new { test = "Athlétisme", dc = 15, mode = "normal", reason = "escalader" });
        Assert.DoesNotContain("Sens tactique", level1.Roll(easier, new Core.Dice.ScriptedRandomSource([5])).Detail.French);
    }

    private static CharacterSheet Level2Thorin() => Advancement.Apply(FightTests.Thorin() with { Experience = 300 }, Catalog).Sheet;
}
