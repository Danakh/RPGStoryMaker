using System.Threading.Tasks;
using Xunit;
using StoryMaker;

namespace StoryMakerTests;

public class LLMLlamaWrapperApiTests
{
    [Fact]
    public async Task InitializeAndRespond_UsingNewApi()
    {
        var w = LLMLlamaWrapper.CreateDarkChampion();
        await w.InitializeAsync();
        Assert.True(w.IsInitialized, w.InitError);

        var prompt = "Ceci est un test, réponds uniquement 'Test réussi'";
        var result = await w.RespondAsync(prompt, maxTokens: 64, timeoutMs: 60000);

        Assert.Contains("Test réussi", result);
    }
}
