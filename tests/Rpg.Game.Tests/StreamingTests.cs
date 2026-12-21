using System.Text.Json;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Localization;

namespace Rpg.Game.Tests;

public class StreamingTests
{
    private static readonly FakeRules Rules = new();

    private static string Feed(string json, int chunkSize)
    {
        var extractor = new NarrationExtractor();
        var text = "";
        for (int i = 0; i < json.Length; i += chunkSize)
            text += extractor.Feed(json.Substring(i, Math.Min(chunkSize, json.Length - i)));
        return text;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(1000)]
    public void Extractor_DecodesTheNarrationWhateverTheChunks(int chunkSize)
    {
        var narration = "Une « porte » s'ouvre :\n\"Entrez\", dit-il. \\ Café — ✓";
        var json = JsonSerializer.Serialize(new { narration, actions = new[] { new { type = "record_fact", fact = "\"narration\": \"non\"" } } });
        Assert.Contains("\\u", json); // the serializer escapes non-ASCII characters
        Assert.Equal(narration, Feed(json, chunkSize));
    }

    [Fact]
    public void Extractor_IgnoresReasoningAndSpaces()
    {
        Assert.Equal("Il pleut.", Feed("<think>Le joueur veut \"narration\": \"brouillon\"…</think>\n{ \"narration\" :  \"Il pleut.\", \"actions\": [] }", 3));
        Assert.Equal("", Feed("{ \"actions\": [], \"narration\": 42 }", 4));
        Assert.Equal("", Feed("pas de JSON", 4));
    }

    [Theory]
    [InlineData("> 🎲 jet de dés\n> Aucun\n>\n\nVous vous adossez.\n\nUne heure passe.", "Vous vous adossez.\n\nUne heure passe.", false)]
    [InlineData("> 🎲 jet de dés\n> Sagesse (Investigation) contre DD 10 : **succès**\n>\n\nVous faites le tour.", "Vous faites le tour.", true)]
    [InlineData("**🎲 Perception: 15**\nYou see it.", "You see it.", true)]
    [InlineData("You look.\n> 🎲 dice roll\n> none", "You look.\n", false)]
    public void DiceLinesOfTheNarration_AreNeitherStreamedNorKept(string narration, string shown, bool tellsARoll)
    {
        var json = JsonSerializer.Serialize(new { narration, actions = Array.Empty<object>() });
        foreach (int chunk in new[] { 1, 3, 1000 })
            Assert.Equal(shown, Feed(json, chunk));

        Assert.True(GmResponse.TryParse(json, out var response, out _));
        Assert.Equal(shown.Trim(), response.Narration);
        Assert.Equal(tellsARoll, DiceLines.TellsARoll(response.DiceWritten!));
    }

    [Theory]
    [InlineData("> Une lettre :\n> *Venez vite.*\n\nElle est signée.")]
    [InlineData("*Un murmure.*\n\n— Le joueur lance un dé 🎲 sur la table.")]
    [InlineData("Fin sur une étoile\n*")]
    public void OtherQuotesAndEmphasis_AreKept(string narration)
    {
        var json = JsonSerializer.Serialize(new { narration, actions = Array.Empty<object>() });
        foreach (int chunk in new[] { 1, 1000 })
            Assert.Equal(narration, Feed(json, chunk));
        Assert.True(GmResponse.TryParse(json, out var response, out _));
        Assert.Equal(narration, response.Narration);
        Assert.Null(response.DiceWritten);
    }

    private static (string Text, bool Withheld) FeedWithholding(string json)
    {
        var extractor = new NarrationExtractor((name, value) => GmResponse.AnnouncesDice(name, value, Language.French));
        var text = "";
        for (int i = 0; i < json.Length; i += 3)
            text += extractor.Feed(json.Substring(i, Math.Min(3, json.Length - i)));
        return (text, extractor.Withheld);
    }

    [Fact]
    public void Extractor_WithholdsTheNarration_WhenARollOrFightIsAnnouncedBeforeIt()
    {
        Assert.Equal(("", true), FeedWithholding("{\"intents\": [\"crocheter\"], \"roll\": \"jet de dés\", \"narration\": \"Vous crochetez la serrure.\", \"actions\": []}"));
        Assert.Equal(("", true), FeedWithholding("{\"check\": \"Fouiller sous l'autel\", \"roll\": \"aucun\", \"narration\": \"Vous trouvez…\"}"));
        Assert.Equal(("", true), FeedWithholding("{\"fight\": \"Les loups\", \"narration\": \"Ils attaquent.\"}"));
        Assert.Equal(("Il pleut.", false), FeedWithholding("{\"check\": \"aucun\", \"fight\": \"Aucun\", \"roll\": \"aucun\", \"narration\": \"Il pleut.\"}"));
        // A property name inside another string, or after the narration, does not count.
        Assert.Equal(("Il pleut.", false), FeedWithholding("{\"intents\": [\"dire \\\"roll\\\": \\\"combat\\\"\"], \"narration\": \"Il pleut.\", \"roll\": \"combat\"}"));
    }

    [Fact]
    public void Schema_AsksWhetherARollIsComing_BeforeTheNarration()
    {
        var schema = GmResponse.Schema(Rules.Actions(Language.French), rolls: GmResponse.RollChoices(Language.French)).Schema;
        var names = schema.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();
        Assert.True(names.IndexOf("roll") >= 0 && names.IndexOf("roll") < names.IndexOf("narration"));
        Assert.Contains("roll", schema.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(["aucun", "jet de dés", "combat"], schema.GetProperty("properties").GetProperty("roll").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
    }

    [Fact]
    public async Task AnnouncedRoll_IsNotStreamed_AndItsNarrationIsDropped()
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7);
        var provider = new ScriptedProvider(
        [
            JsonSerializer.Serialize(new { roll = "jet de dés", narration = "Vous poussez la porte, elle cède !", actions = new[] { new { type = "roll", dc = 12 } } }),
        ]);
        var recorder = new Recorder();
        var engine = new GameEngine(session, Rules, provider) { Observer = recorder };

        var outcome = await engine.StartAsync();

        Assert.DoesNotContain(recorder.Events, e => e.StartsWith('+'));
        Assert.Equal("withheld", recorder.Events[0]);
        Assert.DoesNotContain(outcome.Outputs, o => o.Kind == GameOutputKind.Narration);
        Assert.Single(outcome.PendingRolls);
    }

    [Fact]
    public async Task InvalidRollValue_IsSentBackForCorrection()
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7);
        var provider = new ScriptedProvider(
        [
            JsonSerializer.Serialize(new { roll = "peut-être", narration = "Une auberge.", actions = Array.Empty<object>() }),
            JsonSerializer.Serialize(new { roll = "aucun", narration = "Une auberge.", actions = Array.Empty<object>() }),
        ]);

        var outcome = await new GameEngine(session, Rules, provider).StartAsync();

        Assert.Equal(2, provider.Requests.Count);
        Assert.Contains("« roll »", provider.Requests[1].Messages[^1].Content);
        Assert.Equal("Une auberge.", outcome.Outputs.Single(o => o.Kind == GameOutputKind.Narration).Text.French);
    }

    private sealed class Recorder : IGameObserver
    {
        public List<string> Events { get; } = [];

        /// <summary>Consecutive pieces are merged: how the model's output is cut does not matter.</summary>
        public void NarrationDelta(string text)
        {
            if (Events.Count > 0 && Events[^1].StartsWith('+'))
                Events[^1] += text;
            else
                Events.Add("+" + text);
        }

        public void NarrationDiscarded() => Events.Add("discard");

        public void NarrationWithheld() => Events.Add("withheld");

        public void Output(GameOutput output) => Events.Add($"{output.Kind}: {output.Text.French}");
    }

    [Fact]
    public async Task Observer_GetsTheStreamedNarration_DiscardedAnswers_AndOutputs()
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7);
        var provider = new ScriptedProvider(
        [
            JsonSerializer.Serialize(new { narration = "Faux départ.", actions = new[] { new { type = "fly" } } }),
            JsonSerializer.Serialize(new { narration = "Vous trouvez une bourse.", actions = new[] { new { type = "gain_gold", amount = 5 } } }),
        ]);
        var recorder = new Recorder();
        var engine = new GameEngine(session, Rules, provider) { Observer = recorder };

        var outcome = await engine.StartAsync();

        Assert.Equal(["+Faux départ.", "discard", "+Vous trouvez une bourse.", "Narration: Vous trouvez une bourse."], recorder.Events.Take(4));
        Assert.StartsWith("Note:", recorder.Events[4]);
        Assert.Equal(outcome.Outputs.Select(o => $"{o.Kind}: {o.Text.French}"), recorder.Events.Where(e => !e.StartsWith('+') && e != "discard"));
    }

    [Fact]
    public async Task WithoutObserver_TheModelIsNotStreamed()
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7);
        var provider = new NoStreaming(JsonSerializer.Serialize(new { narration = "Bonjour.", actions = Array.Empty<object>() }));

        var outcome = await new GameEngine(session, Rules, provider).StartAsync();

        Assert.Equal("Bonjour.", outcome.Outputs.Single().Text.French);
    }

    private sealed class NoStreaming(string answer) : ILlmProvider
    {
        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) => Task.FromResult(new LlmResponse(answer, "stop", null));

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }
}
