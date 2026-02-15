using System.Threading.Tasks;
using Xunit;
using StoryMaker.Agents;

namespace StoryMakerTests;

public class LLMLlamaWrapperIntegrationTests
{
    [Fact]
    public void CanCreateWrapper()
    {
        Assert.Throws<System.IO.FileNotFoundException>(() => new LLMAgent(new LLMModel("dummy")));
    }

    [Fact]
    public async Task CreateDarkChampion_CanInitializeAndGenerateSimpleResponse()
    {
        var w = LLMFactory.CreateDarkChampion();
        LLMFactory.ConfigureAsAssistant(w);
        Assert.True(w.IsInitialized, w.InitError);

        var prompt = "Ceci est un test, reponds uniquement 'Test reussi'";
        var result = await w.GenerateAnswer(prompt, maxTokens: 64);

        Assert.Contains("Test reussi", result);
    }

    [Fact]
    public async Task CreateGemma_CanInitializeAndGenerateSimpleResponse()
    {
        var w = LLMFactory.CreateGemma();
        LLMFactory.ConfigureAsAssistant(w);
        Assert.True(w.IsInitialized, w.InitError);

        var prompt = "Ceci est un test, reponds uniquement 'Test reussi'";
        var result = await w.GenerateAnswer(prompt, maxTokens: 64);

        Assert.Contains("Test reussi", result);
    }
}
