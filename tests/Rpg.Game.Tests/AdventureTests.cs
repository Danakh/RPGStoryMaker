using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

public class AdventureTests
{
    private const string Json = """
        // A three-scene adventure: village → (woods | cave) → cave (final).
        {
          "id": "test-adventure",
          "title": { "fr": "Le rat du moulin", "en": "The Mill Rat" },
          "summary": { "fr": "Un rat géant.", "en": "A giant rat." },
          "hook": { "fr": "Le meunier appelle à l'aide.", "en": "The miller calls for help." },
          "background": { "fr": "Le rat vit dans la grotte.", "en": "The rat lives in the cave." },
          "quest": { "title": { "fr": "Chasser le rat", "en": "Hunt the rat" }, "goal": { "fr": "Tuer le rat.", "en": "Kill the rat." } },
          "npcs": [
            { "id": "miller", "name": { "fr": "Jacques", "en": "Jack" }, "description": { "fr": "Le meunier.", "en": "The miller." }, "attitude": "friendly",
              "secret": { "fr": "Il a peur du noir.", "en": "He fears the dark." } }
          ],
          "scenes": [
            { "id": "village", "title": { "fr": "Le village", "en": "The village" }, "goal": { "fr": "Parler au meunier.", "en": "Talk to the miller." },
              "notes": { "fr": "Le meunier explique.", "en": "The miller explains." },
              "location": { "name": { "fr": "Moulin", "en": "Mill" }, "description": { "fr": "Un vieux moulin.", "en": "An old mill." } },
              "npcs": ["miller"],
              "checks": [ { "action": { "fr": "Fouiller le moulin", "en": "Searching the mill" }, "check": { "fr": "Investigation, DD 10", "en": "Investigation, DC 10" },
                            "roll": { "type": "roll", "dc": 10 },
                            "success": { "fr": "des traces", "en": "tracks" } } ],
              "clues": [ { "fr": "Des traces mènent à la grotte.", "en": "Tracks lead to the cave." } ],
              "exits": [
                { "scene": "woods", "when": { "fr": "Il part par les bois.", "en": "They go through the woods." } },
                { "scene": "cave", "when": { "fr": "Il va droit à la grotte.", "en": "They go straight to the cave." } }
              ] },
            { "id": "woods", "title": { "fr": "Les bois", "en": "The woods" }, "goal": { "fr": "Traverser.", "en": "Cross." },
              "notes": { "fr": "Un loup.", "en": "A wolf." },
              "encounters": [ { "description": { "fr": "Le loup.", "en": "The wolf." }, "foes": [ { "creature": "wolf" } ] } ],
              "exits": [ { "scene": "cave", "when": { "fr": "Il sort des bois.", "en": "They leave the woods." } } ] },
            { "id": "cave", "title": { "fr": "La grotte", "en": "The cave" }, "goal": { "fr": "Tuer le rat.", "en": "Kill the rat." },
              "notes": { "fr": "Le rat attaque.", "en": "The rat attacks." },
              "location": { "name": { "fr": "Grotte", "en": "Cave" }, "description": { "fr": "Humide.", "en": "Damp." } },
              "encounters": [ { "description": { "fr": "Le rat.", "en": "The rat." }, "foes": [ { "creature": "rat", "count": 2, "distance": "near" } ] } ],
              "rewards": { "fr": "50 pièces.", "en": "50 coins." } }
          ]
        }
        """;

    private static readonly Adventure Sample = Adventure.Parse(Json);
    private static readonly FakeRules Rules = new() { Adventures = [Sample] };

    private static GameSession NewSession(Language language = Language.French) =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            language, seed: 7, adventure: Sample);

    private static string Gm(string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions });

    private static string GmIn(string scene, string narration, params object[] actions) => JsonSerializer.Serialize(new { narration, actions, scene });

    private static string Schema(LlmRequest request) => request.JsonSchema!.Schema.GetRawText();

    [Fact]
    public void Sample_IsValid() => Assert.Empty(Sample.Validate(Rules));

    [Fact]
    public void AMoveToASceneTitle_GoesToThatScenesPlace_OrIsDroppedWithoutOne()
    {
        // Qwen4 wrote change_location "The Altar of Sheaves" (a scene title) and was asked to describe a new place.
        var world = NewSession().World;
        var answer = new GmResponse("Vous avancez.", [
            GmAction.Create(WorldActions.ChangeLocation, new { location = "La grotte" }),
            GmAction.Create(WorldActions.ChangeLocation, new { location = "The woods" }),
            GmAction.Create(WorldActions.ChangeLocation, new { location = "Le village", description = "Un hameau." }),
        ]);

        var actions = AdventureActions.SceneTitlesAsPlaces(answer, Sample, world, Language.French).Actions;

        Assert.Equal(2, actions.Count);
        Assert.Equal(("Grotte", "Humide."), (actions[0].GetText("location"), actions[0].GetText("description")));
        Assert.Equal("Le village", actions[1].GetText("location")); // described: a place of its own
        Assert.Null(WorldActions.Validate(actions[0], world));
    }

    [Fact]
    public void PartySize_IsAdviceBetweenOneAndFour()
    {
        Assert.Equal(1, Sample.PartySize);
        Assert.Contains((Sample with { PartySize = 5 }).Validate(Rules), e => e.Contains("party size 5 must be between 1 and 4"));
        Assert.Null(PartySizeAdvice.Of(1));
        Assert.Equal("advised party: hero + 2 companions", PartySizeAdvice.Of(3)![Language.English]);
        Assert.Null(PartySizeAdvice.Warning(2, 2));
        Assert.Contains("hero + 1 companion", PartySizeAdvice.Warning(2, 1)![Language.English]);
    }

    [Fact]
    public void Reminder_PressesToConcludeALongFinalScene()
    {
        var final = AdventureProgress.Start(Sample);
        final.SceneId = "cave";
        Assert.DoesNotContain("conclus maintenant", AdventureActions.Reminder(Sample, final, Language.French, AdventureActions.FinalSceneNudge - 1));
        Assert.Contains("conclus maintenant", AdventureActions.Reminder(Sample, final, Language.French, AdventureActions.FinalSceneNudge));
        // Only the final scene: elsewhere the exits say when to move on.
        Assert.DoesNotContain("conclus maintenant", AdventureActions.Reminder(Sample, AdventureProgress.Start(Sample), Language.French, 20));
    }

    [Fact]
    public void Reminder_BringsALongSceneBackToItsExits()
    {
        var start = AdventureProgress.Start(Sample);
        Assert.DoesNotContain("n'invente plus rien", AdventureActions.Reminder(Sample, start, Language.French, AdventureActions.StalledSceneNudge - 1));
        var reminder = AdventureActions.Reminder(Sample, start, Language.French, AdventureActions.StalledSceneNudge);
        Assert.Contains($"Cette scène dure déjà depuis {AdventureActions.StalledSceneNudge} actions du joueur : n'invente plus rien", reminder);
        Assert.Contains("propose-le en premier dans « suggestions »", reminder);
        Assert.Contains("invent nothing new", AdventureActions.Reminder(Sample, start, Language.English, AdventureActions.StalledSceneNudge));
    }

    [Fact]
    public async Task LongFinalScene_ReminderCountsPlayerInputsInTheScene()
    {
        var provider = new ScriptedProvider([GmIn("Le village", "Début."), GmIn("La grotte", "Vers la grotte."), "Résumé.", GmIn("La grotte", "Le rat."),
            .. Enumerable.Range(0, AdventureActions.FinalSceneNudge).Select(i => GmIn("La grotte", $"Tour {i}."))]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("je vais à la grotte");
        for (int i = 0; i < AdventureActions.FinalSceneNudge; i++)
            await engine.PlayAsync($"action {i}");

        Assert.DoesNotContain("conclus maintenant", provider.Requests[^2].Messages[^1].Content);
        Assert.Contains($"depuis {AdventureActions.FinalSceneNudge} actions", provider.Requests[^1].Messages[^1].Content);
    }

    [Fact]
    public void Validate_FindsStructuralErrors()
    {
        var broken = Sample with
        {
            Id = "Bad Id",
            Scenes =
            [
                Sample.Scenes[0] with
                {
                    Npcs = ["ghost"],
                    Exits = [new AdventureExit("nowhere", LocalizedText.Invariant("x"))],
                    Checks = [Sample.Scenes[0].Checks[0] with { Distance = "melee" }],
                },
                Sample.Scenes[1] with { Encounters = [new AdventureEncounter(LocalizedText.Invariant("x"), [new AdventureFoe("dragon")])] },
                Sample.Scenes[2] with { Exits = [new AdventureExit("woods", LocalizedText.Invariant("x"))] },
            ],
        };

        var errors = broken.Validate(Rules);

        Assert.Contains(errors, e => e.Contains("lowercase slug"));
        Assert.Contains(errors, e => e.Contains("unknown NPC \"ghost\""));
        Assert.Contains(errors, e => e.Contains("unknown scene \"nowhere\""));
        Assert.Contains(errors, e => e.Contains("unknown creature dragon"));
        Assert.Contains(errors, e => e.Contains("\"Searching the mill\" sets a fight distance but the scene has no fight"));
        Assert.Contains(errors, e => e.Contains("no final scene"));
        Assert.Contains(errors, e => e.Contains("woods: unreachable"));
    }

    [Fact]
    public void Parse_RequiresBothLanguages()
    {
        var json = Json.Replace("""{ "fr": "Un rat géant.", "en": "A giant rat." }""", """{ "fr": "Un rat géant." }""");
        Assert.ThrowsAny<Exception>(() => Adventure.Parse(json));
    }

    [Fact]
    public void Create_StartsAtTheFirstScene_WithTheQuest()
    {
        var session = NewSession(Language.English);

        Assert.Equal("test-adventure", session.Adventure!.AdventureId);
        Assert.Equal("village", session.Adventure.SceneId);
        Assert.Equal(["village"], session.Adventure.Visited);
        var quest = Assert.Single(session.World.Quests);
        Assert.Equal("Hunt the rat", quest.Title);
        Assert.Equal(["Kill the rat."], quest.Notes);
    }

    [Fact]
    public async Task Opening_PresentsTheHook_AndThePromptDetailsTheCurrentSceneOnly()
    {
        var provider = new ScriptedProvider([Gm("Le moulin grince.")]);
        var engine = new GameEngine(NewSession(), Rules, provider);

        await engine.StartAsync();

        var request = Assert.Single(provider.Requests);
        var system = request.Messages[0].Content;
        Assert.Contains("## Aventure : Le rat du moulin", system);
        Assert.Contains("Le rat vit dans la grotte.", system);
        Assert.Contains("### Scène en cours : Le village", system);
        Assert.Contains("- Jacques [amical] : Le meunier. Secret : Il a peur du noir.", system);
        Assert.Contains("Des traces mènent à la grotte.", system);
        Assert.Contains("Il part par les bois. → scene « Les bois »", system);
        // The answer must say which scene the character is in: the current one, an exit or off the script (generated scenes, on by default).
        Assert.Contains("\"scene\":{\"type\":\"string\",\"enum\":[\"Le village\",\"Les bois\",\"La grotte\",\"(hors du cadre : nouvelle sc\\u00E8ne)\"]}", Schema(request));
        Assert.DoesNotContain("Le rat attaque.", system);
        Assert.Contains("Le meunier appelle à l'aide.", request.Messages[1].Content);
        Assert.Contains("- Fouiller le moulin → Investigation, DD 10. Réussite : des traces.", system);
        Assert.Contains("Aventure : scène « Le village »", request.Messages[^1].Content);
        Assert.Contains("Champ « check » : l'action prévue que le joueur tente (même formulée autrement), sans raconter le résultat, sinon « aucun » : Fouiller le moulin → Investigation, DD 10.", request.Messages[^1].Content);
        // The decisions come first in the answer (the player's intents, the opening's hour, scene, then planned check), so that the model decides before narrating.
        Assert.StartsWith("{\"type\":\"object\",\"properties\":{\"intents\":{\"type\":\"array\",\"items\":{\"type\":\"string\"},\"maxItems\":6},\"start_time\":", Schema(request));
        Assert.Contains("]},\"scene\":{\"type\":\"string\",\"enum\":[\"Le village\",\"Les bois\",\"La grotte\",\"(hors du cadre : nouvelle sc\\u00E8ne)\"]},\"check\":{\"type\":\"string\",\"enum\":[\"aucun\",\"Fouiller le moulin\"]}", Schema(request));
        Assert.Contains("Il va droit à la grotte → scene « La grotte »", request.Messages[^1].Content);
    }

    [Fact]
    public async Task AnExitInTheSceneField_EndsTheSceneAndHasTheGmPresentTheNextOne()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("La grotte", "Vous partez vers la grotte."),
            "Résumé du village.",
            Gm("La grotte est sombre.", new { type = "change_location", location = "Grotte", description = "Humide." }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je vais à la grotte.");

        Assert.Equal("cave", engine.Session.Adventure!.SceneId);
        Assert.Equal(["village", "cave"], engine.Session.Adventure.Visited);
        var ended = Assert.Single(engine.Session.Story.Chapters[0].Scenes, s => s.IsEnded);
        Assert.Equal("Le village", ended.Title);
        Assert.Equal("Résumé du village.", ended.Summary);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Aventure : « La grotte »");
        Assert.Equal("La grotte est sombre.", outcome.Outputs.Last(o => o.Kind == GameOutputKind.Narration).Text.French);
        Assert.Single(engine.Session.Log.OfType<AdventureSceneStarted>(), e => e.SceneId == "cave");

        // The new scene is presented with its own notes.
        var last = provider.Requests[^1];
        Assert.Contains("### Scène en cours : La grotte", last.Messages[0].Content);
        Assert.Contains("Le rat attaque.", last.Messages[0].Content);
        Assert.Contains("2 × rat", last.Messages[0].Content);
        Assert.Contains("C'est la dernière scène", last.Messages[0].Content);
        Assert.Equal(["La grotte", "(fin de l'aventure)"], AdventureActions.SceneChoices(Sample, engine.Session.Adventure!, Language.French)); // last scene: stay or conclude
        Assert.Contains("Nouvelle scène de l'aventure : « La grotte »", last.Messages[1].Content);
    }

    [Fact]
    public async Task APlannedCheckNamedByTheGm_IsRequestedByTheEngine()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            JsonSerializer.Serialize(new { check = "Fouiller le moulin", narration = "Vous fouillez…", actions = Array.Empty<object>(), scene = "Le village" }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je cherche des traces autour du moulin.");

        var pending = Assert.Single(outcome.PendingRolls);
        Assert.DoesNotContain(outcome.Outputs, o => o.Kind == GameOutputKind.Narration); // narrated once the dice are rolled
        Assert.Equal("roll", pending.Action.Type);
        Assert.Equal(10, pending.Action.GetInt("dc"));
        // A planned check happens once.
        Assert.Null(AdventureActions.CheckChoices(Sample, engine.Session.Adventure!, Language.French));
        // The transcript keeps the field, so that the model sees its own choice.
        Assert.Contains("\"check\":\"Fouiller le moulin\",\"narration\":\"\"", engine.Session.Story.CurrentScene.Transcript[^1].Content);
    }

    [Fact]
    public async Task APlannedCheckWithAnEmptyNarration_IsAccepted()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            JsonSerializer.Serialize(new { check = "Fouiller le moulin", narration = "", actions = Array.Empty<object>(), scene = "Le village" }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je cherche des traces autour du moulin.");

        Assert.Single(outcome.PendingRolls);
        Assert.Empty(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Equal(2, provider.Requests.Count); // no correction call
    }

    [Fact]
    public async Task ARollRequestedByTheGm_DropsTheNarrationOfItsAnswer()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("Le village", "Vous trouvez des traces !", new { type = "roll", dc = 12 }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je grimpe sur le toit du moulin.");

        Assert.Single(outcome.PendingRolls);
        Assert.DoesNotContain(outcome.Outputs, o => o.Kind == GameOutputKind.Narration);
        Assert.Contains("\"narration\":\"\"", engine.Session.Story.CurrentScene.Transcript[^1].Content);
        Assert.DoesNotContain(engine.Session.Log.OfType<GmNarrated>(), e => e.Narration.Contains("traces"));
    }

    [Fact]
    public async Task APlannedCheckNamedWithTheGmsOwnRoll_ReplacesItAndIsUsed()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            JsonSerializer.Serialize(new { check = "Fouiller le moulin", narration = "", scene = "Le village",
                actions = new object[] { new { type = "roll", dc = 18 } } }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je fouille le moulin.");

        var pending = Assert.Single(engine.Session.PendingRolls);
        Assert.Equal(10, pending.Action.GetInt("dc")); // the planned check's DC
        Assert.Single(engine.Session.Adventure!.Used); // cannot be asked again after a failure
        Assert.Null(AdventureActions.CheckChoices(Sample, engine.Session.Adventure, Language.French));
    }

    [Fact]
    public async Task TheSameRewardWithTheSameReason_IsRefusedOnceAppliedInTheAdventure()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("Le village", "Jacques vous paie.", new { type = "gain_gold", amount = 5, reason = "rat chassé" }),
            GmIn("Le village", "Jacques vous paie encore.", new { type = "gain_gold", amount = 5, reason = "Rat chassé" }),
            GmIn("Le village", "Jacques sourit."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je parle à Jacques.");

        await engine.PlayAsync("Je salue Jacques.");

        Assert.Contains("gain_gold « Rat chassé » a déjà été appliqué dans cette aventure", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal(5, ((FakeCharacter)engine.Character).Current.Gold);
        Assert.Equal("gain_gold", engine.Session.Log.OfType<ActionApplied>().Single(a => a.Type == "gain_gold").Action?.Type);
    }

    [Fact]
    public async Task AReworded_Reward_IsRefusedOnceAppliedInTheAdventure()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("Le village", "Jacques vous paie.", new { type = "gain_gold", amount = 5, reason = "Calice replacé sur l'autel, les morts apaisés" }),
            GmIn("Le village", "Jacques vous paie encore.", new { type = "gain_gold", amount = 8, reason = "Le calice a été replacé sur l'autel, apaisant les morts de l'ossuaire." }),
            GmIn("Le village", "Jacques sourit."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je parle à Jacques.");

        await engine.PlayAsync("Je salue Jacques.");

        Assert.Contains("a déjà été appliqué dans cette aventure (« Calice replacé sur l'autel, les morts apaisés »)", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal(5, ((FakeCharacter)engine.Character).Current.Gold);
    }

    [Theory]
    [InlineData("Calice replacé sur l'autel, les morts apaisés", "Le calice a été replacé sur l'autel, apaisant les morts de l'ossuaire.", true)]
    [InlineData("Rat chassé", "rat chassé du moulin", true)]
    [InlineData("Tobie libéré", "Tobie a été retrouvé et ramené au Gué-aux-Saules.", false)]
    [InlineData("Morts évités ou repoussés sans combat", "Calice replacé sur l'autel, les morts apaisés", false)]
    [InlineData("Bandits écartés sans combat", "Morts évités ou repoussés sans combat", false)]
    [InlineData("Enquête menée (Aldric a parlé ou les traces du moulin sont lues)", "Passe des Hérons atteinte à travers la Vasière", false)]
    public void SameReason_MatchesRewordedRewardsOnly(string first, string second, bool same) =>
        Assert.Equal(same, Likeness.SameReason(first, second));

    [Fact]
    public async Task SystemActionsGivenWithAPlannedCheck_WaitForTheResult()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            JsonSerializer.Serialize(new { check = "Fouiller le moulin", narration = "Vous fouillez.", scene = "Le village",
                actions = new object[] { new { type = "gain_gold", amount = 10 }, new { type = "record_fact", fact = "Le moulin est fouillé." } } }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je fouille le moulin.");

        Assert.Single(outcome.PendingRolls);
        Assert.Equal(0, ((FakeCharacter)engine.Character).Current.Gold); // a reward before the dice: not applied
        Assert.Contains(engine.Session.World.Facts, f => f.Text.Contains("fouillé")); // world actions are kept
        Assert.Contains("Actions non appliquées car données avant le résultat du jet ou du combat : gain_gold.",
            engine.Session.Story.CurrentScene.Transcript[^1].Content);
    }

    [Fact]
    public async Task ADeclaredActionGivenWithAPlannedCheck_IsAppliedBeforeTheDice()
    {
        // e.g. a spell cast before a check (Guidance): the character does it first, it is not an outcome.
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            JsonSerializer.Serialize(new { check = "Fouiller le moulin", narration = "Vous fouillez.", scene = "Le village",
                actions = new object[] { new { type = "focus" }, new { type = "gain_gold", amount = 10 } } }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je me concentre et je fouille le moulin.");

        Assert.Single(outcome.PendingRolls);
        Assert.True(((FakeCharacter)engine.Character).Current.Focused);
        Assert.Equal(0, ((FakeCharacter)engine.Character).Current.Gold);
        Assert.Contains("Actions non appliquées car données avant le résultat du jet ou du combat : gain_gold.",
            engine.Session.Story.CurrentScene.Transcript[^1].Content);
    }

    [Fact]
    public async Task ASceneChangeAskedWithARoll_HappensOnceTheResultIsNarrated()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("La grotte", "Vous escaladez la falaise vers la grotte.", new { type = "roll", dc = 8 }),
            GmIn("Le village", "Vous voilà au pied de la grotte."),
            "Résumé du village.",
            Gm("La grotte est sombre.", new { type = "change_location", location = "Grotte", description = "Humide." }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("J'escalade la falaise jusqu'à la grotte.");
        Assert.Equal("village", engine.Session.Adventure!.SceneId);
        Assert.Equal("cave", GameRepository.Deserialize(GameRepository.Serialize(engine.Session)).Adventure!.PendingScene); // saved

        var outcome = await engine.RollAsync();

        Assert.Equal("cave", engine.Session.Adventure.SceneId);
        Assert.Null(engine.Session.Adventure.PendingScene);
        Assert.Equal("La grotte est sombre.", outcome.Outputs.Last(o => o.Kind == GameOutputKind.Narration).Text.French);
    }

    [Fact]
    public async Task WhatTheLeavingAnswerApplied_IsToldWhenTheNextSceneStarts()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("La grotte", "Le meunier vous paie d'avance.", new { type = "gain_gold", amount = 25 }),
            "Résumé du village.",
            Gm("La grotte est sombre."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je pars vers la grotte.");

        Assert.Contains("Déjà appliqué par ta réponse précédente, ne le refais pas : +25 or.", provider.Requests[^1].Messages[^1].Content);
    }

    [Fact]
    public async Task TheNextScene_IsToldOnlyWhatThePlayerStillWanted_AndLeavesTheCharacterWhereTheyStopped()
    {
        var provider = new ScriptedProvider([
            Gm("Le moulin grince."),
            GmFull("La grotte", "aucun", "Vous arrivez devant la grotte.", ["aller à la grotte", "allumer une torche"], ["chasser le rat", "allumer une torche"]),
            "Résumé du village.",
            Gm("La grotte est sombre."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je vais à la grotte puis j'allume une torche.");

        var start = provider.Requests[^1].Messages[^1].Content;
        Assert.Contains("Le joueur voulait aussi (pas encore traité) : allumer une torche.", start);
        Assert.DoesNotContain("chasser le rat", start);
        Assert.Contains("ne le fais ni entrer ni approcher", start);
    }

    /// <summary>
    /// "Follow the path to the closed tannery": the answer told the arrival, outside, and suggested what to do; asked to present the
    /// scene as well, the GM had the character walk in.
    /// </summary>
    [Theory]
    [InlineData("Humide.")]
    [InlineData("")]
    public async Task AnArrivalAlreadyTold_GivesTheTurnBack_WithoutTheGmSpeakingAgain(string description)
    {
        const string arrival = "Vous suivez le sentier pendant deux heures, entre les genêts et les pierres sèches, sans croiser personne. "
            + "Il débouche enfin devant la grotte : une ouverture basse, noire, d'où sort un air froid. Quelque chose gratte la roche, loin à l'intérieur.";
        var provider = new ScriptedProvider([
            Gm("Le moulin grince."),
            JsonSerializer.Serialize(new
            {
                intents = new[] { "aller à la grotte" }, scene = "La grotte", check = "aucun", narration = arrival,
                actions = new object[] { new { type = "change_location", location = "Grotte", description } },
                remaining = new[] { "aller à la grotte" }, suggestions = new[] { "écouter à l'entrée", "allumer une torche" },
            }),
            "Résumé du village.",
            GmIn("La grotte", "Le grattement s'arrête."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je vais à la grotte.");

        Assert.Equal(3, provider.Requests.Count);
        Assert.Equal("cave", engine.Session.Adventure!.SceneId);
        Assert.Equal("Grotte", engine.Session.World.CurrentLocation?.Name);
        Assert.Equal(arrival, Assert.Single(outcome.Outputs, o => o.Kind == GameOutputKind.Narration).Text.French);
        Assert.Empty(outcome.Remaining!);
        Assert.Equal(["écouter à l'entrée", "allumer une torche"], outcome.Suggestions);

        // The GM goes on from the arrival it told, which the new scene's transcript would not hold otherwise.
        await engine.PlayAsync("J'écoute à l'entrée.");
        Assert.Contains(provider.Requests[^1].Messages, m => m.Content.Contains("Tu as déjà raconté l'arrivée : « " + arrival));
    }

    [Fact]
    public async Task LeavingASceneWithRewards_TheGmAppliesThoseForgotten_InAShortCall()
    {
        var adventure = Adventure.Parse(Json.Replace("\"clues\": [ { \"fr\": \"Des traces",
            "\"rewards\": { \"fr\": \"Jacques donne 5 pièces, puis 10 si on l'écoute.\", \"en\": \"Jack gives 5 coins.\" }, \"clues\": [ { \"fr\": \"Des traces"));
        var rules = new FakeRules { Adventures = [adventure] };
        var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: adventure);
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("Le village", "Jacques vous paie.", new { type = "gain_gold", amount = 5 }),
            GmIn("La grotte", "Vous partez."),
            // The rewards call: actions only, its narration is not shown; a world action and a repeated action are ignored.
            Gm("Jacques vous rattrape.", new { type = "gain_gold", amount = 10 }, new { type = "gain_gold", amount = 5 },
                new { type = "record_fact", fact = "Jacques paie bien.", about = "" }), // the second gain_gold repeats one of the scene
            "Résumé du village.",
            Gm("La grotte est sombre."),
        ]);
        var engine = new GameEngine(session, rules, provider, options: new GameEngineOptions { CheckSceneRewards = true });
        await engine.StartAsync();
        await engine.PlayAsync("Je parle à Jacques.");

        var outcome = await engine.PlayAsync("Je pars vers la grotte.");

        var check = provider.Requests[3];
        Assert.Equal("gm_actions", check.JsonSchema?.Name);
        Assert.DoesNotContain("record_fact", check.JsonSchema!.Schema.GetRawText());
        Assert.Contains("Le personnage quitte la scène « Le village ». Récompenses prévues : Jacques donne 5 pièces, puis 10 si on l'écoute.\nDéjà appliqué dans cette scène : +5 or.",
            check.Messages[^1].Content);
        Assert.Equal(15, ((FakeCharacter)engine.Character).Current.Gold);
        Assert.DoesNotContain(outcome.Outputs, o => o.Text.French == "Jacques vous rattrape.");
        Assert.Empty(engine.Session.World.Facts);
        Assert.Equal("cave", engine.Session.Adventure!.SceneId);
    }

    [Fact]
    public async Task APlaceNamedWhenLeavingTheScene_IsLeftToTheNextScene()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("La grotte", "Vous partez.", new { type = "change_location", location = "Chemin de la grotte", description = "Un chemin." }),
            "Résumé du village.",
            Gm("La grotte est sombre.", new { type = "change_location", location = "Grotte", description = "Humide." }),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je vais à la grotte.");

        Assert.DoesNotContain(engine.Session.World.Locations, l => l.Name == "Chemin de la grotte");
        Assert.Equal("Grotte", engine.Session.World.CurrentLocation?.Name);
        Assert.Equal(["Le moulin grince.", "Vous partez.", "La grotte est sombre."],
            engine.Session.Log.OfType<GmNarrated>().Select(e => e.Narration));
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Lieu : Grotte");
    }

    [Fact]
    public async Task AnUnknownCheck_IsSentBackForCorrection()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            JsonSerializer.Serialize(new { check = "Danser", narration = "…", actions = Array.Empty<object>(), scene = "Le village" }),
            GmIn("Le village", "Vous dansez."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je danse.");

        Assert.Empty(outcome.PendingRolls);
        Assert.Contains("« check » : « Danser » n'est pas un test prévu ; valeurs possibles : « aucun », « Fouiller le moulin ».", provider.Requests[^1].Messages[^1].Content);
    }

    [Fact]
    public async Task ASceneThatIsNeitherCurrentNorAnExit_IsSentBackForCorrection()
    {
        // Servers without grammars may ignore the enum.
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("Le moulin", "Vous partez."),
            GmIn("Le village", "Vous restez au moulin."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je reste.");

        Assert.Equal("village", engine.Session.Adventure!.SceneId);
        var correction = provider.Requests[^1].Messages[^1].Content;
        Assert.Contains("« scene » : « Le moulin » n'est pas une valeur possible (« Le village », « Les bois », « La grotte »).", correction);
    }

    [Fact]
    public async Task EndingTheFinalScene_CompletesTheAdventure()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("La grotte", "Vous partez vers la grotte."),
            "Résumé du village.",
            Gm("La grotte est sombre."),
            Gm("Le rat est mort, le meunier vous remercie.", new { type = "end_chapter", title = "Le rat du moulin" }),
            "Résumé de la grotte.",
            "Résumé du chapitre.",
            Gm("Une nouvelle journée commence."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je vais à la grotte.");

        var outcome = await engine.PlayAsync("Je rentre au moulin.");

        Assert.True(engine.Session.Adventure!.Completed);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Aventure terminée : « Le rat du moulin »");
        Assert.Single(engine.Session.Log.OfType<AdventureCompleted>());

        // Free play afterwards: the prompt no longer details scenes, the answer has no scene field.
        await engine.PlayAsync("Je me repose.");
        var system = provider.Requests[^1].Messages[0].Content;
        Assert.Contains("L'aventure écrite est terminée", system);
        Assert.DoesNotContain("Scène en cours", system);
        Assert.DoesNotContain("\"scene\"", Schema(provider.Requests[^1]));
        Assert.Equal(new AdventureActions.SceneChange(null, false, null), AdventureActions.Resolve("Les bois", Sample, engine.Session.Adventure));
    }

    [Fact]
    public async Task ConcludingInTheSceneField_AsksForRewardsAndEndsTheChapter()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("La grotte", "Vous partez vers la grotte."),
            "Résumé du village.",
            GmIn("La grotte", "La grotte est sombre."),
            GmIn("(fin de l'aventure)", "Vous saluez le meunier."),
            Gm("Le meunier vous paie ; le moulin tourne de nouveau.", new { type = "gain_gold", amount = 50 }),
            "Résumé de la grotte.",
            "Résumé du chapitre.",
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je vais à la grotte.");

        var outcome = await engine.PlayAsync("Je rentre et je dis au revoir au meunier.");

        Assert.True(engine.Session.Adventure!.Completed);
        Assert.Contains("L'aventure se conclut. Applique maintenant par des actions les récompenses", provider.Requests[^3].Messages[^1].Content);
        Assert.Contains("Récompenses prévues : 50 pièces.", provider.Requests[^3].Messages[^1].Content);
        Assert.Equal(50, ((FakeCharacter)engine.Character).Current.Gold);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Fin du chapitre « Le rat du moulin ».");
        Assert.Equal(2, engine.Session.Story.Chapters.Count);
    }

    [Fact]
    public async Task ClosingTheAdventureQuestInTheFinalScene_ConcludesTheAdventure()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("La grotte", "Vous partez vers la grotte."),
            "Résumé du village.",
            GmIn("La grotte", "La grotte est sombre."),
            // The "scene" field forgets the end, but the quest is closed along with the reward.
            GmIn("La grotte", "Le meunier vous paie.", new { type = "gain_gold", amount = 50 },
                new { type = "update_quest", title = "Chasser le rat", status = "accomplie", note = "" }),
            Gm("Le moulin tourne de nouveau."),
            "Résumé de la grotte.",
            "Résumé du chapitre.",
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je vais à la grotte.");

        await engine.PlayAsync("Je rentre chez le meunier.");

        Assert.True(engine.Session.Adventure!.Completed);
        Assert.Equal(GmResponse.NarrationSchema.Name, provider.Requests[^3].JsonSchema?.Name); // epilogue only
        Assert.Equal(2, engine.Session.Story.Chapters.Count);
    }

    [Fact]
    public async Task Concluding_TellsWhatWasAlreadyGivenInTheFinalScene()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("La grotte", "Vous partez vers la grotte."),
            "Résumé du village.",
            GmIn("La grotte", "La grotte est sombre."),
            GmIn("La grotte", "Le meunier vous paie.", new { type = "gain_gold", amount = 50 }),
            GmIn("(fin de l'aventure)", "Vous saluez le meunier."),
            Gm("Le moulin tourne de nouveau."),
            "Résumé de la grotte.",
            "Résumé du chapitre.",
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je vais à la grotte.");
        await engine.PlayAsync("Je demande mon dû au meunier.");

        await engine.PlayAsync("Je dis au revoir au meunier.");

        Assert.Contains("Déjà reçu dans cette scène, ne le redonne pas : +50 or.", provider.Requests[^3].Messages[^1].Content);
    }

    [Fact]
    public async Task ConcludingWithRewards_OnlyAsksForAnEpilogue()
    {
        var provider = new ScriptedProvider([
            GmIn("Le village", "Le moulin grince."),
            GmIn("La grotte", "Vous partez vers la grotte."),
            "Résumé du village.",
            GmIn("La grotte", "La grotte est sombre."),
            JsonSerializer.Serialize(new { narration = "Le meunier vous paie.", actions = new object[] { new { type = "gain_gold", amount = 50 } }, scene = "(fin de l'aventure)" }),
            Gm("Le moulin tourne de nouveau.", new { type = "gain_gold", amount = 50 }),
            "Résumé de la grotte.",
            "Résumé du chapitre.",
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je vais à la grotte.");

        await engine.PlayAsync("Je rentre chez le meunier.");

        var epilogue = provider.Requests[^3];
        Assert.Equal(GmResponse.NarrationSchema.Name, epilogue.JsonSchema?.Name);
        Assert.Contains("ses récompenses sont appliquées", epilogue.Messages[^1].Content);
        Assert.Equal(50, ((FakeCharacter)engine.Character).Current.Gold); // the epilogue's action is ignored
        Assert.True(engine.Session.Adventure!.Completed);
        Assert.Equal(2, engine.Session.Story.Chapters.Count);
    }

    [Fact]
    public void Progress_SurvivesSaving()
    {
        var session = NewSession();
        session.Adventure!.SceneId = "woods";
        session.Adventure.Visited.Add("woods");

        var loaded = GameRepository.Deserialize(GameRepository.Serialize(session));

        Assert.Equal("woods", loaded.Adventure!.SceneId);
        Assert.Equal(["village", "woods"], loaded.Adventure.Visited);
        Assert.Equal("woods", new GameEngine(loaded, Rules, new ScriptedProvider([])).Session.Adventure!.SceneId);
    }

    [Fact]
    public void LoadingAnOldGameWhoseAdventureIsGone_Fails()
    {
        // Saved before games kept a copy of their adventure: it is looked up in the rule system.
        var json = System.Text.Json.Nodes.JsonNode.Parse(GameRepository.Serialize(NewSession()))!.AsObject();
        Assert.True(json.Remove("setting"));
        var session = GameRepository.Deserialize(json.ToJsonString());
        Assert.Null(session.Setting);
        Assert.NotNull(new GameEngine(session, Rules, new ScriptedProvider([])).Adventure);

        var ex = Assert.Throws<LocalizedException>(() => new GameEngine(session, new FakeRules(), new ScriptedProvider([])));
        Assert.Contains("test-adventure", ex.Text.English);
    }

    [Fact]
    public void AGameKeepsItsCopyOfTheAdventure()
    {
        var session = GameRepository.Deserialize(GameRepository.Serialize(NewSession()));

        // The adventure is no longer shipped by the system: the game plays its own copy.
        var engine = new GameEngine(session, new FakeRules(), new ScriptedProvider([]));

        Assert.Equal(Sample.Id, engine.Adventure!.Id);
        Assert.Equal(Sample.Scenes.Count, engine.Adventure.Scenes.Count);
        Assert.Equal("Investigation, DC 10", engine.Adventure.Scenes[0].Checks[0].Check.English);
        Assert.Equal(10, engine.Adventure.Scenes[0].Checks[0].Roll!.Value.GetProperty("dc").GetInt32());
        Assert.Equal("rat", engine.Adventure.Scenes[2].Encounters[0].Foes[0].Creature);
        Assert.Equal(Sample.Scenes[2].Encounters[0].Label, engine.Adventure.Scenes[2].Encounters[0].Label);
    }

    [Fact]
    public async Task FreePlay_HasNoAdventureAction()
    {
        var provider = new ScriptedProvider([Gm("Bonjour.")]);
        var session = GameSession.Create("free", "Libre", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 1);
        var engine = new GameEngine(session, Rules, provider);

        await engine.StartAsync();

        Assert.Null(engine.Adventure);
        Assert.DoesNotContain("\"scene\"", Schema(provider.Requests[0]));
        Assert.DoesNotContain("## Aventure", provider.Requests[0].Messages[0].Content);
    }

    private static string GmFull(string scene, string check, string narration, string[] intents, string[] remaining) =>
        JsonSerializer.Serialize(new { intents, scene, check, narration, actions = Array.Empty<object>(), remaining });

    [Fact]
    public async Task ADepartureNarratedAfterARoll_WithoutMoving_IsSentBackOnce()
    {
        string[] intents = ["fouiller le moulin", "aller à la grotte"];
        var provider = new ScriptedProvider([
            Gm("Le moulin grince."),
            GmFull("Le village", "Fouiller le moulin", "Vous fouillez.", intents, []),
            // Narrates the departure but stays in the village.
            GmFull("Le village", "aucun", "Des traces. Vous partez vers la grotte.", intents, []),
            GmFull("La grotte", "aucun", "Des traces. Vous partez.", intents, []),
            "Résumé du village.",
            GmIn("La grotte", "Le rat est là."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je fouille le moulin puis je vais à la grotte.");
        var outcome = await engine.RollAsync();

        Assert.Contains("ta narration fait partir le personnage vers « La grotte », mais « scene » reste « Le village »", provider.Requests[3].Messages[^1].Content);
        Assert.Equal("cave", engine.Session.Adventure!.SceneId);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "Le rat est là.");
    }

    [Fact]
    public async Task ADepartureNamedByTheExitCondition_WithoutMoving_IsSentBack()
    {
        // "droit" is only in the cave exit's condition ("Il va droit à la grotte"), not in the cave's title.
        var provider = new ScriptedProvider([
            Gm("Le moulin grince."),
            GmFull("Le village", "aucun", "Vous filez tout droit hors du village.", ["filer tout droit"], []),
            GmFull("La grotte", "aucun", "Vous filez.", ["filer tout droit"], []),
            "Résumé du village.",
            GmIn("La grotte", "Le rat est là."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je file tout droit, sans traîner.");

        Assert.Contains("ta narration fait partir le personnage vers « La grotte »", provider.Requests[2].Messages[^1].Content);
        Assert.Equal("cave", engine.Session.Adventure!.SceneId);
    }

    [Fact]
    public async Task APlaceNamedWithoutThePlayerGoingThere_OrLeftForLater_IsNoDeparture()
    {
        var provider = new ScriptedProvider([
            Gm("Le moulin grince."),
            GmFull("Le village", "aucun", "« Le rat vit dans la grotte », dit Jacques.", ["parler à Jacques"], []),
            GmFull("Le village", "aucun", "Jacques hoche la tête.", ["remercier Jacques", "aller à la grotte"], ["aller à la grotte"]),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je parle à Jacques.");
        await engine.PlayAsync("Je remercie Jacques puis je vais à la grotte.");

        Assert.Equal(3, provider.Requests.Count);
        Assert.Equal("village", engine.Session.Adventure!.SceneId);
    }

    [Fact]
    public void WhatAnNpcSaysOfTheNextPlace_IsNoDeparture()
    {
        var progress = AdventureProgress.Start(Sample);
        GmResponse Answer(string narration) => new(narration, []) { Scene = "Le village" };
        // The player asks about the cave and the miller answers: the narration names it only in his words.
        Assert.Null(AdventureActions.MissedSceneChange(Sample, progress, Answer("Jacques baisse la voix : « Le rat vit droit dans la grotte. »"),
            ["Je demande à Jacques s'il faut aller droit à la grotte."]));
        Assert.NotNull(AdventureActions.MissedSceneChange(Sample, progress, Answer("Vous filez droit vers la grotte."),
            ["Je vais droit à la grotte."]));
        // Indirect speech, recorded as told by the NPC.
        var told = new GmResponse("Jacques dit que le rat vit droit dans la grotte.", [GmAction.Create("npc_told", new { name = "Jacques", info = "Le rat vit droit dans la grotte." })]) { Scene = "Le village" };
        Assert.Null(AdventureActions.MissedSceneChange(Sample, progress, told, ["Je demande à Jacques s'il faut aller droit à la grotte."]));
        // Medium quality: without a word of motion in the sentence, an account is no departure.
        var account = Answer("Jacques raconte qu'autrefois, le rat vivait droit sous la grotte.");
        Assert.NotNull(AdventureActions.MissedSceneChange(Sample, progress, account, ["Je demande à Jacques ce qu'il sait de la grotte, droit au but."]));
        Assert.Null(AdventureActions.MissedSceneChange(Sample, progress, account, ["Je demande à Jacques ce qu'il sait de la grotte, droit au but."], motion: true));
        Assert.NotNull(AdventureActions.MissedSceneChange(Sample, progress, Answer("Vous filez droit vers la grotte."), ["Je vais droit à la grotte."], motion: true));
    }

    [Fact]
    public void APlannedCheckTheInputAttempts_ResolvedWithoutItsRoll_IsFound()
    {
        var progress = AdventureProgress.Start(Sample);
        GmResponse Answer(string check, IReadOnlyList<string>? remaining = null) => new("Vous trouvez des traces.", []) { Check = check, Remaining = remaining };

        var skipped = AdventureActions.SkippedCheck(Sample, progress, Answer("aucun"), ["Je fouille partout dans le moulin."]);
        Assert.StartsWith("le joueur semble tenter une action des tests prévus : « Fouiller le moulin » (Investigation, DD 10). S'il la tente vraiment maintenant, mets-la dans « check »", skipped?.French);
        // The check is asked, left for later, or the input shares a single word with it.
        Assert.Null(AdventureActions.SkippedCheck(Sample, progress, Answer("Fouiller le moulin"), ["Je fouille le moulin."]));
        Assert.Null(AdventureActions.SkippedCheck(Sample, progress, Answer("aucun", ["fouiller le moulin"]), ["Je fouille le moulin."]));
        Assert.Null(AdventureActions.SkippedCheck(Sample, progress, Answer("aucun"), ["Je regarde le moulin."]));
        // A question about it is not the attempt, a name is not what is attempted.
        Assert.Null(AdventureActions.SkippedCheck(Sample, progress, Answer("aucun"), ["Je demande à Jacques s'il a déjà fouillé le moulin."]));
        // Shared nouns without the check's verb are not the attempt.
        Assert.Null(AdventureActions.SkippedCheck(Sample, progress, Answer("aucun"), ["Je m'approche du moulin pour regarder la meule du moulin."]));
        // A check already rolled is not asked again.
        AdventureActions.UseCheck(Sample, progress, AdventureProgress.CheckKey("village", 0));
        Assert.Null(AdventureActions.SkippedCheck(Sample, progress, Answer("aucun"), ["Je fouille partout dans le moulin."]));
    }

    [Fact]
    public async Task TheSkippedCheckNet_IsForTheMediumQualityOnly()
    {
        async Task<ScriptedProvider> Play(GmQuality quality)
        {
            var provider = new ScriptedProvider([
                Gm("Le moulin grince."),
                GmFull("Le village", "aucun", "Vous trouvez des traces.", ["fouiller le moulin"], []),
                GmFull("Le village", "Fouiller le moulin", "Vous fouillez.", ["fouiller le moulin"], []),
            ]);
            var engine = new GameEngine(NewSession(), Rules, provider, options: new GameEngineOptions { Quality = quality });
            await engine.StartAsync();
            await engine.PlayAsync("Je fouille partout dans le moulin.");
            return provider;
        }

        var medium = await Play(GmQuality.Medium);
        Assert.Contains("le joueur semble tenter une action des tests prévus : « Fouiller le moulin »", medium.Requests[2].Messages[^1].Content);
        // The medium reminder: the player's freedom, what is left to discover.
        Assert.Contains("Liberté du joueur : raconte de Ana seulement ce que le joueur a annoncé", medium.Requests[1].Messages[^1].Content);
        Assert.Contains("Encore à découvrir dans cette scène", medium.Requests[1].Messages[^1].Content);
        var low = await Play(GmQuality.Low);
        Assert.Equal(2, low.Requests.Count);
        Assert.DoesNotContain("Liberté du joueur", low.Requests[1].Messages[^1].Content);
    }

    /// <summary>The sample with a hermit, Odilon, in the woods (an exit of the village).</summary>
    private static readonly Adventure WithHermit = Adventure.Parse(Json
        .Replace("\"He fears the dark.\" } }", "\"He fears the dark.\" } }, { \"id\": \"hermit\", \"name\": { \"fr\": \"Frère Odilon\", \"en\": \"Brother Odilon\" }, "
            + "\"description\": { \"fr\": \"Un ermite.\", \"en\": \"A hermit.\" } }")
        .Replace("\"A wolf.\" },", "\"A wolf.\" }, \"npcs\": [\"hermit\"],"));

    [Fact]
    public void ADeparture_IsAnnounced_ByAMotionTowardAnExit_EvenNamedInTheScenesNotes()
    {
        var adventure = Adventure.Parse(Json.Replace("\"Le meunier explique.\"", "\"Le meunier parle de la grotte.\""));
        var progress = AdventureProgress.Start(adventure);

        Assert.False(AdventureActions.LeadsAway(adventure, progress, "Je file vers la grotte."));
        Assert.True(AdventureActions.AnnouncesDeparture(adventure, progress, "Je file vers la grotte."));
        Assert.True(AdventureActions.AnnouncesDeparture(adventure, progress, "Je repars."));
        Assert.False(AdventureActions.AnnouncesDeparture(adventure, progress, "Je demande au meunier où est la grotte."));
        Assert.False(AdventureActions.AnnouncesDeparture(adventure, progress, "Je marche jusqu'au moulin."));
    }

    [Fact]
    public void AnNpcOfAnExitScene_PlayedOnTheSpot_IsCaught_NotWhenOnlyTalkedAbout()
    {
        Assert.Contains("hermit", WithHermit.Scenes[1].Npcs);
        var progress = AdventureProgress.Start(WithHermit);
        var world = new WorldState();
        GmResponse Answer(string narration) => new(narration, []) { Scene = "Le village" };
        LocalizedText? Check(string narration) => AdventureActions.ElsewhereNpc(WithHermit, progress, Answer(narration), world, Language.French);

        // Odilon speaks or acts in the village.
        Assert.NotNull(Check("Odilon se penche vers vous : « Le rat craint le feu. »"));
        Assert.NotNull(Check("« Le rat craint le feu », murmure Frère Odilon."));
        Assert.NotNull(Check("Derrière la haie, le vieil ermite Odilon : « Suivez-moi. »"));
        var english = Check("Brother Odilon leans closer. \"The rat fears fire.\"");
        Assert.Contains("Les bois", english![Language.French]);
        Assert.Contains("scene = \"The woods\"", english[Language.English]);
        // Talked about: by Jacques, who is here, in his words, or in a later sentence.
        Assert.Null(Check("Jacques hausse les épaules : « Odilon ? Il vit dans les bois. »"));
        Assert.Null(Check("Jacques parle d'Odilon : « Un brave homme. »"));
        Assert.Null(Check("Vous repensez à ce que l'on dit de l'ermite des bois, Odilon."));
        Assert.Null(Check("Odilon's hut lies somewhere in the woods."));
        // Saying he is not here, as the reminder asks.
        Assert.Null(Check("Odilon n'est pas là. Sa cabane est dans les bois."));
        Assert.Null(Check("Odilon isn't here: his hut lies in the woods."));
        // Jack, who is here, tells of Odilon (Claude Haiku: Osric telling of Pell, "Osric's gaze").
        Assert.Null(Check("\"Odilon is a fine fellow.\" Asked what else Odilon sold him, Jack's gaze goes to the counter."));
        // Going to the woods: no net.
        Assert.Null(AdventureActions.ElsewhereNpc(WithHermit, progress, new GmResponse("Odilon vous attend.", []) { Scene = "Les bois" }, world, Language.French));
        // Odilon following the character is here.
        world.Npcs.Add(new Npc { Id = "odilon", Name = "Frère Odilon", Description = "Un ermite.", Following = true });
        Assert.Null(Check("Odilon se penche vers vous : « Le rat craint le feu. »"));
    }

    [Fact]
    public async Task TheElsewhereNpcNet_AndReminder_AreForTheMediumQualityOnly()
    {
        var rules = new FakeRules { Adventures = [WithHermit] };
        async Task<ScriptedProvider> Play(GmQuality quality)
        {
            var provider = new ScriptedProvider([
                Gm("Le moulin grince."),
                GmFull("Le village", "aucun", "Odilon sourit : « Le rat craint le feu. »", ["parler à Odilon"], []),
                GmFull("Le village", "aucun", "Jacques vous apprend que l'ermite Odilon vit dans les bois.", ["parler à Odilon"], []),
            ]);
            var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
                Language.French, seed: 7, adventure: WithHermit);
            var engine = new GameEngine(session, rules, provider, options: new GameEngineOptions { Quality = quality });
            await engine.StartAsync();
            await engine.PlayAsync("Je vais parler à Odilon.");
            return provider;
        }

        var medium = await Play(GmQuality.Medium);
        Assert.Contains("Ailleurs dans l'aventure, pas ici : Frère Odilon (scène « Les bois »)", medium.Requests[1].Messages[^1].Content);
        Assert.Contains("ta narration fait parler ou agir ici Frère Odilon", medium.Requests[2].Messages[^1].Content);
        var low = await Play(GmQuality.Low);
        Assert.Equal(2, low.Requests.Count);
        Assert.DoesNotContain("Ailleurs dans l'aventure", low.Requests[1].Messages[^1].Content);
    }

    [Fact]
    public void ToDiscover_NamesTheScenesNpcsNotMet_AndWhatIsHiddenHere()
    {
        var progress = AdventureProgress.Start(Sample);
        var world = new WorldState { CurrentLocationId = "mill" };
        world.Locations.Add(new Location { Id = "mill", Name = "Moulin", Description = "Un vieux moulin.", Items = [new PlacedItem("Clé", Spot: "sous la meule", Hidden: true)] });

        Assert.Equal("Encore à découvrir dans cette scène (PNJ de la scène pas encore rencontrés : Jacques ; caché ici : quelque chose sous la meule) : "
            + "ne le révèle pas de toi-même, mais fais-le exister quand le joueur s'intéresse aux gens ou aux lieux, et offre parfois une piste vers lui dans « suggestions ».",
            AdventureActions.ToDiscover(Sample, progress, world, Language.French));
        world.Npcs.Add(new Npc { Id = "jacques", Name = "Jacques", Description = "Le meunier.", Met = true });
        world.Locations[0].Items.Clear();
        Assert.Equal("", AdventureActions.ToDiscover(Sample, progress, world, Language.French));
    }

    [Fact]
    public async Task InMediumQuality_ANewScene_SaysTheMomentItStartsAt()
    {
        static string SceneStart(string startTime) => JsonSerializer.Serialize(new Dictionary<string, object>
            { [OpeningConditions.TimeField] = startTime, ["narration"] = "La nuit est tombée sur la grotte.", ["actions"] = Array.Empty<object>(), ["scene"] = "La grotte" });

        async Task<(GameEngine Engine, ScriptedProvider Provider)> Play(GmQuality quality, string startTime)
        {
            var provider = new ScriptedProvider([
                Gm("Le moulin grince."),
                GmIn("La grotte", "Vous partez droit vers la grotte."),
                "Résumé du village.",
                SceneStart(startTime),
            ]);
            var engine = new GameEngine(NewSession(), Rules, provider, options: new GameEngineOptions { Quality = quality });
            await engine.StartAsync();
            await engine.PlayAsync("Je vais droit à la grotte.");
            return (engine, provider);
        }

        // The scene ends after its default hour (9 am), the cave's notes say night: 11 pm the same day.
        var (engine, provider) = await Play(GmQuality.Medium, "nuit");
        Assert.Equal(23 * 60, engine.Session.Story.Time);
        Assert.Contains($"\"{OpeningConditions.TimeField}\"", provider.Requests[3].JsonSchema!.Schema.GetRawText());
        Assert.Contains("Champ « start_time » (avant la narration) : le moment de la journée où commence cette nouvelle scène", provider.Requests[3].Messages[^1].Content);
        // A moment just past is the current one, not tomorrow's; the low quality asks nothing.
        Assert.Equal(9 * 60, (await Play(GmQuality.Medium, "matin")).Engine.Session.Story.Time);
        var low = await Play(GmQuality.Low, "nuit");
        Assert.Equal(9 * 60, low.Engine.Session.Story.Time);
        Assert.DoesNotContain(OpeningConditions.TimeField, low.Provider.Requests[3].JsonSchema!.Schema.GetRawText());
    }

    [Fact]
    public void OpenGoals_AreTheScenesPlannedRewardsStillToEarn_UntilTheSceneDrags()
    {
        var adventure = Adventure.Parse(Json.Replace("\"clues\": [ { \"fr\": \"Des traces",
            "\"plannedRewards\": [ { \"label\": { \"fr\": \"Meunier rassuré\", \"en\": \"Miller reassured\" }, \"grants\": [ { \"type\": \"gain_xp\", \"amount\": 50 } ] } ], \"clues\": [ { \"fr\": \"Des traces"));
        var progress = AdventureProgress.Start(adventure);

        Assert.StartsWith("Objectifs encore ouverts dans cette scène : « Meunier rassuré ». Tant que le joueur ne dit pas partir, la première de tes « suggestions »",
            AdventureActions.OpenGoals(adventure, progress, Language.French, sceneInputs: 2));
        Assert.Equal("", AdventureActions.OpenGoals(adventure, progress, Language.French, AdventureActions.StalledSceneNudge));
        progress.Used.Add(AdventureProgress.RewardKey("village", 0));
        Assert.Equal("", AdventureActions.OpenGoals(adventure, progress, Language.French, sceneInputs: 2));
    }

    [Fact]
    public async Task AFinalSceneThatDragsOn_IsConcludedByTheEngine()
    {
        var responses = new List<string> { Gm("Le moulin grince."), GmIn("La grotte", "Vous filez droit vers la grotte."), "Résumé du village.", GmIn("La grotte", "La grotte est humide.") };
        for (int i = 0; i < AdventureActions.FinalSceneLimit; i++)
            responses.Add(GmIn("La grotte", "Rien ne bouge."));
        responses.AddRange([Gm("Épilogue : le meunier vous remercie."), "Résumé de la grotte.", "Résumé du chapitre.", "Résumé.", "Résumé."]);
        var provider = new ScriptedProvider(responses);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je vais droit à la grotte.");

        for (int i = 1; i < AdventureActions.FinalSceneLimit; i++)
            await engine.PlayAsync("J'attends.");
        Assert.False(engine.Session.Adventure!.Completed);

        var outcome = await engine.PlayAsync("J'attends encore.");
        Assert.True(engine.Session.Adventure!.Completed);
        Assert.Contains(outcome.Outputs, o => o.Text.French == "La dernière scène s'achève : l'aventure se conclut.");
        Assert.Contains(engine.Session.Log.OfType<ActionApplied>(), a => a.Type == EngineActions.FinalScene);
    }

    [Fact]
    public void LeadsAway_TellsADepartureFromAnActionHere()
    {
        var progress = AdventureProgress.Start(Sample);
        Assert.True(AdventureActions.LeadsAway(Sample, progress, "Quitter le village sans attendre"));
        Assert.True(AdventureActions.LeadsAway(Sample, progress, "Filer vers la grotte"));
        Assert.True(AdventureActions.LeadsAway(Sample, progress, "Head back to the woods"));
        Assert.False(AdventureActions.LeadsAway(Sample, progress, "Fouiller le moulin"));
        Assert.False(AdventureActions.LeadsAway(Sample, progress, "Demander au meunier ce qu'il a vu"));
    }

    /// <summary>
    /// Once a scene has lasted <see cref="AdventureActions.ForcedProgressAfter"/> inputs, the engine offers its exits; the
    /// player picks one and the engine moves on to it, the GM presenting the new scene.
    /// </summary>
    [Fact]
    public async Task AStalledScene_OffersTheEnginesWayOn_AndTakesTheExitChosen()
    {
        int limit = AdventureActions.ForcedProgressAfter(Sample.Scenes[0]);
        var responses = new List<string> { Gm("Le moulin grince.") };
        for (int i = 0; i < limit; i++)
            responses.Add(GmIn("Le village", "Le meunier hausse les épaules."));
        responses.AddRange(["Résumé du village.", GmIn("La grotte", "La grotte est humide.")]);
        var provider = new ScriptedProvider(responses);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        for (int i = 0; i < limit - 1; i++)
            await engine.PlayAsync("Je pose encore une question.");
        Assert.Empty(engine.ProgressOptions);

        await engine.PlayAsync("Je pose encore une question.");
        var options = engine.ProgressOptions;
        Assert.Equal(["exit:woods", "exit:cave"], options.Select(o => o.Id));
        Assert.Equal("Passer à : La grotte", options[1].Label.French);
        Assert.Equal("Move on to: La grotte", options[1].Label.English); // names in the game's language
        Assert.Equal("Prévu quand : Il va droit à la grotte.", options[1].Hint!.French);
        await Assert.ThrowsAsync<LocalizedException>(() => engine.ForceProgressAsync("exit:nowhere"));

        int turn = engine.Session.Turn;
        var outcome = await engine.ForceProgressAsync("exit:cave");

        Assert.Equal("cave", engine.Session.Adventure!.SceneId);
        Assert.Equal(turn + 1, engine.Session.Turn);
        Assert.Equal("Le moteur fait avancer l'histoire — Passer à : La grotte", outcome.Outputs[0].Text.French);
        Assert.Contains(outcome.Outputs, o => o.Kind == GameOutputKind.Narration && o.Text.French == "La grotte est humide.");
        Assert.Contains(GameHistory.Replay(engine.Session), o => o.Text.French == "Le moteur fait avancer l'histoire — Passer à : La grotte");
        Assert.Contains("le moteur fait avancer l'histoire ; le personnage quitte cette scène pour « La grotte »", provider.Requests[^2].Messages[^1].Content);
        Assert.Empty(engine.ProgressOptions);
    }

    [Fact]
    public void AStalledFinalScene_OffersTheConclusion()
    {
        var session = NewSession();
        session.Adventure!.SceneId = "cave";
        session.Log.Add(new AdventureSceneStarted("cave", Sample.Scenes[2].Title));
        for (int i = 0; i < AdventureActions.ForcedProgressAfter(Sample.Scenes[2]); i++)
            session.Log.Add(new PlayerActed("J'attends."));
        var engine = new GameEngine(session, Rules, new ScriptedProvider([]));
        Assert.Equal(["end"], engine.ProgressOptions.Select(o => o.Id));
        Assert.Equal("Conclure l'aventure", engine.ProgressOptions[0].Label.French);
    }
}
