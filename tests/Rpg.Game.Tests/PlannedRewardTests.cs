using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Planned rewards of adventure scenes (<see cref="AdventureReward"/>): named by the GM, granted once by the engine.</summary>
public class PlannedRewardTests
{
    private const string Json = """
        // Two scenes: the camp (a wolf, three planned rewards) → the end (final, its reward and the idol's description).
        {
          "id": "reward-adventure",
          "title": { "fr": "L'idole", "en": "The idol" },
          "summary": { "fr": "Une idole.", "en": "An idol." },
          "hook": { "fr": "Rapporter l'idole.", "en": "Bring the idol back." },
          "background": { "fr": "L'idole protège le camp.", "en": "The idol protects the camp." },
          "scenes": [
            { "id": "camp", "title": { "fr": "Le camp", "en": "The camp" }, "goal": { "fr": "Passer le loup.", "en": "Get past the wolf." },
              "notes": { "fr": "Un loup garde l'autel.", "en": "A wolf guards the altar." },
              "location": { "name": { "fr": "Camp", "en": "Camp" }, "description": { "fr": "Un camp.", "en": "A camp." } },
              "encounters": [ { "name": { "fr": "Le loup", "en": "The wolf" }, "description": { "fr": "Le loup.", "en": "The wolf." }, "foes": [ { "creature": "wolf" } ] } ],
              "plannedRewards": [
                { "label": { "fr": "Loup évité", "en": "Wolf avoided" }, "grants": [{ "type": "gain_xp", "amount": 50 }], "avoids": "Le loup" },
                { "label": { "fr": "Idole posée sur l'autel", "en": "Idol put on the altar" }, "grants": [{ "type": "gain_xp", "amount": 100 }], "item": "idol" },
                { "label": { "fr": "Piste trouvée", "en": "Trail found" }, "grants": [{ "type": "gain_gold", "amount": 5 }] }
              ],
              "exits": [ { "scene": "end", "when": { "fr": "Il repart.", "en": "They leave." } } ] },
            { "id": "end", "title": { "fr": "La fin", "en": "The end" }, "goal": { "fr": "Rentrer.", "en": "Go home." },
              "notes": { "fr": "Le village fête le héros.", "en": "The village celebrates." },
              "items": [ { "id": "idol", "name": { "fr": "Idole de jade", "en": "Jade Idol" }, "hidden": true, "spot": { "fr": "sous la table", "en": "under the table" } } ],
              "plannedRewards": [
                { "label": { "fr": "Retour au village", "en": "Back at the village" }, "grants": [{ "type": "gain_gold", "amount": 30 }, { "type": "gain_xp", "amount": 40 }] }
              ],
              "rewards": { "fr": "Le maire offre un repas.", "en": "The mayor offers a meal." } }
          ]
        }
        """;

    private static readonly Adventure Sample = Adventure.Parse(Json);
    private static readonly FakeRules Rules = new() { Adventures = [Sample], WithXp = true };

    private static GameSession NewSession(IReadOnlyList<string>? items = null) =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0, Items: items))),
            Language.French, seed: 7, adventure: Sample);

    private static string Gm(string scene, string narration, string[]? rewards = null, params object[] actions) =>
        JsonSerializer.Serialize(new { scene, narration, actions, rewards = rewards ?? [] });

    private static FakeCharacter.State Ana(GameEngine engine) => ((FakeCharacter)engine.Character).Current;

    private static string SchemaOf(LlmRequest request) => request.JsonSchema!.Schema.GetRawText();

    [Fact]
    public void Sample_IsValid() => Assert.Empty(Sample.Validate(Rules));

    [Fact]
    public void Validation_ChecksGrantsItemsAndFights()
    {
        var broken = Adventure.Parse(Json
            .Replace("\"avoids\": \"Le loup\"", "\"avoids\": \"Le dragon\"")
            .Replace("\"item\": \"idol\"", "\"item\": \"crown\"")
            .Replace("{ \"type\": \"gain_gold\", \"amount\": 5 }", "{ \"type\": \"record_fact\", \"fact\": \"x\" }")
            .Replace("\"Retour au village\"", "\"Loup évité\""));

        var errors = broken.Validate(Rules);

        Assert.Contains(errors, e => e.Contains("avoids \"Le dragon\", which is not a planned fight"));
        Assert.Contains(errors, e => e.Contains("needs the unknown item \"crown\""));
        Assert.Contains(errors, e => e.Contains("grants \"record_fact\", which is not an action of the rule system"));
        Assert.DoesNotContain(errors, e => e.Contains("two planned rewards")); // same label in another scene: allowed
    }

    [Fact]
    public async Task ANamedReward_IsGrantedOnce_AndLeavesTheChoices()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Vous trouvez la piste.", ["Piste trouvée"]),
            Gm("Le camp", "Encore la piste.", ["Piste trouvée"]),
            Gm("Le camp", "Le loup grogne."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        Assert.Contains("\"rewards\"", SchemaOf(provider.Requests[0]));

        await engine.PlayAsync("Je cherche des traces.");
        Assert.Equal(5, Ana(engine).Gold);
        Assert.Contains(AdventureProgress.RewardKey("camp", 2), engine.Session.Adventure!.Used);
        Assert.Contains(engine.Session.Log.OfType<ActionApplied>(), a => a.Type == "gain_gold" && a.Action?.GetText("reason") == null);

        await engine.PlayAsync("Je cherche encore.");
        Assert.Equal(5, Ana(engine).Gold);
        Assert.Contains("« Piste trouvée » n'est pas une récompense prévue encore à donner", provider.Requests[^1].Messages[^1].Content);
        Assert.DoesNotContain("Piste trouvée", SchemaOf(provider.Requests[^1]));
        Assert.Equal(["Loup évité", "Idole posée sur l'autel"], AdventureActions.RewardChoices(Sample, engine.Session.Adventure!, Language.French));
    }

    [Fact]
    public void AReward_AvoidingAFight_IsLostOnceTheFightStarted()
    {
        var progress = AdventureProgress.Start(Sample);
        Assert.Contains("Loup évité", AdventureActions.RewardChoices(Sample, progress, Language.French)!);

        progress.Used.Add(AdventureProgress.FightKey("camp", 0));

        Assert.DoesNotContain("Loup évité", AdventureActions.RewardChoices(Sample, progress, Language.French)!);
        Assert.Contains("« Loup évité » (sans le combat « Le loup ») → gain_xp 50 — perdue (le combat a eu lieu)",
            AdventureActions.Prompt(Sample, progress, Rules, Language.French, NewSession().World));
    }

    [Fact]
    public void AFightAlreadyFought_IsNoLongerOffered_ButNamedAsDone()
    {
        var progress = AdventureProgress.Start(Sample);
        Assert.Contains("Combats possibles", AdventureActions.Prompt(Sample, progress, Rules, Language.French, NewSession().World));
        Assert.Contains("Champ « fight »", AdventureActions.Reminder(Sample, progress, Language.French));

        progress.Used.Add(AdventureProgress.FightKey("camp", 0));

        var prompt = AdventureActions.Prompt(Sample, progress, Rules, Language.French, NewSession().World);
        Assert.DoesNotContain("Combats possibles", prompt);
        Assert.Contains("Combats prévus déjà livrés dans cette scène (ne les relance pas) : « Le loup ».", prompt);
        var reminder = AdventureActions.Reminder(Sample, progress, Language.English);
        Assert.DoesNotContain("\"fight\" field", reminder);
        Assert.Contains("Planned fights already fought in this scene (do not start them again): \"The wolf\".", reminder);
    }

    [Fact]
    public async Task AnItemReward_NeedsTheItemPutDownHere()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel.", null, new { type = "change_location", location = "Camp", description = "Un camp." }),
            Gm("Le camp", "Vous posez l'idole.", ["Idole posée sur l'autel"]),
            Gm("Le camp", "Vous posez l'idole sur l'autel.", ["Idole posée sur l'autel"],
                new { type = "leave_item", item = "Idole de jade", quantity = 1, where = "sur l'autel" }),
        ]);
        var engine = new GameEngine(NewSession(items: ["Idole de jade"]), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je pose l'idole sur l'autel.");

        Assert.Contains("demande que « Idole de jade » soit posé ici", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal(100, Ana(engine).Xp);
        Assert.Equal("Idole de jade", Assert.Single(engine.Session.World.CurrentLocation!.Items).Name);
    }

    [Fact]
    public async Task LeavingWithRewardsLeft_AsksOnce_ThenTheyAreForgone()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("La fin", "Vous repartez.", ["Piste trouvée"]),
            Gm("La fin", "Vous repartez.", ["Piste trouvée"]),
            "Résumé.",
            Gm("La fin", "Le village vous accueille."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je repars.");

        var rejected = Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Equal([GmAnswerRejected.MissedRewards], rejected.Nets);
        Assert.Contains("sans attribuer ces récompenses prévues : « Loup évité », « Idole posée sur l'autel »", rejected.Errors.Single());
        Assert.Equal("end", engine.Session.Adventure!.SceneId);
        Assert.Equal(5, Ana(engine).Gold);
        var forgone = Assert.Single(engine.Session.Log.OfType<RewardsForgone>());
        Assert.Equal(["Loup évité", "Idole posée sur l'autel"], forgone.Labels.Select(l => l.French));
    }

    [Fact]
    public async Task LeavingWithRewardsLeft_AfterAPlannedFightWon_SaysTheFightWasWon()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("La fin", "Vous repartez.", ["Piste trouvée"]),
            Gm("La fin", "Vous repartez.", ["Piste trouvée"]),
            "Résumé.",
            Gm("La fin", "Le village vous accueille."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        engine.Session.Adventure!.Used.Add(AdventureProgress.FightKey("camp", 0));

        await engine.PlayAsync("Je repars.");

        var error = Assert.Single(Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Errors);
        Assert.Contains("sans attribuer ces récompenses prévues : « Idole posée sur l'autel ».", error);
        Assert.Contains("Le combat prévu « Le loup » a été gagné dans cette scène", error);
    }

    [Fact]
    public async Task MediumQuality_ADepartureThePlayerAnnounces_ListsTheOpenRewards_InsteadOfTheNet()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("La fin", "Vous repartez.", ["Piste trouvée"]),
            "Résumé.",
            Gm("La fin", "Le village vous accueille."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider, options: new GameEngineOptions { Quality = GmQuality.Medium });
        await engine.StartAsync();

        await engine.PlayAsync("Je repars.");

        Assert.Contains("Le joueur semble quitter cette scène alors que ces récompenses prévues sont encore ouvertes : « Loup évité » ; « Idole posée sur l'autel » ; « Piste trouvée »",
            provider.Requests[1].Messages[^1].Content);
        Assert.Empty(engine.Session.Log.OfType<GmAnswerRejected>());
        Assert.Equal("end", engine.Session.Adventure!.SceneId);
        Assert.Equal(5, Ana(engine).Gold);
        Assert.Equal(["Loup évité", "Idole posée sur l'autel"], Assert.Single(engine.Session.Log.OfType<RewardsForgone>()).Labels.Select(l => l.French));
    }

    [Fact]
    public async Task MediumQuality_ADepartureTheGmDecides_StillGoesThroughTheNet()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("La fin", "Le loup s'enfuit, vous repartez."),
            Gm("La fin", "Le loup s'enfuit, vous repartez.", ["Loup évité"]),
            "Résumé.",
            Gm("La fin", "Le village vous accueille."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider, options: new GameEngineOptions { Quality = GmQuality.Medium });
        await engine.StartAsync();

        await engine.PlayAsync("Je salue le loup.");

        Assert.DoesNotContain("Le joueur semble quitter cette scène", provider.Requests[1].Messages[^1].Content);
        Assert.Equal([GmAnswerRejected.MissedRewards], Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Nets);
        Assert.Equal(50, Ana(engine).Xp);
    }

    [Fact]
    public async Task TheRewardsNet_StillAsks_AfterAnotherNetSentTheFirstAnswerBack()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("La fin", "Vous prenez le trésor et repartez."),                                             // missed intent (FakeCharacter: "trésor")
            """{ "intents": [{ "text": "prendre le trésor", "kind": "take" }, { "text": "repartir", "kind": "go" }] }""",
            Gm("La fin", "Vous prenez le trésor et repartez.", null, new { type = "gain_gold", amount = 3 }), // rewards net
            Gm("La fin", "Vous prenez le trésor et repartez.", null, new { type = "gain_gold", amount = 3 }), // sent back: forgone
            "Résumé.",
            Gm("La fin", "Le village vous accueille."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider, options: new GameEngineOptions { ReadIntents = true });
        await engine.StartAsync();

        await engine.PlayAsync("Je prends le trésor et je repars.");

        Assert.Equal([[GmAnswerRejected.MissedIntent], [GmAnswerRejected.MissedRewards]],
            engine.Session.Log.OfType<GmAnswerRejected>().Select(r => r.Nets.ToArray()).ToArray());
        Assert.Equal("end", engine.Session.Adventure!.SceneId);
        Assert.Equal(3, Assert.Single(engine.Session.Log.OfType<RewardsForgone>()).Labels.Count);
    }

    [Fact]
    public async Task PlannedOnlyActions_AreRefused_AndLeftOutOfTheSchema()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Bravo.", null, new { type = "gain_xp", amount = 500, reason = "bravo" }),
            Gm("Le camp", "Bravo."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je salue le loup.");

        Assert.Equal(0, Ana(engine).Xp);
        Assert.Contains("gain_xp : pendant cette aventure, cela ne vient que des récompenses prévues", provider.Requests[^1].Messages[^1].Content);
        Assert.DoesNotContain("\"gain_xp\"", SchemaOf(provider.Requests[^1]));
        Assert.DoesNotContain("Gagne des PX.", provider.Requests[^1].Messages[0].Content); // not in the action catalog
    }

    [Fact]
    public async Task ConcludingTheAdventure_OffersTheFinalRewards()
    {
        var session = NewSession();
        session.Adventure!.SceneId = "end";
        var provider = new ScriptedProvider([
            Gm("La fin", "Le village vous accueille."),
            Gm(AdventureActions.EndLabel.French, "Vous saluez tout le monde."),
            Gm(AdventureActions.EndLabel.French, "Le maire vous paie, puis la fête dure jusqu'à l'aube.", ["Retour au village"]),
            "Résumé.",
            "Résumé du chapitre.",
        ]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je fais mes adieux.");

        Assert.True(engine.Session.Adventure!.Completed);
        Assert.Contains("Récompenses prévues encore à donner", provider.Requests[2].Messages[^1].Content);
        Assert.Contains("Retour au village", SchemaOf(provider.Requests[2]));
        Assert.Equal((30, 40), (Ana(engine).Gold, Ana(engine).Xp));
        Assert.Empty(engine.Session.Log.OfType<RewardsForgone>());
    }

    [Fact]
    public async Task AConclusionLeavingOutTheFinalRewards_IsAskedOnce()
    {
        // Qwen4 paid a smaller sum itself instead of naming the final reward the engine listed.
        var session = NewSession();
        session.Adventure!.SceneId = "end";
        var provider = new ScriptedProvider([
            Gm("La fin", "Le village vous accueille."),
            Gm(AdventureActions.EndLabel.French, "Vous saluez tout le monde."),
            Gm(AdventureActions.EndLabel.French, "Le maire vous donne quelques pièces.", null, new { type = "gain_gold", amount = 15 }),
            Gm(AdventureActions.EndLabel.French, "Le maire vous paie, puis la fête dure jusqu'à l'aube.", ["Retour au village"]),
            "Résumé.",
            "Résumé du chapitre.",
        ]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je fais mes adieux.");

        Assert.Contains("l'aventure se conclut sans ces récompenses prévues : « Retour au village »", provider.Requests[3].Messages[^1].Content);
        Assert.Equal([GmAnswerRejected.MissedRewards], Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Nets);
        Assert.Equal((30, 40), (Ana(engine).Gold, Ana(engine).Xp));
        Assert.Empty(engine.Session.Log.OfType<RewardsForgone>());
    }

    [Fact]
    public async Task AConclusionSentBackUnchanged_ForgoesTheFinalRewards()
    {
        var session = NewSession();
        session.Adventure!.SceneId = "end";
        var unchanged = Gm(AdventureActions.EndLabel.French, "Le héros repart sans rien demander.");
        var provider = new ScriptedProvider([
            Gm("La fin", "Le village vous accueille."),
            Gm(AdventureActions.EndLabel.French, "Vous saluez tout le monde."),
            unchanged, unchanged,
            "Résumé.",
            "Résumé du chapitre.",
        ]);
        var engine = new GameEngine(session, Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je fais mes adieux.");

        Assert.True(engine.Session.Adventure!.Completed);
        Assert.Equal((0, 0), (Ana(engine).Gold, Ana(engine).Xp));
        Assert.Single(engine.Session.Log.OfType<RewardsForgone>());
    }

    [Fact]
    public async Task AFinalRewardPaidByHand_IsNotPaidAgainByTheConclusion()
    {
        // Money only: XP by hand are refused during an adventure.
        var adventure = Adventure.Parse(Json.Replace(", { \"type\": \"gain_xp\", \"amount\": 40 }", ""));
        var rules = new FakeRules { Adventures = [adventure], WithXp = true };
        var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: adventure);
        session.Adventure!.SceneId = "end";
        var byHand = Gm(AdventureActions.EndLabel.French, "Le maire vous paie.", null, new { type = "gain_gold", amount = 30 });
        var provider = new ScriptedProvider([
            Gm("La fin", "Le village vous accueille."),
            byHand, byHand,
            Gm("La fin", "La fête dure jusqu'à l'aube."),
            "Résumé.",
            "Résumé du chapitre.",
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je fais mes adieux.");

        Assert.True(engine.Session.Adventure!.Completed);
        Assert.Equal(30, Ana(engine).Gold);
        Assert.DoesNotContain(provider.Requests.Skip(3), r => r.JsonSchema is not null && SchemaOf(r).Contains("Retour au village"));
        Assert.Empty(engine.Session.Log.OfType<RewardsForgone>());
    }

    /// <summary>The final scene with two ways of one choice, both paying 10, and the game standing in it.</summary>
    private static (GameSession Session, FakeRules Rules) ChoiceGame()
    {
        var adventure = Adventure.Parse(Json.Replace(
            """{ "label": { "fr": "Retour au village", "en": "Back at the village" }, "grants": [{ "type": "gain_gold", "amount": 30 }, { "type": "gain_xp", "amount": 40 }] }""",
            """
            { "label": { "fr": "Vérité dite", "en": "Truth told" }, "grants": [{ "type": "gain_gold", "amount": 10 }], "choice": "truth" },
            { "label": { "fr": "Secret gardé", "en": "Secret kept" }, "grants": [{ "type": "gain_gold", "amount": 10 }], "choice": "truth" }
            """));
        var rules = new FakeRules { Adventures = [adventure], WithXp = true };
        Assert.Empty(adventure.Validate(rules));
        var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: adventure);
        session.Adventure!.SceneId = "end";
        return (session, rules);
    }

    [Fact]
    public async Task OneWayOfAChoice_ClosesTheOther_AndTheConclusionDoesNotAskForIt()
    {
        var (session, rules) = ChoiceGame();
        var provider = new ScriptedProvider([
            Gm("La fin", "Le maire vous interroge."),
            Gm("La fin", "Vous dites tout ; il vous paie.", ["Vérité dite"]),
            Gm(AdventureActions.EndLabel.French, "Vous partez."),
            Gm("La fin", "La fête dure jusqu'à l'aube."),
            "Résumé.",
            "Résumé du chapitre.",
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je dis la vérité.");
        Assert.Null(AdventureActions.RewardChoices(engine.Adventure!, session.Adventure!, Language.French));
        await engine.PlayAsync("Je fais mes adieux.");

        Assert.True(session.Adventure!.Completed);
        Assert.Equal(10, Ana(engine).Gold);
        Assert.Empty(session.Log.OfType<GmAnswerRejected>());
        Assert.DoesNotContain(provider.Requests.Skip(2), r => r.Messages[^1].Content.Contains("« Secret gardé »") && r.Messages[^1].Content.Contains("mets dans « rewards »"));
    }

    [Fact]
    public async Task ARewardNamedAndPaidByHandInOneAnswer_IsGivenOnce()
    {
        var (session, rules) = ChoiceGame();
        // Sent back once by the net, and kept as it is.
        var both = Gm("La fin", "Il vous paie.", ["Secret gardé"], new { type = "gain_gold", amount = 10 });
        var provider = new ScriptedProvider([Gm("La fin", "Le maire vous interroge."), both, both]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je me tais.");

        Assert.Equal(10, Ana(engine).Gold);
        Assert.Single(session.Log.OfType<ActionRejected>());
    }

    [Fact]
    public async Task BothWaysOfAChoice_AreRefused()
    {
        var (session, rules) = ChoiceGame();
        var provider = new ScriptedProvider([
            Gm("La fin", "Le maire vous interroge."),
            Gm("La fin", "Il vous paie deux fois.", ["Vérité dite", "Secret gardé"]),
            Gm("La fin", "Il vous paie.", ["Secret gardé"]),
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je me tais.");

        Assert.Contains("sont les deux issues d'un même choix", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal(10, Ana(engine).Gold);
    }

    /// <summary>The GM asks the question and concludes all the same: the player answers first. Concluding a second time is its right.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AConclusionKeptBeforeThePlayerChose_Waits_Once(bool chooses)
    {
        var (session, rules) = ChoiceGame();
        var concluded = Gm(AdventureActions.EndLabel.French, "Le maire attend votre réponse.");
        var provider = new ScriptedProvider([Gm("La fin", "Le maire vous interroge."), concluded, concluded,
            .. chooses ? new[] { Gm(AdventureActions.EndLabel.French, "Il hoche la tête.", ["Vérité dite"]) } : [concluded, concluded],
            Gm("La fin", "La fête dure jusqu'à l'aube."), .. chooses ? Array.Empty<string>() : [Gm("La fin", "La fête dure jusqu'à l'aube.")], "Résumé.", "Résumé du chapitre."]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();

        var outcome = await engine.PlayAsync("Je salue le maire.");

        Assert.False(session.Adventure!.Completed);
        Assert.Equal(["Vérité dite", "Secret gardé"], session.Suggestions);
        Assert.Contains(outcome.Outputs, o => o.Text.French.Contains("attend votre réponse"));

        await engine.PlayAsync(chooses ? "Vérité dite" : "Je hausse les épaules.");

        Assert.Contains(provider.Requests[3].Messages, r => r.Content.Contains("le joueur choisit d'abord, « Vérité dite » ou « Secret gardé »"));
        Assert.True(session.Adventure.Completed);
        Assert.Equal(chooses ? 10 : 0, Ana(engine).Gold);
    }

    [Fact]
    public async Task ConcludingBeforeThePlayerChose_IsSentBackOnce()
    {
        var (session, rules) = ChoiceGame();
        var provider = new ScriptedProvider([
            Gm("La fin", "Le maire vous accueille."),
            Gm(AdventureActions.EndLabel.French, "Tout est bien qui finit bien."),
            Gm("La fin", "Le maire demande ce qui s'est passé."),
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je salue le maire.");

        Assert.Contains("conclut l'aventure sans que le joueur ait fait son choix : « Vérité dite » ou « Secret gardé »", provider.Requests[^1].Messages[^1].Content);
        Assert.False(session.Adventure!.Completed);
        Assert.Equal([GmAnswerRejected.MissedRewards], Assert.Single(session.Log.OfType<GmAnswerRejected>()).Nets);
    }

    [Fact]
    public async Task PayingAPlannedRewardAgain_IsAskedOnce()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Vous trouvez la piste.", ["Piste trouvée"]),
            Gm("Le camp", "Le chasseur vous paie pour la piste.", null, new { type = "gain_gold", amount = 5 }),
            Gm("Le camp", "Le chasseur hoche la tête."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();
        await engine.PlayAsync("Je cherche des traces.");

        await engine.PlayAsync("Je montre la piste au chasseur.");

        Assert.Contains("gain_gold répète la récompense prévue « Piste trouvée », déjà donnée par le moteur", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal(5, Ana(engine).Gold);
        Assert.Equal([GmAnswerRejected.RepeatedReward], Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Nets);
    }

    [Fact]
    public async Task AnAdvanceTheScenePlans_IsNotTakenForALaterReward()
    {
        // mistmere-relics: "Ysolde can advance 15 GP (give_money)", and the final reward also pays 15 GP.
        var camp = Sample.Scenes[0] with { Rewards = new("Le maire peut avancer 30 po (gain_gold).", "The mayor can advance 30 GP (gain_gold).") };
        var adventure = Sample with { Scenes = [camp, Sample.Scenes[1]] };
        var rules = new FakeRules { Adventures = [adventure], WithXp = true };
        var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: adventure);
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Le maire vous avance trente pièces.", null, new { type = "gain_gold", amount = 30 }),
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je demande au maire une avance.");

        Assert.Equal(30, Ana(engine).Gold);
        Assert.Empty(engine.Session.Log.OfType<GmAnswerRejected>());
    }

    [Fact]
    public async Task PayingInAdvanceALaterSceneReward_IsAskedOnce()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Le maire vous paie d'avance.", null, new { type = "gain_gold", amount = 30 }),
            Gm("Le camp", "Le maire promet de vous payer au retour."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je demande au maire une avance.");

        Assert.Contains("gain_gold paie d'avance la récompense prévue « Retour au village » (scène « La fin »", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal(0, Ana(engine).Gold);
        Assert.Equal([GmAnswerRejected.RepeatedReward], Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Nets);
    }

    /// <summary>Gold is the only coin.</summary>
    private sealed class GoldTrade : ITradeRules
    {
        public TradeItem? FindItem(string nameOrId) => null;
        public LocalizedText DescribeMoney(long amount) => new($"{amount} or", $"{amount} gold");
        public GmAction MoneyAction(long amount, bool gain) => GmAction.Create(gain ? "gain_gold" : "lose_gold", new { amount });
        public GmAction ItemAction(TradeItem item, int quantity, bool gain) => throw new NotSupportedException();
        public long? MoneyGained(GmAction action) => action.Type == "gain_gold" ? action.GetInt("amount") : null;
    }

    /// <summary>"Thirty, ten of them now": the advance is told as such, kept by the save, and taken off the 30 of the final scene.</summary>
    [Theory]
    [InlineData("L'idole", 30)]
    [InlineData("aucune", 40)]
    public async Task AnAdvance_IsTakenOffTheFinalReward(string advanceOn, int gold)
    {
        var rules = new FakeRules { Adventures = [Sample], WithXp = true, Trade = new GoldTrade() };
        var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: Sample);
        bool advance = advanceOn != "aucune";
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Le maire vous avance dix pièces.", null, new { type = "gain_gold", amount = 10, advance_on = advanceOn }),
        ]);
        var engine = new GameEngine(session, rules, provider);
        await engine.StartAsync();
        Assert.Contains("advance_on", SchemaOf(provider.Requests[0]));

        var outcome = await engine.PlayAsync("Je demande une avance.");

        Assert.Equal(10, Ana(engine).Gold);
        Assert.Equal(advance, outcome.Outputs.Any(o => o.Text.French == "Avance sur « L'idole » : il restera 20 or à toucher à la fin."));

        // Loaded again, then the last scene.
        var back = GameRepository.Deserialize(GameRepository.Serialize(session));
        back.Adventure!.SceneId = "end";
        var last = new ScriptedProvider([Gm("La fin", "Le maire vous paie."), Gm("La fin", "Le village fête.", ["Retour au village"]), Gm("La fin", "Le village fête.")]);
        var again = new GameEngine(back, rules, last);
        await again.PlayAsync("Je salue le maire.");
        Assert.Equal(advance, last.Requests[0].Messages[0].Content.Contains("promis : gain_gold 30"));
        await again.PlayAsync("Je demande ma récompense.");
        Assert.Equal(gold, Ana(again).Gold);
    }

    /// <summary>
    /// "Thirty-six, twelve of them now": the check decides, the engine raises by a fifth at most (even when more is asked), once,
    /// and the advance comes off the new sum.
    /// </summary>
    [Theory]
    [InlineData(36, 1, 36)]
    [InlineData(33, 1, 33)]
    [InlineData(90, 1, 36)]
    [InlineData(36, 30, 30)]
    public async Task ANegotiatedReward_IsRaisedByTheEngine_OnceAndByAFifthAtMost(int asked, int dc, int paid)
    {
        var withQuest = Sample with { Quest = new AdventureQuest(new("L'idole", "The Idol"), new("Rapporter l'idole pour 30 or.", "Bring the idol back for 30 gold.")) };
        var (engine, provider, session, rules) = Haggling(withQuest,
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Il soupire.", null, new { type = "negotiate_reward", quest = "L'idole", total = asked }, new { type = "request_check", dc }),
            Gm("Le camp", "Le maire vous répond.", null, new { type = "gain_gold", amount = 12, advance_on = "L'idole" }));
        await engine.StartAsync();
        Assert.Contains("negotiate_reward", SchemaOf(provider.Requests[0]));

        var before = await engine.PlayAsync("Je demande plus.");
        Assert.NotNull(before.PendingRolls.Single().Bargain);
        Assert.Empty(session.Quests.Agreed);
        // Kept by the save while the roll waits for the player.
        Assert.Equal(before.PendingRolls[0].Bargain, GameRepository.Deserialize(GameRepository.Serialize(session)).PendingRolls.Single().Bargain);

        var after = await engine.RollAsync();

        Assert.Contains(after.Outputs, o => o.Text.French.StartsWith(paid > 30 ? $"Récompense de « L'idole » négociée : {paid} or au lieu de 30 or" : "Négociation manquée", StringComparison.Ordinal));
        Assert.Contains(after.Outputs, o => o.Text.French == $"Avance sur « L'idole » : il restera {paid - 12} or à toucher à la fin.");
        Assert.DoesNotContain("negotiate_reward", SchemaOf(provider.Requests[^1])); // one attempt
        Assert.Equal(paid > 30, session.World.Quests.SelectMany(q => q.Notes).Any(n => n.Contains("négociée")));

        var back = GameRepository.Deserialize(GameRepository.Serialize(session));
        back.Adventure!.SceneId = "end";
        var last = new ScriptedProvider([Gm("La fin", "Le maire vous paie."), Gm("La fin", "Le village fête.", ["Retour au village"]), Gm("La fin", "Le village fête.")]);
        var again = new GameEngine(back, rules, last);
        await again.PlayAsync("Je salue le maire.");
        Assert.Equal(paid > 30, last.Requests[0].Messages[0].Content.Contains("récompense négociée"));
        await again.PlayAsync("Je demande ma récompense.");
        Assert.Equal(paid, Ana(again).Gold);
    }

    [Fact]
    public async Task ANegotiationWithoutACheck_IsSentBack_AndAFixedRewardIsNotOffered()
    {
        var ask = new { type = "negotiate_reward", quest = "L'idole", total = 36 };
        var (engine, provider, session, _) = Haggling(Sample, Gm("Le camp", "Un loup garde l'autel."), Gm("Le camp", "D'accord pour 36.", null, ask), Gm("Le camp", "Il attend."));
        await engine.StartAsync();
        await engine.PlayAsync("Je demande plus.");
        Assert.Contains("demande un test dans la même réponse", provider.Requests[2].Messages[^1].Content);
        Assert.Empty(session.Quests.Agreed);

        var (set, fixedGm, _, _) = Haggling(Sample with { FixedReward = true }, Gm("Le camp", "Un loup garde l'autel."));
        await set.StartAsync();
        Assert.DoesNotContain("negotiate_reward", SchemaOf(fixedGm.Requests[0]));
        Assert.Contains("advance_on", SchemaOf(fixedGm.Requests[0]));
    }

    private static (GameEngine Engine, ScriptedProvider Gm, GameSession Session, FakeRules Rules) Haggling(Adventure adventure, params string[] answers)
    {
        var rules = new FakeRules { Adventures = [adventure], WithXp = true, Trade = new GoldTrade(), ActionNamed = "request_check" };
        var session = GameSession.Create("test", "Test", rules, rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: adventure);
        var provider = new ScriptedProvider(answers);
        return (new GameEngine(session, rules, provider), provider, session, rules);
    }

    [Fact]
    public void AnAdvanceOfTheWholeReward_LeavesNoMoneyToPay_AndIsNotTakenOffTwice()
    {
        var trade = new GoldTrade();
        var less = QuestAdvance.Settle(QuestAdvance.Settle(Sample, trade, 10), trade, 10);
        Assert.Equal("gain_gold 20 ; gain_xp 40", AdventureActions.DescribeGrants(less.Scenes[1].PlannedRewards[0]));
        Assert.Equal("gain_xp 40", AdventureActions.DescribeGrants(QuestAdvance.Settle(Sample, trade, 50).Scenes[1].PlannedRewards[0]));
        Assert.Equal(30, QuestAdvance.Promised(less, trade));
        Assert.Equal(Sample.Scenes[0].PlannedRewards, less.Scenes[0].PlannedRewards);
    }

    [Fact]
    public void AnAcceptedQuest_TellsTheGmItsRewardIsPaidLater()
    {
        Assert.Contains("La récompense annoncée n'est que promise", QuestPrompts.Departure(Sample, Language.French));
        Assert.Contains("The announced reward is only promised", TownPrompts.Departure(Sample, floor: null, Language.English));
        Assert.DoesNotContain("only promised", TownPrompts.Departure(Sample, floor: 2, Language.English));
    }

    [Fact]
    public async Task PayingTheCurrentSceneRewardYourself_AsksToNameIt()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Le chasseur vous paie pour la piste.", null, new { type = "gain_gold", amount = 5 }),
            Gm("Le camp", "Le chasseur vous paie pour la piste.", ["Piste trouvée"]),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je montre la piste au chasseur.");

        Assert.Contains("gain_gold paie toi-même la récompense prévue « Piste trouvée » (gain_gold 5) : si son objectif est atteint, nomme-la dans « rewards »", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal(5, Ana(engine).Gold);
    }

    [Fact]
    public async Task AUniqueItemAlreadyHeld_IsNotGivenAgain()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Le marchand vous vend l'idole.", null, new { type = "gain_item", item = "Idole de jade" }),
            Gm("Le camp", "Le marchand constate que vous l'avez déjà."),
        ]);
        var engine = new GameEngine(NewSession(items: ["Idole de jade"]), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("J'achète l'idole.");

        Assert.Contains("le personnage a déjà « Idole de jade », un objet unique de l'histoire", provider.Requests[^1].Messages[^1].Content);
        Assert.Contains("s'il le remet ou le donne à quelqu'un, c'est l'inverse", provider.Requests[^1].Messages[^1].Content);
        Assert.Equal(["Idole de jade"], Ana(engine).Items);
    }

    [Fact]
    public async Task AnItemOfTheStoryStillInTheWorld_IsAnotherThanTheOneHeld()
    {
        // Pell's rope while the character has bought one (Claude Haiku's bench, 2026-11-20): the story's rope is still his.
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Le marchand vous donne son idole.", null, new { type = "gain_item", item = "Idole de jade" }),
        ]);
        var engine = new GameEngine(NewSession(items: ["Idole de jade"]), Rules, provider);
        await engine.StartAsync();
        engine.Session.World.Locations.Add(new World.Location { Id = "stall", Name = "Étal", Description = "Un étal.", Items = [new World.PlacedItem("Idole de jade", Id: "idol", Holder: "le marchand")] });

        await engine.PlayAsync("Je prends l'idole que le marchand me tend.");

        Assert.Equal(2, provider.Requests.Count);
        Assert.Equal(["Idole de jade", "Idole de jade"], Ana(engine).Items);
    }

    [Fact]
    public async Task AGiftJustReceived_IsNotGivenAgain_ByAnotherNpc()
    {
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "La prêtresse vous tend un ballot.", null, new { type = "gain_item", item = "Rations (3 jours)" }),
            Gm("Le camp", "Le colporteur dépose un ballot à vos pieds.", null, new { type = "gain_item", item = "Rations (3)" }),
            Gm("Le camp", "Le colporteur vous salue."),
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("J'accepte le ballot.");
        await engine.PlayAsync("Au revoir au colporteur.");

        var sentBack = provider.Requests[^1].Messages[^1].Content;
        Assert.Contains("a déjà reçu cet objet il y a peu", sentBack);
        Assert.Contains("quand le joueur a dit « J'accepte le ballot. »", sentBack);
        Assert.Equal([GmAnswerRejected.Continuity], Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Nets);
        Assert.Equal(["Rations (3 jours)"], Ana(engine).Items);
    }

    [Fact]
    public async Task MoreOfAnItemJustReceived_IsGiven_WhenTheGmInsists()
    {
        var more = Gm("Le camp", "Vous cueillez d'autres herbes.", null, new { type = "gain_item", item = "Herbes" });
        var provider = new ScriptedProvider([
            Gm("Le camp", "Un loup garde l'autel."),
            Gm("Le camp", "Vous cueillez des herbes.", null, new { type = "gain_item", item = "Herbes" }),
            more,
            more,
        ]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        await engine.PlayAsync("Je cueille des herbes.");
        await engine.PlayAsync("J'en cueille d'autres.");

        Assert.Equal(["Herbes", "Herbes"], Ana(engine).Items);
    }

    [Fact]
    public void TheReminder_SaysWhenEveryRewardIsGiven()
    {
        var progress = AdventureProgress.Start(Sample);
        Assert.Contains("Champ « rewards » quand le personnage atteint un objectif", AdventureActions.Reminder(Sample, progress, Language.French));

        progress.Used.AddRange([AdventureProgress.RewardKey("camp", 0), AdventureProgress.RewardKey("camp", 1), AdventureProgress.RewardKey("camp", 2)]);

        var reminder = AdventureActions.Reminder(Sample, progress, Language.French);
        Assert.DoesNotContain("Champ « rewards »", reminder);
        Assert.Contains("Toutes les récompenses prévues de cette scène sont données", reminder);
    }
}
