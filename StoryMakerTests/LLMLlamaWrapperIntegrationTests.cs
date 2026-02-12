using System.Threading.Tasks;
using Xunit;
using StoryMaker;

namespace StoryMakerTests;

public class LLMLlamaWrapperIntegrationTests
{
    [Fact]
    public async Task CreateDarkChampion_CanInitializeAndGenerateSimpleResponse()
    {
        var w = LLMLlamaWrapper.CreateDarkChampion();
        Assert.True(w.IsInitialized, w.InitError);

        var prompt = "Ceci est un test, reponds uniquement 'Test reussi'";
        var result = await w.GenerateAsync(prompt, maxTokens: 64, timeoutMs: 60000);

        Assert.Contains("Test reussi", result);
    }
}
