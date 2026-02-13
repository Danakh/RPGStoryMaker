using System.Threading.Tasks;
using Xunit;
using StoryMaker;

namespace StoryMakerTests;

public class LLMLlamaWrapperIntegrationTests
{
    [Fact]
    public async Task CreateDarkChampion_CanInitializeAndGenerateSimpleResponse()
    {
        var w = LLMFactory.CreateDarkChampion();
        Assert.True(w.IsInitialized, w.InitError);

        var prompt = "Ceci est un test, reponds uniquement 'Test reussi'";
        var result = await w.GenerateAnswer(prompt, maxTokens: 64);

        Assert.Contains("Test reussi", result);
    }
}
