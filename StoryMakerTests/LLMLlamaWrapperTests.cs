using System.Threading.Tasks;
using Xunit;
using StoryMaker.Agents;

namespace StoryMakerTests;

public class LLMLlamaWrapperTests
{
    [Fact]
    public void CanCreateWrapper()
    {
        Assert.Throws<System.IO.FileNotFoundException>(() => new LLMLlamaWrapper(new LLMModel("dummy")));
    }
}
