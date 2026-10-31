namespace Rpg.AI.Tests;

public class ScriptedProviderTests
{
    [Fact]
    public async Task CompleteAsync_ReturnsResponsesInOrderAndRecordsRequests()
    {
        var provider = new ScriptedProvider(["un", "deux"]);
        var first = new LlmRequest([LlmMessage.User("a")]);
        var second = new LlmRequest([LlmMessage.User("b")]);

        Assert.Equal("un", (await provider.CompleteAsync(first)).Content);
        Assert.Equal("deux", (await provider.CompleteAsync(second)).Content);
        Assert.Equal([first, second], provider.Requests);
        Assert.Equal(0, provider.RemainingResponses);
    }

    [Fact]
    public async Task CompleteAsync_WhenExhausted_Throws()
    {
        var provider = new ScriptedProvider([]);

        await Assert.ThrowsAsync<LlmException>(() => provider.CompleteAsync(new LlmRequest([LlmMessage.User("a")])));
    }

    [Fact]
    public async Task StreamAsync_ChunksConcatenateToTheFullResponse()
    {
        const string text = "Le dragon ouvre un œil.";
        var provider = new ScriptedProvider([text]);

        var chunks = new List<string>();
        await foreach (var chunk in provider.StreamAsync(new LlmRequest([LlmMessage.User("a")])))
            chunks.Add(chunk);

        Assert.True(chunks.Count > 1);
        Assert.Equal(text, string.Concat(chunks));
    }
}
