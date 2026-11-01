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
