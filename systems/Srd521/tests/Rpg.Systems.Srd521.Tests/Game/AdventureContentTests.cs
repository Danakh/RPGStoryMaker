using Rpg.AI;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Combat;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>The adventures shipped with the SRD system, and the demo scenario of the first one.</summary>
public class AdventureContentTests
{
    private static readonly Srd521GameRules Rules = Srd521GameRules.Instance;

    [Fact]
    public void ShippedAdventures_AreValid()
    {
        Assert.Contains(Rules.Adventures, a => a.Id == "willowford-shrine");
        foreach (var adventure in Rules.Adventures)
            Assert.Empty(adventure.Validate(Rules));
    }

    /// <summary>A lone character of the adventure's level must survive every planned fight: at most the High XP budget.</summary>
    [Fact]
    public void Encounters_FitTheBudgetOfALoneCharacter()
    {
        foreach (var adventure in Rules.Adventures)
        {
            foreach (var scene in adventure.Scenes)
            {
                foreach (var encounter in scene.Encounters)
                {
                    var monsters = encounter.Foes.SelectMany(f => Enumerable.Repeat(Rules.Catalog.Monsters[f.Creature], f.Count));
                    var difficulty = EncounterDifficulty.Evaluate([adventure.Level], monsters);
                    Assert.True(difficulty.Level <= EncounterDifficultyLevel.High, $"{adventure.Id}/{scene.Id}: {difficulty.Describe().English}");
                }
            }
        }
    }

    [Theory]
    [InlineData(Language.French, "1 × Loup (50 PX) : start_combat monster « Loup », count 1, distance « proche »")]
    [InlineData(Language.English, "1 × Wolf (50 XP): start_combat monster \"Wolf\", count 1, distance \"near\"")]
    public void EveryScene_RendersInTheGameLanguage(Language language, string wolf)
    {
        var adventure = Rules.Adventures.Single(a => a.Id == "willowford-shrine");
        var character = Rules.CreateCharacter(Pip());
        var session = GameSession.Create("g", "G", Rules, character, language, seed: 1, adventure: adventure);
        var engine = new GameEngine(session, Rules, new ScriptedProvider([]));

        foreach (var scene in adventure.Scenes)
        {
            session.Adventure!.SceneId = scene.Id;
            var prompt = AdventureActions.Prompt(adventure, session.Adventure, Rules, language);
            Assert.DoesNotContain(" | ", prompt); // a LocalizedText printed without choosing a language
            Assert.Contains(prompt.TrimEnd(), GmPrompts.System(session, Rules, character, engine.Actions, adventure));
            Assert.Contains(scene.Notes[language], prompt);
            if (scene.Id == "forest")
                Assert.Contains(wolf, prompt);
        }
        // The next_scene enum lists the scene titles in the game language.
        var next = engine.Actions.Single(a => a.Type == AdventureActions.NextScene);
        Assert.Contains(adventure.Scenes[1].Title[language], next.Parameters[0].Schema.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    /// <summary>The demo scenario of the first adventure, played end to end without a model.</summary>
    [Fact]
    public async Task DemoScenario_FollowsTheAdventureToItsEnd()
    {
        var script = ScenarioScript.Load(Path.Combine(RepositoryRoot(), "systems", "Srd521", "scenarios", "sanctuaire-fr.json"));
        var adventure = Rules.Adventures.Single(a => a.Id == script.Adventure);
        var session = GameSession.Create("sanctuaire", "Le sanctuaire", Rules, Rules.CreateCharacter(Pip()), Language.French, seed: 4, script.Premise, adventure);
        var provider = script.CreateProvider();
        var engine = new GameEngine(session, Rules, provider);

        await engine.StartAsync();
        foreach (var input in script.Player)
        {
            await engine.PlayAsync(input);
            while (engine.Session.PendingRolls.Count > 0)
                await engine.RollAsync();
        }

        Assert.Equal(0, provider.RemainingResponses);
        Assert.Empty(session.Log.OfType<GmAnswerRejected>());
        Assert.Empty(session.Log.OfType<ActionRejected>());
        Assert.Equal(["inn", "forest", "ruins", "return"], session.Adventure!.Visited);
        Assert.True(session.Adventure.Completed);
        Assert.Equal(3, session.Log.OfType<RollResolved>().Count(r => r.Success == true)); // seed 4: every roll succeeds, as narrated

        var pip = (Srd521PlayerCharacter)engine.Character;
        Assert.Equal(175, pip.Sheet.Experience);
        Assert.Equal(Pip().Purse + Money.Gp(25), pip.Sheet.Purse);
        Assert.Contains(pip.Sheet.StoryItems, i => i.Name == "Calice d'argent");
        Assert.Equal(QuestStatus.Completed, Assert.Single(session.World.Quests).Status);
        Assert.Equal("Auberge du Saule Penché", session.World.CurrentLocation?.Name);

        // One story scene per adventure scene, then a new chapter.
        Assert.Equal(["L'auberge du Saule Penché", "Le sentier des Ronces", "Les ruines du sanctuaire", "Le sanctuaire du Gué-aux-Saules"],
            session.Story.Chapters[0].Scenes.Select(s => s.Title));
        Assert.Equal(2, session.Story.Chapters.Count);
    }

    /// <summary>Halfling Rogue (Criminal).</summary>
    private static CharacterSheet Pip()
    {
        var catalog = Rules.Catalog;
        var sheet = new CharacterSheet
        {
            Id = "pip",
            Name = "Pip",
            SpeciesId = "halfling",
            BackgroundId = "criminal",
            ClassId = "rogue",
            BaseAbilityScores = new AbilityScores(Strength: 8, Dexterity: 15, Constitution: 14, Intelligence: 12, Wisdom: 13, Charisma: 10),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Dexterity] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["halfling", "elvish"],
                ["class.rogue.skills"] = ["Acrobatics", "Perception", "Investigation", "Deception"],
                ["class.rogue.expertise"] = ["Stealth", "Perception"],
                ["class.rogue.language"] = ["draconic"],
                ["class.rogue.weaponMastery"] = ["dagger", "shortbow"],
            },
        };
        return CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, catalog, "A", "A"), catalog);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Rpg.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
