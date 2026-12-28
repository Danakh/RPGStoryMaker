using Rpg.AI;
using Rpg.Game.AutoPlay;
using Rpg.Game.Engine;
using Rpg.Game.GameMaster;
using Rpg.Game.Rules;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>What the player attempts, sorted by kind in a call of its own (<see cref="IntentReader"/>), for the nets.</summary>
public class IntentReaderTests
{
    private static readonly FakeRules Rules = new();

    private const string Opening = """{ "narration": "Une crypte.", "actions": [] }""";
    private const string PutsItDown = """{ "narration": "Vous reposez le calice.", "actions": [] }""";
    private const string Kept = """{ "narration": "Vous gardez le calice en main.", "actions": [] }""";

    /// <summary>A game whose hero carries a chalice, and the inputs played one after the other.</summary>
    private static async Task<(GameEngine Engine, ScriptedProvider Provider)> Play(bool read, string input, params string[] answers)
    {
        var hero = new FakeCharacter(new FakeCharacter.State("Ana", 0, Items: ["Calice d'argent"]));
        var session = GameSession.Create("g", "Partie", Rules, hero, Language.French, seed: 1);
        var provider = new ScriptedProvider([Opening, .. answers]);
        var engine = new GameEngine(session, Rules, provider, options: new GameEngineOptions { ReadIntents = read });
        await engine.StartAsync();
        await engine.PlayAsync(input);
        Assert.Equal(0, provider.RemainingResponses);
        return (engine, provider);
    }

    [Fact]
    public async Task TheNets_ReadTheKinds_AskedForApart()
    {
        // No drop word: only the kind says that the chalice leaves the character's hands.
        var (engine, provider) = await Play(read: true, "Le calice retrouve l'autel.",
            PutsItDown, """{ "intents": [{ "text": "remettre le calice sur l'autel", "kind": "give" }] }""", Kept);

        // The opening has no player input to sort; the correction is not sorted again.
        Assert.Equal(4, provider.Requests.Count);
        var asked = provider.Requests[2];
        Assert.Equal((IntentReader.SchemaName, 0d), (asked.JsonSchema!.Name, asked.Temperature));
        Assert.Equal(["Le calice retrouve l'autel."], asked.Messages.Skip(1).Select(m => m.Content));
        Assert.Equal([GmAnswerRejected.Continuity], Assert.Single(engine.Session.Log.OfType<GmAnswerRejected>()).Nets);
        Assert.Contains("Calice d'argent", provider.Requests[3].Messages[^1].Content);
        // Nothing of it in the GM's own answer nor in the story.
        Assert.DoesNotContain("\"kind\"", provider.Requests[1].Messages[0].Content);
        Assert.DoesNotContain(engine.Session.Story.CurrentScene.Transcript, e => e.Content.Contains("remettre le calice"));
    }

    [Fact]
    public async Task AnotherKind_AsksForNothing()
    {
        var (engine, _) = await Play(read: true, "Je pose le calice devant mes yeux pour mieux le regarder.",
            PutsItDown, """{ "intents": [{ "text": "examiner le calice", "kind": "search" }] }""");

        Assert.Empty(engine.Session.Log.OfType<GmAnswerRejected>());
    }

    /// <summary>Not asked for, or not understood: nothing is guessed from the player's words.</summary>
    [Fact]
    public async Task WithoutTheKinds_TheNetsStayQuiet()
    {
        const string input = "Je pose le calice sur l'autel.";

        var (unread, _) = await Play(read: false, input, PutsItDown);
        Assert.Empty(unread.Session.Log.OfType<GmAnswerRejected>());

        var (unreadable, _) = await Play(read: true, input, PutsItDown, "Je ne sais pas.");
        Assert.Empty(unreadable.Session.Log.OfType<GmAnswerRejected>());
    }

    [Fact]
    public void Parse_WantsATextAndAKnownKindEverywhere()
    {
        Assert.Equal([new GmIntent("sortir", GmIntent.Go), new GmIntent("parler à Bob", GmIntent.Talk)],
            IntentReader.Parse("""```json { "intents": [{ "text": " sortir ", "kind": "go" }, { "text": "parler à Bob", "kind": "talk" }] } ```""", ["Ana"]));
        foreach (var unreadable in new[] { "", "non", "{ }", """{ "intents": [] }""", """{ "intents": ["sortir"] }""", """{ "intents": "sortir" }""",
            """{ "intents": [{ "text": "rire", "kind": "laugh" }] }""", """{ "intents": [{ "text": "", "kind": "go" }] }""", """{ "intents": [{ "text": 3, "kind": "go" }] }""" })
            Assert.Null(IntentReader.Parse(unreadable, ["Ana"]));
    }

    [Fact]
    public void TheInstructions_NameEveryKind_InBothLanguages()
    {
        foreach (var l in new[] { Language.French, Language.English })
            Assert.All(GmIntent.Kinds, k => Assert.Contains($"- {k.Kind}: {k.Meaning[l]}", IntentReader.Instructions(l, ["Ana"])));
        Assert.Equal(AutoPlayRole.Intents, AutoPlayRecorder.RoleOf(new LlmRequest([]) { JsonSchema = IntentReader.Schema(["Ana"]) }));
    }

    [Fact]
    public void WithCompanions_TheAnswerSaysWhoActs()
    {
        string[] party = ["Ana", "Mira Vell"];

        Assert.Contains("\"by\":{\"type\":\"string\",\"enum\":[\"Ana\",\"Mira Vell\"]}", IntentReader.Schema(party).Schema.GetRawText());
        Assert.DoesNotContain("\"by\"", IntentReader.Schema(["Ana"]).Schema.GetRawText());
        Assert.Contains("(\"Mira Vell, open the door\")", IntentReader.Instructions(Language.English, party));
        Assert.DoesNotContain("\"by\"", IntentReader.Instructions(Language.English, ["Ana"]));
        // The player's character acts unless a companion is named.
        Assert.Equal([new GmIntent("allumer la lampe", GmIntent.Use, "Mira Vell"), new GmIntent("descendre", GmIntent.Go)],
            IntentReader.Parse("""{ "intents": [{ "by": "Mira Vell", "text": "allumer la lampe", "kind": "use" }, { "by": "Ana", "text": "descendre", "kind": "go" }] }""", party));
    }

    /// <summary>What the player tells a companion to do is that companion's deed, whoever the model says acts.</summary>
    [Theory]
    [InlineData("demander à Mira d'allumer sa lampe", "talk", "use", GmIntent.Use, "Mira Vell")]
    [InlineData("dire à Mira de donner sa corde à Bran", "talk", "give", GmIntent.Give, "Mira Vell")]
    [InlineData("demander à Bran de passer sa corde à Mira", "talk", "give", GmIntent.Give, "Bran")]
    [InlineData("demander à Mira où est sa lampe", "talk", "none", GmIntent.Talk, null)]
    // Someone who is not a companion.
    [InlineData("demander à Hobb d'allumer une torche", "talk", "use", GmIntent.Talk, null)]
    // Only words said to someone are an order.
    [InlineData("lancer Soins sur Mira", "cast", "cast", GmIntent.Cast, null)]
    public void AnOrderToACompanion_IsTheirDeed(string text, string kind, string order, string expected, string? by)
    {
        string[] party = ["Ana", "Mira Vell", "Bran"];

        Assert.Equal([new GmIntent(text, expected, by)],
            IntentReader.Parse($$"""{ "intents": [{ "by": "Ana", "text": "{{text}}", "kind": "{{kind}}", "order": "{{order}}" }] }""", party));
        Assert.Contains("\"order\"", IntentReader.Schema(party).Schema.GetRawText());
        Assert.DoesNotContain("\"order\"", IntentReader.Schema(["Ana"]).Schema.GetRawText());
    }
}
