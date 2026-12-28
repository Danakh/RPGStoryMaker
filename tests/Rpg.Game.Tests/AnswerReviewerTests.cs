using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Adventures;
using Rpg.Game.Engine;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The second reading (<see cref="GameEngineOptions.ReviewAnswers"/>): requests left without a word, rewards granted for nothing.</summary>
public class AnswerReviewerTests
{
    private const string Json = """
        {
          "id": "toby-adventure",
          "title": { "fr": "Tobie", "en": "Toby" },
          "summary": { "fr": "Un captif.", "en": "A captive." },
          "hook": { "fr": "On cherche Tobie.", "en": "Toby is missing." },
          "background": { "fr": "Des gobelins.", "en": "Goblins." },
          "scenes": [
            { "id": "ruins", "title": { "fr": "Les ruines", "en": "The Ruins" }, "goal": { "fr": "Libérer Tobie.", "en": "Free Toby." }, "notes": { "fr": "Tobie est attaché.", "en": "Toby is tied up." },
              "plannedRewards": [ { "label": { "fr": "Tobie libéré", "en": "Toby freed" }, "grants": [ { "type": "gain_xp", "amount": 50 } ] } ],
              "exits": [ { "scene": "end", "when": { "fr": "Tobie est libre.", "en": "Toby is free." } } ] },
            { "id": "end", "title": { "fr": "Le retour", "en": "The Return" }, "goal": { "fr": "Conclure.", "en": "Conclude." }, "notes": { "fr": "Rien.", "en": "Nothing." } }
          ]
        }
        """;

    private static readonly Adventure Sample = Adventure.Parse(Json);
    private static readonly FakeRules Rules = new() { Adventures = [Sample], WithXp = true };

    private static string Gm(string narration, params string[] rewards) => JsonSerializer.Serialize(new { scene = "Les ruines", narration, actions = Array.Empty<object>(), rewards });

    private static string Requests(params (string Request, string Status)[] read) =>
        JsonSerializer.Serialize(new { requests = read.Select(r => new { request = r.Request, answer = "", status = r.Status }) });

    private static string Rewards(string reward, bool earned) => JsonSerializer.Serialize(new { rewards = new[] { new { reward, happened = "Tobie est encore attaché", quote = "", earned } } });

    private static async Task<(GameEngine Engine, ScriptedProvider Provider)> Play(string input, params string[] answers)
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))),
            Language.French, seed: 7, adventure: Sample);
        var provider = new ScriptedProvider([Gm("Tobie est attaché à un pilier."), .. answers]);
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { ReviewAnswers = true });
        await engine.StartAsync();
        await engine.PlayAsync(input);
        return (engine, provider);
    }

    private static IEnumerable<string> Nets(GameEngine engine) => engine.Session.Log.OfType<GmAnswerRejected>().SelectMany(r => r.Nets);

    [Theory]
    [InlineData("missing", "Ta réponse ne dit rien de « ramasser la corde ».")]
    [InlineData("replaced", "À la place de « ramasser la corde », ta réponse fait faire autre chose au personnage.")]
    public async Task ARequestLeftAside_IsAskedForOnce(string status, string asked)
    {
        var (engine, provider) = await Play("Je parle à Tobie et je ramasse la corde.", Gm("Tobie vous répond."),
            Requests(("parler à Tobie", "done"), ("ramasser la corde", status)), Gm("Tobie vous répond ; la corde est trop usée pour servir."));

        Assert.Equal([GmAnswerRejected.UnansweredRequest], Nets(engine));
        Assert.Contains(asked, provider.Requests[^1].Messages[^1].Content);
        Assert.Equal("Tobie vous répond ; la corde est trop usée pour servir.", engine.Session.Log.OfType<GmNarrated>().Last().Narration);
        // What the reading is given: what came before, the message, the answer.
        var read = provider.Requests[2];
        Assert.Equal(AnswerReviewer.RequestsSchemaName, read.JsonSchema!.Name);
        Assert.Contains("Tobie est attaché à un pilier.", read.Messages[^1].Content);
        Assert.Contains("## Le message du joueur\nJe parle à Tobie et je ramasse la corde.", read.Messages[^1].Content);
        Assert.EndsWith("Tobie vous répond.", read.Messages[^1].Content);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("tried")]
    [InlineData("prevented")]
    [InlineData("later")]
    public async Task ARequestAnswered_IsLeftAlone(string status) =>
        Assert.Empty(Nets((await Play("Je ramasse la corde.", Gm("La corde est à vous."), Requests(("ramasser la corde", status)))).Engine));

    [Fact]
    public async Task AReadingThatFails_NeverBlocksTheGame() =>
        Assert.Empty(Nets((await Play("Je ramasse la corde.", Gm("La corde est à vous."), "je ne sais pas")).Engine));

    [Fact]
    public async Task ARewardTheStoryDoesNotShow_IsSentBackOnce()
    {
        var (engine, provider) = await Play("Je m'éloigne.", Gm("Vous vous éloignez.", "Tobie libéré"), Rewards("Tobie libéré", false), Gm("Vous vous éloignez."), Requests(("s'éloigner", "done")));

        Assert.Equal([GmAnswerRejected.UnearnedReward], Nets(engine));
        Assert.Contains("« Tobie libéré » : Tobie est encore attaché.", provider.Requests[3].Messages[^1].Content);
        Assert.DoesNotContain(engine.Session.Log.OfType<ActionApplied>(), e => e.Type == "gain_xp");
    }

    [Fact]
    public async Task ARewardEarned_IsGranted()
    {
        var (engine, _) = await Play("Je coupe ses liens.", Gm("Les liens tombent : Tobie est libre.", "Tobie libéré"), Rewards("Tobie libéré", true), Requests(("couper les liens", "done")));

        Assert.Empty(Nets(engine));
        Assert.Single(engine.Session.Log.OfType<ActionApplied>(), e => e.Type == "gain_xp");
    }

    /// <summary>Leaving a scene asks for the rewards the story shows earned, not for all those left behind.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ARewardLeftBehind_IsAskedFor_OnlyWhenEarned(bool earned)
    {
        var leaving = JsonSerializer.Serialize(new { scene = "Le retour", narration = "Vous rentrez au village.", actions = Array.Empty<object>() });
        var granted = JsonSerializer.Serialize(new { scene = "Le retour", narration = "Vous rentrez au village avec Tobie.", actions = Array.Empty<object>(), rewards = new[] { "Tobie libéré" } });
        string[] after = ["Résumé.", Gm("Le village."), "Résumé.", "Résumé.", "Résumé."];
        var (engine, _) = await Play("Je rentre au village.", [leaving, Rewards("Tobie libéré", earned), .. earned ? [granted] : Array.Empty<string>(), Requests(("rentrer", "done")), .. after]);

        Assert.Equal(earned ? [GmAnswerRejected.MissedRewards] : [], Nets(engine));
        Assert.Equal(earned ? 1 : 0, engine.Session.Log.OfType<ActionApplied>().Count(e => e.Type == "gain_xp"));
        Assert.Equal("end", engine.Session.Adventure!.SceneId);
    }

    [Fact]
    public async Task AnItemGivenThatTheStoryDoesNotShow_IsSentBack()
    {
        var gift = JsonSerializer.Serialize(new { scene = "Les ruines", narration = "Le gobelin serre son calice.", actions = new[] { new { type = "gain_item", item = "Calice" } } });
        var (engine, provider) = await Play("Je négocie.", gift, Rewards("Calice", false), Gm("Le gobelin garde son calice."), Requests(("négocier", "tried")));

        Assert.Equal([GmAnswerRejected.UnearnedReward], Nets(engine));
        Assert.Contains("reçoit ou prend : Calice", provider.Requests[2].Messages[^1].Content);
        // The action is not its own proof.
        Assert.DoesNotContain("gain_item", provider.Requests[2].Messages[^1].Content);
    }
}
