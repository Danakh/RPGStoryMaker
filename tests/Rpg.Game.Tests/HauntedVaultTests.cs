using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>
/// The haunted house's vault as it was played on 2026-12-25: the spirit laid to rest left no trace in the game, and examining
/// the vault took the character back to the village.
/// </summary>
public class HauntedVaultTests
{
    private const string Json = """
        {
          "id": "vault-adventure",
          "title": { "fr": "La maison hantée", "en": "The Haunted House" },
          "summary": { "fr": "Un esprit.", "en": "A spirit." },
          "hook": { "fr": "Une nuit dans la maison.", "en": "A night in the house." },
          "background": { "fr": "Aliénor hante la maison.", "en": "Eleanor haunts the house." },
          "npcs": [
            { "id": "spirit", "name": { "fr": "Aliénor Dormoy", "en": "Eleanor Dormer" }, "description": { "fr": "Un esprit pâle.", "en": "A pale spirit." }, "attitude": "indifferent" }
          ],
          "scenes": [
            { "id": "cellar", "title": { "fr": "Ce qui dort en bas", "en": "What Sleeps Below" }, "goal": { "fr": "Donner la paix à Aliénor Dormoy.", "en": "Give Eleanor Dormer peace." },
              "notes": { "fr": "Des niches, de la terre remuée.", "en": "Niches, disturbed earth." },
              "location": { "name": { "fr": "Le caveau sous la maison", "en": "The Vault under the House" }, "description": { "fr": "Une voûte basse.", "en": "A low vault." } },
              "npcs": ["spirit"],
              "checks": [ { "action": { "fr": "Dire les mots des morts sur les ossements", "en": "Saying the words of the dead over the bones" }, "check": { "fr": "Religion, DD 1", "en": "Religion, DC 1" },
                            "roll": { "type": "roll", "dc": 1, "reason": "Dire les mots des morts sur les ossements" },
                            "success": { "fr": "les morts se recouchent, et Aliénor Dormoy avec eux (récompense « Esprit apaisé sans combat » atteinte)", "en": "the dead lie down again, and Eleanor Dormer with them (reward \"Spirit laid to rest without a fight\" reached)" } } ],
              "encounters": [ { "name": { "fr": "Les morts", "en": "The dead" }, "description": { "fr": "Les morts.", "en": "The dead." }, "foes": [ { "creature": "wolf" } ] } ],
              "plannedRewards": [ { "label": { "fr": "Esprit apaisé sans combat", "en": "Spirit laid to rest without a fight" }, "grants": [{ "type": "gain_xp", "amount": 50 }], "avoids": "Les morts" } ],
              "exits": [ { "scene": "reckoning", "when": { "fr": "La maison est calme, le personnage retourne voir Mère Tanaisie.", "en": "The house is quiet, the character returns to Mother Tansy." } } ] },
            { "id": "reckoning", "title": { "fr": "Au matin", "en": "In the Morning" }, "goal": { "fr": "Conclure.", "en": "Conclude." },
              "notes": { "fr": "Mère Tanaisie paie.", "en": "Mother Tansy pays." } }
          ]
        }
        """;

    private const string Vault = "Ce qui dort en bas";
    private const string Morning = "Au matin";
    private const string Rest = "Aliénor Dormoy arrête ses mains. Sa tête descend une fois.\n\nPuis elle s'efface. Pas de déchirure, pas de cri.";
    private const string Search = "Les ossements sont éparpillés. Un coin de papier émerge de la terre, rongé par le feu avant d'être jeté.";

    private static readonly Adventure Sample = Adventure.Parse(Json);
    private static readonly FakeRules Rules = new() { Adventures = [Sample], WithXp = true };

    private static readonly object Meeting = new { type = "create_npc", name = "Aliénor Dormoy", description = "Un esprit pâle.", attitude = "indifférent" };

    private static string Gm(string scene, string narration, string check = "aucun", params object[] actions) =>
        JsonSerializer.Serialize(new { scene, check, narration, actions });

    private static async Task<(GameEngine Engine, ScriptedProvider Provider)> InTheVault(params string[] answers)
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: Sample);
        var provider = new ScriptedProvider([Gm(Vault, "Aliénor Dormoy se tient dans le caveau.", "aucun", new { type = "change_location", location = "Le caveau sous la maison", description = "Une voûte basse." }, Meeting), .. answers]);
        // The kinds are asked for in the tests that give them.
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { ReadIntents = answers.Any(a => a.StartsWith("""{ "intents": """)) });
        await engine.StartAsync();
        return (engine, provider);
    }

    /// <summary>What the model answers when asked for the kinds of the player's input.</summary>
    private static string Sorted(string text, string kind) => $$"""{ "intents": [{ "text": "{{text}}", "kind": "{{kind}}" }] }""";

    private static IEnumerable<string> Nets(GameEngine engine) => engine.Session.Log.OfType<GmAnswerRejected>().SelectMany(r => r.Nets);

    [Fact]
    public void Sample_IsValid() => Assert.Empty(Sample.Validate(Rules));

    [Fact]
    public async Task ExaminingBeforeLeaving_KeepsTheCharacterThere()
    {
        var (engine, _) = await InTheVault(Gm(Morning, Search), Sorted("examiner les ossements", GmIntent.Search), Gm(Vault, Search));

        await engine.PlayAsync("Examiner les ossements et la terre remuée avant de partir");

        Assert.Equal([GmAnswerRejected.EarlySceneChange], Nets(engine));
        Assert.Equal("cellar", engine.Session.Adventure!.SceneId);
    }

    [Theory]
    [InlineData(GmIntent.Search, "cellar")]
    [InlineData(GmIntent.Go, "reckoning")]
    public void ASceneChangeWithoutANarration_IsQuestioned_UnlessThePlayerLeaves(string kind, string scene) =>
        Assert.Equal(scene == "cellar", AdventureActions.EarlySceneChange(Sample, AdventureProgress.Start(Sample),
            new GmResponse("", []) { Scene = Morning }, "J'examine les ossements avant de partir", [new("les ossements", kind)]) is not null);

    [Fact]
    public async Task AnEarlySceneChange_SentAgain_IsAccepted()
    {
        var (engine, _) = await InTheVault(Gm(Morning, Search), Sorted("examiner les ossements", GmIntent.Search), Gm(Morning, Search), "Résumé.", Gm(Morning, "Le village s'éveille."));
        // The reward is lost to the fight: nothing else to ask when leaving.
        engine.Session.Adventure!.Used.Add(AdventureProgress.FightKey("cellar", 0));

        await engine.PlayAsync("Examiner les ossements");

        Assert.Equal([GmAnswerRejected.EarlySceneChange], Nets(engine));
        Assert.Equal("reckoning", engine.Session.Adventure!.SceneId);
    }

    [Fact]
    public void ANarrationThatTakesTheCharacterAway_IsNotEarly() =>
        Assert.Null(AdventureActions.EarlySceneChange(Sample, AdventureProgress.Start(Sample),
            new GmResponse("La maison s'apaise. Vous remontez, puis vous sortez dans l'aube.", []) { Scene = Morning }, "Je souffle la bougie", [new("souffler la bougie", GmIntent.Other)]));

    [Theory]
    [InlineData(true, GmIntent.Take)]
    [InlineData(true, GmIntent.Search, GmIntent.Take)]
    [InlineData(false, GmIntent.Go)]
    [InlineData(false, GmIntent.Take, GmIntent.Go)]
    [InlineData(false, GmIntent.Other)]       // may end the scene: the narration that leaves is the GM's to judge
    public void ADepartureThePlayerDidNotAskFor_IsSentBack_EvenNarrated(bool early, params string[] kinds)
    {
        var answer = new GmResponse("Vous empochez les pièces. Vous remontez, puis vous sortez dans l'aube.", []) { Scene = Morning };

        Assert.Equal(early, AdventureActions.EarlySceneChange(Sample, AdventureProgress.Start(Sample), answer, "Ramasser les pièces", [.. kinds.Select(k => new GmIntent("ramasser les pièces", k))]) is not null);
    }

    /// <summary>Read in the kinds of the intents, not in the verbs of the input: neither "leaves" nor "takes".</summary>
    [Theory]
    [InlineData("Je mets les voiles", GmIntent.Go, false)]
    [InlineData("Je quitte la statue des yeux et je scrute les niches", GmIntent.Search, true)]
    [InlineData("Les pièces finissent dans ma bourse", GmIntent.Take, true)]
    [InlineData("J'attends que vienne le matin", GmIntent.Other, false)]       // named by the exit's title
    [InlineData("Parler à Mère Tanaisie", GmIntent.Talk, false)]               // named by the exit's condition
    [InlineData("Avant de partir, je fouille les niches", GmIntent.Search, true)]
    [InlineData("Search the niches before heading back", GmIntent.Search, true)]
    public void ASceneChange_IsEarly_WhenNoIntentLeaves(string input, string kind, bool early)
    {
        var answer = new GmResponse(Search, []) { Scene = Morning };

        Assert.Equal(early, AdventureActions.EarlySceneChange(Sample, AdventureProgress.Start(Sample), answer, input, [new(input, kind)]) is not null);
    }

    [Fact]
    public async Task PickingUpCoins_DoesNotTakeTheCharacterHome()
    {
        var home = new { type = "change_location", location = "Le village", description = "Des toits dans l'aube." };
        var (engine, _) = await InTheVault(Gm(Morning, "Vous empochez les pièces, puis vous sortez dans l'aube.", "aucun", home), Sorted("ramasser les pièces", GmIntent.Take), Gm(Vault, "Les pièces tintent dans votre main."));

        await engine.PlayAsync("Ramasser les pièces");

        Assert.Equal([GmAnswerRejected.EarlySceneChange], Nets(engine));
        Assert.Equal("cellar", engine.Session.Adventure!.SceneId);
    }

    [Fact]
    public async Task ASpiritThatFades_WithoutItsAction_IsAskedFor()
    {
        var gone = new { type = "update_npc", name = "Aliénor Dormoy", attitude = "inchangée", status = "disparu", note = "Apaisée." };
        var (engine, _) = await InTheVault(Gm(Vault, Rest), Gm(Vault, Rest, "aucun", gone));

        await engine.PlayAsync("Je promets la vérité.");

        Assert.Equal([GmAnswerRejected.VanishedNpc], Nets(engine));
        Assert.Equal(NpcStatus.Missing, engine.Session.World.FindNpc("Aliénor Dormoy")!.Status);
    }

    [Theory]
    [InlineData("Aliénor Dormoy s'évapore.", true)]
    [InlineData("La silhouette pâle se dissipe dans l'air froid.", true)]
    [InlineData("Aliénor vous écoute, puis elle disparaît.", true)]
    [InlineData("Le sourire d'Aliénor s'efface.", false)]
    [InlineData("Aliénor disparaît derrière un rideau.", false)]
    [InlineData("Aliénor s'efface pour vous laisser passer.", false)]
    [InlineData("La brume se dissipe autour d'Aliénor.", false)]
    [InlineData("Aliénor dit : « Il disparaît. »", false)]
    public async Task OnlyAnNpcWhoIsGone_IsAskedFor(string narration, bool gone)
    {
        var (engine, _) = await InTheVault();

        Assert.Equal(gone, ContinuityChecks.VanishedNpc(new GmResponse(narration, []), engine.Session.World) is not null);
    }

    [Fact]
    public async Task ASuccessfulPlannedCheck_LeftWithoutTrace_IsRecordedByTheEngine()
    {
        const string Told = "Les niches vides ne sont plus que des niches vides.";
        var (engine, provider) = await InTheVault(Gm(Vault, "", "Dire les mots des morts sur les ossements"), Gm(Vault, Told));
        // The fight the reward avoids took place.
        engine.Session.Adventure!.Used.Add(AdventureProgress.FightKey("cellar", 0));
        await engine.PlayAsync("Je dis les mots des morts.");

        var outcome = await engine.RollAsync();

        const string Fact = "Dire les mots des morts sur les ossements : les morts se recouchent, et Aliénor Dormoy avec eux.";
        var fact = Assert.Single(engine.Session.World.Facts, f => f.Text == Fact);
        Assert.Contains(World.Fact.NpcSubject(engine.Session.World.FindNpc("Aliénor Dormoy")!.Id), fact.Subjects);
        Assert.Equal($"Fait retenu : {Fact}", outcome.Outputs.Last(o => o.Kind == GameOutputKind.Note).Text.French);
        // A reward the fight took away is not announced to the GM as reached.
        Assert.Contains("Issue prévue par l'aventure : les morts se recouchent, et Aliénor Dormoy avec eux.", provider.Requests[^1].Messages[^1].Content);
    }

    [Fact]
    public async Task ASuccessfulPlannedCheck_TheGmRecorded_IsNotRecordedTwice()
    {
        var (engine, provider) = await InTheVault(Gm(Vault, "", "Dire les mots des morts sur les ossements"),
            Gm(Vault, "Le froid se retire.", "aucun", new { type = "record_fact", fact = "Aliénor repose en paix.", about = "Aliénor Dormoy" }));
        await engine.PlayAsync("Je dis les mots des morts.");

        await engine.RollAsync();

        Assert.Equal("Aliénor repose en paix.", Assert.Single(engine.Session.World.Facts).Text);
        Assert.Contains("(récompense « Esprit apaisé sans combat » atteinte)", provider.Requests[^1].Messages[^1].Content);
    }
}
