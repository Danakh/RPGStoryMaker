using System.Text.Json;
using Rpg.AI;
using Rpg.Core.Dice;
using Rpg.Game;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Content;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

public class Srd521GameTests
{
    private static readonly RulesCatalog Catalog = ContentLoader.LoadSrd();
    private static readonly Srd521GameRules Rules = new(Catalog);

    /// <summary>Halfling Rogue (Criminal) with Perception expertise (WIS 13): Perception +5.</summary>
    private static CharacterSheet Pip()
    {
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
        sheet = CharacterCreation.ApplyStartingEquipment(sheet, Catalog, "A", "A");
        return CharacterCreation.WithFullHitPoints(sheet, Catalog);
    }

    private static Srd521PlayerCharacter Character() => (Srd521PlayerCharacter)Rules.CreateCharacter(Pip());

    private static GmAction Action(string type, object arguments) => GmAction.Create(type, arguments);

    [Fact]
    public void ACheckThatIsAnAttack_IsRefused_NotOneNamingAFighter()
    {
        var pip = Character();
        GmAction Check(string reason) => Action("request_check", new { test = "Discrétion", dc = 12, mode = "normal", reason });
        Assert.NotNull(pip.Validate(Check("Frapper le gobelin endormi")));
        Assert.NotNull(pip.Validate(Check("Tirer sur le loup depuis les ronces")));
        // Claude Haiku, 2026-11-21: a Stealth check past "the goblin fighter" (combattant) was refused three times.
        Assert.Null(pip.Validate(Check("Passer près de l'ogre endormi, sous les yeux du combattant gobelin")));
        Assert.Null(pip.Validate(Check("Slip past the goblin fighters at the gate")));
    }

    [Fact]
    public void AnImprovisedFight_BeyondTheHighBudget_IsRefused_UnlessPlanned()
    {
        var pip = Character(); // level 1: High budget 100 XP
        Assert.Null(pip.Validate(Action("start_combat", new { monster = "Loup", count = 2, distance = "proche" }))); // 100 XP
        var error = pip.Validate(Action("start_combat", new { monster = "Capitaine hobgobelin", count = 1, distance = "proche" }));
        Assert.Contains("combat trop dangereux pour Pip, niveau 1 : 700 PX d'adversaires, au-delà du budget Élevé (100 PX)", error!.French);
        // A fight written in the adventure is never refused for its difficulty.
        var planned = Rules.FoeAction(new Rpg.Game.Adventures.AdventureFoe("hobgoblin-captain"), Language.French)!;
        Assert.Null(pip.Validate(planned));
    }

    [Fact]
    public void StartCombat_Surprise_GivesDisadvantageOnInitiative()
    {
        var pip = Character();
        Assert.NotNull(pip.Validate(Action("start_combat", new { monster = "Loup", count = 1, distance = "loin", surprise = "peut-être" })));
        var action = Action("start_combat", new { monster = "Loup", count = 1, distance = "loin", surprise = "adversaires surpris" });
        Assert.Null(pip.Validate(action));
        Assert.Contains("adversaires surpris", ((GmEncounterRequired)pip.Apply(action)).Description.French);

        var lines = string.Join("\n", pip.StartEncounter([action], new SeededRandomSource(3)).TakeNewLines().Select(l => l.Text.French));
        Assert.Contains("Surprise : les adversaires sont pris au dépourvu", lines);
        Assert.Contains("Loup, Initiative [Désavantage : surpris]", lines);
        Assert.Matches(@"Pip, Initiative : \[\d+\]", lines);

        // A planned fight after a planned check that surprised the foes.
        var planned = Rules.FoeAction(new Rpg.Game.Adventures.AdventureFoe("wolf"), Language.English, surprise: Rpg.Game.Adventures.Surprised.Foes)!;
        Assert.Equal("enemies surprised", planned.GetString("surprise"));
        Assert.Null(pip.Validate(planned));
        // Older scripts without the parameter: nobody is surprised.
        Assert.Null(pip.Validate(Action("start_combat", new { monster = "Loup", count = 1, distance = "loin" })));
    }

    [Fact]
    public void Actions_UseOfficialTermsOfTheGameLanguage()
    {
        List<string> Enum(Language language, string type, string parameter) =>
            Rules.Actions(language).Single(a => a.Type == type).Parameters.Single(p => p.Name == parameter)
                .Schema["enum"]!.AsArray().Select(v => v!.GetValue<string>()).ToList();

        Assert.Contains("Discrétion", Enum(Language.French, Srd521GameRules.RequestCheck, "test"));
        Assert.Contains("Sagesse (sans compétence)", Enum(Language.French, Srd521GameRules.RequestCheck, "test"));
        Assert.Contains("Strength (no skill)", Enum(Language.English, Srd521GameRules.RequestCheck, "test"));
        Assert.Contains("Stealth", Enum(Language.English, Srd521GameRules.RequestCheck, "test"));
        Assert.Contains("Empoisonné", Enum(Language.French, Srd521GameRules.RequestSave, "against"));
        Assert.Contains("désavantage", Enum(Language.French, Srd521GameRules.RequestCheck, "mode"));
    }

    [Fact]
    public void CheckRequest_IsDescribedThenRolledWithTheCharacterModifiers()
    {
        var character = Character();
        var action = Action(Srd521GameRules.RequestCheck, new { test = "Perception", dc = 15, mode = "avantage", reason = "repérer le piège" });

        var required = Assert.IsType<GmRollRequired>(character.Apply(action));
        Assert.Equal("Test de Sagesse (Perception), DD 15 (Avantage) — repérer le piège", required.Description.French);
        Assert.Equal("Wisdom (Perception) check, DC 15 (Advantage) — repérer le piège", required.Description.English);

        var resolution = character.Roll(action, new ScriptedRandomSource([4, 12]));
        Assert.True(resolution.Success);
        Assert.Contains("[(4), 12]", resolution.Detail.French);
        Assert.Contains("= 17 contre DD 15 → réussite", resolution.Detail.French);
        Assert.Equal("Test de Sagesse (Perception) DD 15 (repérer le piège) : total 17 → RÉUSSITE", resolution.GmReport.French);
    }

    [Theory]
    [InlineData("Charisme (sans compétence)")]
    [InlineData("Charisma (no skill)")]
    [InlineData("Charisme")]
    public void AbilityCheck_WithoutSkill(string test)
    {
        var action = Action(Srd521GameRules.RequestCheck, new { test, dc = 10, mode = "normal", reason = "" });

        var required = Assert.IsType<GmRollRequired>(Character().Apply(action));

        Assert.Equal("Test de Charisme, DD 10", required.Description.French);
    }

    [Fact]
    public void SaveRequest_AppliesAdvantageAgainstTheCondition()
    {
        var character = Character();
        // Halfling Brave: advantage on saving throws against Frightened.
        var action = Action(Srd521GameRules.RequestSave, new { ability = "Sagesse", dc = 12, against = "Effrayé", mode = "normal", reason = "terreur" });

        var resolution = character.Roll(action, new ScriptedRandomSource([3, 15]));

        Assert.Contains("Avantage", resolution.Detail.French);
        Assert.True(resolution.Success);
    }

    [Theory]
    [InlineData(Srd521GameRules.RequestCheck, """{ "test": "Voler", "dc": 15, "mode": "normal", "reason": "" }""")]
    [InlineData(Srd521GameRules.RequestCheck, """{ "test": "Perception", "dc": 15, "mode": "super", "reason": "" }""")]
    [InlineData(Srd521GameRules.RequestSave, """{ "ability": "Sagesse", "dc": 15, "against": "Mouillé", "mode": "normal", "reason": "" }""")]
    [InlineData(Srd521GameRules.TakeItem, """{ "item": "Épée longue", "quantity": 1 }""")]
    [InlineData(Srd521GameRules.TakeMoney, """{ "amount": 1000, "currency": "po" }""")]
    [InlineData(Srd521GameRules.GiveMoney, """{ "amount": 5, "currency": "ducats" }""")]
    [InlineData(Srd521GameRules.AwardXp, """{ "amount": 0, "reason": "" }""")]
    public void InvalidActions_AreRejectedWithAReason(string type, string arguments)
    {
        var action = new GmAction(type, JsonDocument.Parse(arguments).RootElement.Clone());
        var character = Character();

        Assert.NotNull(character.Validate(action));
        Assert.IsType<GmActionRejected>(character.Apply(action));
    }

    [Fact]
    public void Items_FromTheCatalogOrTheStory()
    {
        var character = Character();
        int ropes = character.Sheet.Inventory.Where(e => e.ItemId == "rope").Sum(e => e.Quantity);

        Assert.IsType<GmActionApplied>(character.Apply(Action(Srd521GameRules.GiveItem, new { item = "Rope", quantity = 2 })));
        Assert.Equal(ropes + 2, character.Sheet.Inventory.Where(e => e.ItemId == "rope").Sum(e => e.Quantity));

        var applied = Assert.IsType<GmActionApplied>(character.Apply(Action(Srd521GameRules.GiveItem, new { item = "Lettre scellée", quantity = 1 })));
        Assert.Equal("Objet obtenu : Lettre scellée", applied.Note.French);
        Assert.Equal([new StoryItem("Lettre scellée", 1)], character.Sheet.StoryItems);

        Assert.IsType<GmActionApplied>(character.Apply(Action(Srd521GameRules.TakeItem, new { item = "lettre scellee", quantity = 1 })));
        Assert.Empty(character.Sheet.StoryItems);
        Assert.IsType<GmActionApplied>(character.Apply(Action(Srd521GameRules.TakeItem, new { item = "corde", quantity = ropes + 2 })));
        Assert.DoesNotContain(character.Sheet.Inventory, e => e.ItemId == "rope");

        // The sheet stays valid for the rules engine.
        Assert.Empty(CharacterEvaluator.Evaluate(character.Sheet, Catalog).Errors);
    }

    [Fact]
    public void MoneyAndExperience()
    {
        var character = Character();
        var purse = character.Sheet.Purse;

        character.Apply(Action(Srd521GameRules.GiveMoney, new { amount = 3, currency = "GP" }));
        character.Apply(Action(Srd521GameRules.TakeMoney, new { amount = 5, currency = "pa" }));
        Assert.Equal(purse + Money.Gp(3) - Money.Sp(5), character.Sheet.Purse);

        var applied = Assert.IsType<GmActionApplied>(character.Apply(Action(Srd521GameRules.AwardXp, new { amount = 300, reason = "le pont" })));
        Assert.Equal(300, character.Sheet.Experience);
        Assert.Contains("Niveau 2 atteint", applied.Note.French);
        Assert.Equal(2, character.Sheet.Level);
    }

    [Fact]
    public void StartCombat_ChecksTheMonsterCountAndDistance()
    {
        var character = Character();
        var error = character.Validate(Action(Srd521GameRules.StartCombat, new { monster = "Dragon rouge", count = 1, distance = "proche" }));
        Assert.Contains("Combattant gobelin", error!.French);
        Assert.NotNull(character.Validate(Action(Srd521GameRules.StartCombat, new { monster = "Loup", count = 0, distance = "proche" })));
        Assert.NotNull(character.Validate(Action(Srd521GameRules.StartCombat, new { monster = "Loup", count = 2, distance = "à côté" })));

        var required = Assert.IsType<GmEncounterRequired>(character.Apply(Action(Srd521GameRules.StartCombat, new { monster = "Wolf", count = 2, distance = "far" })));
        Assert.Equal("Combat : 2 × Loup (loin (18 m))", required.Description.French);
    }

    [Fact]
    public void AttacksResolvedAsChecks_AreRejected_ToStartAFightInstead()
    {
        var error = Character().Validate(Action(Srd521GameRules.RequestCheck, new { test = "Dextérité (sans compétence)", dc = 15, mode = "normal", reason = "Pip attaque le gobelin" }));
        Assert.Contains("start_combat", error!.French);
        Assert.Null(Character().Validate(Action(Srd521GameRules.RequestCheck, new { test = "Discrétion", dc = 15, mode = "normal", reason = "se cacher des gobelins" })));
        Assert.Contains("start_combat", Rules.GmReminder.French);
    }

    [Fact]
    public void StartCombat_ListsTheMonstersInTheGameLanguage()
    {
        var monsters = Rules.Actions(Language.English).Single(a => a.Type == Srd521GameRules.StartCombat)
            .Parameters.Single(p => p.Name == "monster").Schema["enum"]!.AsArray().Select(v => v!.GetValue<string>()).ToList();
        Assert.Contains("Goblin Warrior", monsters);
        Assert.Contains("FP 1/4 (50 PX) : ", Rules.GmGuidelines.French);
        Assert.Contains("Combattant gobelin", Rules.GmGuidelines.French);
    }

    [Fact]
    public void StartCombat_OffersTheCreaturesWithinTheParty_AndThoseTheContentNames()
    {
        // A lone level 1 character: High budget 100 XP; the Ogre (CR 2) only because an NPC of the world is one.
        var context = new GmContext([1], new HashSet<string> { "ogre" });
        var monsters = Rules.Actions(Language.English, context).Single(a => a.Type == Srd521GameRules.StartCombat)
            .Parameters.Single(p => p.Name == "monster").Schema["enum"]!.AsArray().Select(v => v!.GetValue<string>()).ToList();
        Assert.Contains("Goblin Warrior", monsters);
        Assert.Contains("Ogre", monsters);
        Assert.DoesNotContain("Bugbear Warrior", monsters); // CR 1
        Assert.DoesNotContain("Red Dragon Wyrmling", monsters);
        var guidelines = Rules.Guidelines(context).English;
        Assert.DoesNotContain("CR 5", guidelines);
        Assert.Contains("CR 2 (450 XP): Ogre", guidelines);
        // A party of four level 5 characters: everything up to CR 5.
        Assert.Contains("Red Dragon Wyrmling", Rules.Actions(Language.English, new GmContext([5, 5, 5, 5], new HashSet<string>()))
            .Single(a => a.Type == Srd521GameRules.StartCombat).Parameters.Single(p => p.Name == "monster").Schema["enum"]!.AsArray().Select(v => v!.GetValue<string>()));
    }

    private static async Task<(GameEngine Engine, ScriptedProvider Provider)> PlayAmbush(ulong seed, bool reloadDuringFight = false)
    {
        var script = ScenarioScript.Load(Path.Combine(RepositoryRoot(), "systems", "Srd521", "scenarios", "embuscade-fr.json"));
        var session = GameSession.Create("embuscade", "Embuscade", Rules, Rules.CreateCharacter(Pip()), Language.French, seed, script.Premise);
        var provider = script.CreateProvider();
        var engine = new GameEngine(session, Rules, provider);

        await engine.StartAsync();
        foreach (var input in script.Player)
        {
            if (engine.Encounter is not null)
            {
                await engine.ActAsync(input);
                if (reloadDuringFight && engine.Encounter is not null)
                    engine = new GameEngine(GameRepository.Deserialize(GameRepository.Serialize(engine.Session)), Rules, provider);
            }
            else
            {
                await engine.PlayAsync(input);
            }
        }
        return (engine, provider);
    }

    /// <summary>The ambush scenario: the GM starts a fight, the engine plays it, the GM narrates the outcome.</summary>
    [Fact]
    public async Task AmbushScenario_FightIsPlayedByTheEngine()
    {
        var (engine, provider) = await PlayAmbush(seed: 2);
        var session = engine.Session;
        var pip = (Srd521PlayerCharacter)engine.Character;

        Assert.Equal(0, provider.RemainingResponses);
        Assert.Null(engine.Encounter);
        Assert.Null(session.Encounter);
        Assert.Single(session.Log.OfType<EncounterStarted>());
        var report = Assert.Single(session.Log.OfType<EncounterEnded>()).Report.French;
        Assert.Contains("victoire", report);
        Assert.Contains("Combattant gobelin (Cimeterre, Arc court) : mort.", report);
        Assert.Equal(50, pip.Sheet.Experience);
        Assert.Single(session.World.Facts);

        // The GM got the report before narrating the outcome.
        var request = provider.Requests[^1];
        Assert.Contains("Le combat est terminé", request.Messages[^1].Content);

        // Saving and reloading in the middle of the fight changes nothing.
        var (reloaded, _) = await PlayAmbush(seed: 2, reloadDuringFight: true);
        Assert.Equal(
            JsonSerializer.Serialize(session.Log, GameRepository.JsonOptions),
            JsonSerializer.Serialize(reloaded.Session.Log, GameRepository.JsonOptions));
    }

    [Fact]
    public async Task InvalidCombatCommand_GivesAWarningAndChangesNothing()
    {
        var script = ScenarioScript.Load(Path.Combine(RepositoryRoot(), "systems", "Srd521", "scenarios", "embuscade-fr.json"));
        var session = GameSession.Create("embuscade", "Embuscade", Rules, Rules.CreateCharacter(Pip()), Language.French, 2, script.Premise);
        var engine = new GameEngine(session, Rules, script.CreateProvider());
        await engine.StartAsync();
        var outcome = await engine.PlayAsync(script.Player[0]);
        Assert.True(outcome.InEncounter);
        int turn = session.Turn;

        var invalid = await engine.ActAsync("danser");
        Assert.Equal(GameOutputKind.Warning, Assert.Single(invalid.Outputs).Kind);
        var help = await engine.ActAsync("aide");
        Assert.Contains("approche", Assert.Single(help.Outputs).Text.French);
        Assert.Equal(turn, session.Turn);
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.PlayAsync("Je parle au gobelin."));
    }

    [Fact]
    public void Character_SurvivesTheGameSave()
    {
        var character = Character();
        character.Apply(Action(Srd521GameRules.GiveItem, new { item = "Clé rouillée", quantity = 1 }));

        var restored = (Srd521PlayerCharacter)Rules.LoadCharacter(character.Save());

        Assert.Equal(character.Sheet.StoryItems, restored.Sheet.StoryItems);
        Assert.Equal(character.Describe(), restored.Describe());
        Assert.Contains("Clé rouillée", restored.Describe().French);
        Assert.Contains("Perception +5", restored.Describe().French);
    }

    /// <summary>The GM's script for a fight against two goblins: narrations of decisive moments come from <paramref name="highlight"/>.</summary>
    private sealed class FightGm(string highlight) : ILlmProvider
    {
        private readonly Queue<string> _answers = new(
        [
            """{ "narration": "Deux gobelins surgissent.", "actions": [ { "type": "start_combat", "monster": "Combattant gobelin", "count": 2, "distance": "au contact" } ] }""",
            """{ "narration": "Le silence retombe.", "actions": [] }""",
        ]);

        public List<LlmRequest> Requests { get; } = [];

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            var content = request.JsonSchema?.Name == GmResponse.NarrationSchema.Name ? highlight : _answers.Dequeue();
            return Task.FromResult(new LlmResponse(content, "stop", null));
        }

        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return (await CompleteAsync(request, cancellationToken)).Content;
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private static async Task<(GameEngine Engine, FightGm Gm, List<GameOutput> Outputs)> FightTwoGoblins(bool narrate, string highlight, IGameObserver? observer = null)
    {
        var session = GameSession.Create("goblins", "Gobelins", Rules, Rules.CreateCharacter(Combat.FightTests.Thorin()), Language.French, 3, "Un sentier.");
        var gm = new FightGm(highlight);
        var engine = new GameEngine(session, Rules, gm, options: new GameEngineOptions { NarrateEncounterHighlights = narrate }) { Observer = observer };
        var outputs = new List<GameOutput>();
        outputs.AddRange((await engine.PlayAsync("J'avance.")).Outputs);
        for (int i = 0; i < 30 && engine.Encounter is not null; i++)
            outputs.AddRange((await engine.ActAsync("auto")).Outputs);
        Assert.Null(engine.Encounter);
        return (engine, gm, outputs);
    }

    [Fact]
    public async Task DecisiveMomentsOfAFight_AreNarratedByTheGmWithoutActions()
    {
        var (engine, gm, outputs) = await FightTwoGoblins(narrate: true, """{ "narration": "Ta lame fend l'air.", "actions": [] }""");

        var narrations = gm.Requests.Where(r => r.JsonSchema == GmResponse.NarrationSchema).ToList();
        Assert.True(narrations.Count >= 2);
        // The fight opens with the GM telling what happens up to the player's first turn, the Initiative order included.
        var opening = narrations[0].Messages[^1].Content;
        Assert.Contains("Le combat commence (résolu par le moteur). Jusqu'au premier tour du joueur :", opening);
        Assert.Contains("Ordre d’Initiative", opening);
        var last = narrations[1].Messages[^1].Content;
        Assert.Contains("Combat en cours (résolu par le moteur). Moment décisif :", last);
        Assert.Contains("« actions » vide", last);
        Assert.DoesNotContain("start_combat", last); // the usual reminder is replaced
        Assert.Contains(outputs, o => o.Kind == GameOutputKind.Narration && o.Text.French == "Ta lame fend l'air.");
        Assert.Contains("Ta lame fend l'air.", engine.Session.Story.CurrentScene.Transcript.Select(t => t.Content).Aggregate((a, b) => a + b));

        // The decisive moments of the last exchange go with the final report, after the course of the whole fight (who struck
        // with what: the GM narrated an arrow for a wolf killed with a scimitar).
        var over = gm.Requests[^1].Messages[^1].Content;
        Assert.Contains("Derniers moments décisifs :", over);
        Assert.Contains("Déroulé du combat", over);
        Assert.Contains("Thorin → Combattant gobelin", over);
    }

    [Fact]
    public async Task DecisiveMoments_CanBeTurnedOff_AndActionsInANarrationAreIgnored()
    {
        var (_, quiet, _) = await FightTwoGoblins(narrate: false, "");
        Assert.DoesNotContain(quiet.Requests, r => r.JsonSchema == GmResponse.NarrationSchema);
        Assert.DoesNotContain("moments décisifs", quiet.Requests[^1].Messages[^1].Content);

        var (engine, _, outputs) = await FightTwoGoblins(narrate: true,
            """{ "narration": "Un coup terrible !", "actions": [ { "type": "award_xp", "amount": 500, "reason": "bravo" } ] }""");
        Assert.Contains(outputs, o => o.Kind == GameOutputKind.Warning && o.Text.French == "Actions du MJ ignorées pendant le combat.");
        Assert.Equal(100, ((Srd521PlayerCharacter)engine.Character).Sheet.Experience); // two goblins, no extra XP
    }

    /// <summary>Records the encounters shown during turns, and the narrations.</summary>
    private sealed class EncounterWatcher : IGameObserver
    {
        public List<string> Events { get; } = [];

        public void NarrationDelta(string text) { }

        public void NarrationDiscarded() { }

        public void EncounterUpdated(IEncounter encounter, IPlayerCharacter character) =>
            Events.Add("encounter " + (encounter.IsOver ? "over" : "on") + ": "
                + string.Join(", ", encounter.View.Participants.Where(p => !p.IsPlayer).Select(p => p.HitPoints)));

        public void Output(GameOutput output)
        {
            if (output.Kind == GameOutputKind.Narration)
                Events.Add("narration: " + output.Text.French);
        }
    }

    [Fact]
    public async Task EndedFight_IsShownInItsLastState_BeforeTheGmNarratesTheOutcome()
    {
        var watcher = new EncounterWatcher();
        await FightTwoGoblins(narrate: false, "", watcher);

        // The goblins at 0 HP, then the GM's narration (the turn's final state has no encounter any more).
        int last = watcher.Events.FindLastIndex(e => e.StartsWith("encounter"));
        Assert.Equal("encounter over: 0, 0", watcher.Events[last]);
        Assert.Equal("narration: Le silence retombe.", watcher.Events[last + 1]);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Rpg.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    /// <summary>A potion drunk in the answer that starts a fight is drunk (rolled at once), not lost with the cancelled rolls.</summary>
    [Fact]
    public async Task APotionDrunk_AsTheFightBreaksOut_IsStillDrunk()
    {
        var sheet = Pip();
        sheet = sheet with
        {
            Inventory = [.. sheet.Inventory, new InventoryEntry("potion-of-healing", 1)],
            CurrentHitPoints = 1,
        };
        var session = GameSession.Create("potion", "Potion", Rules, Rules.CreateCharacter(sheet), Language.French, 3);
        string Answer(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });
        var provider = new ScriptedProvider([
            Answer("Un loup surgit."),
            Answer("Vous buvez votre potion tandis que le loup bondit.",
                new { type = Srd521GameRules.UseItem, item = "Potion de guérison", target = "soi-même" },
                new { type = "start_combat", monster = "Loup", count = 1, distance = "proche" }),
        ]);
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { NarrateEncounterHighlights = false });
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je bois ma potion de guérison.");

        Assert.NotNull(engine.Encounter);
        Assert.Empty(engine.Session.PendingRolls);
        Assert.Contains(engine.Session.Log.OfType<RollResolved>(), r => r.Type == Srd521GameRules.UseItem);
        Assert.DoesNotContain(outcome.Outputs, o => o.Text.French.Contains("Jet annulé"));
        var pip = (Srd521PlayerCharacter)engine.Character;
        Assert.DoesNotContain(pip.Sheet.Inventory, e => e.ItemId == "potion-of-healing");
        Assert.True(pip.Sheet.CurrentHitPoints > 1);
    }

    private static async Task<GameEngine> PlayScenario(ulong seed)
    {
        var script = ScenarioScript.Load(Path.Combine(RepositoryRoot(), "systems", "Srd521", "scenarios", "cave-fr.json"));
        var session = GameSession.Create("cave", "La cave", Rules, Rules.CreateCharacter(Pip()), Language.French, seed, script.Premise);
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
        return engine;
    }

    /// <summary>The demo scenario, played end to end without a model: same seed and same answers give the same game.</summary>
    [Fact]
    public async Task DemoScenario_PlaysToTheEnd()
    {
        var engine = await PlayScenario(seed: 1);
        var session = engine.Session;
        var pip = (Srd521PlayerCharacter)engine.Character;
        var start = Pip();

        var roll = Assert.Single(session.Log.OfType<RollResolved>());
        Assert.True(roll.Success);
        Assert.Single(session.Log.OfType<GmAnswerRejected>());

        Assert.Equal(start.Purse + Money.Gp(15), pip.Sheet.Purse);
        Assert.Equal(50, pip.Sheet.Experience);
        Assert.Empty(pip.Sheet.StoryItems);
        Assert.Equal(start.Inventory.Where(e => e.ItemId == "rope").Sum(e => e.Quantity) + 1, pip.Sheet.Inventory.Where(e => e.ItemId == "rope").Sum(e => e.Quantity));

        var world = session.World;
        Assert.Equal("Auberge du Sanglier gris", world.CurrentLocation?.Name);
        Assert.Equal(2, world.Locations.Count);
        Assert.Equal(QuestStatus.Completed, Assert.Single(world.Quests).Status);
        Assert.Single(world.Facts);
        Assert.Equal(["Reconnaissante : chambre offerte pour la semaine."], world.FindNpc("Maîtresse Brune")!.Notes);

        var scenes = session.Story.CurrentChapter.Scenes;
        Assert.Equal(2, scenes.Count);
        Assert.Equal("La cave de l'auberge", scenes[0].Title);
        Assert.StartsWith("Pip descendit", scenes[0].Summary);
        Assert.Equal(3, session.Turn);

        // Saved game reloads with the same character.
        var reloaded = GameRepository.Deserialize(GameRepository.Serialize(session));
        Assert.Equal(pip.Sheet.Purse, ((Srd521PlayerCharacter)Rules.LoadCharacter(reloaded.Character)).Sheet.Purse);

        // Golden: replaying gives exactly the same log.
        var replay = await PlayScenario(seed: 1);
        Assert.Equal(
            JsonSerializer.Serialize(session.Log, GameRepository.JsonOptions),
            JsonSerializer.Serialize(replay.Session.Log, GameRepository.JsonOptions));
    }
}
