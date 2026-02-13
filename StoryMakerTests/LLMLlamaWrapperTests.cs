using System.Threading.Tasks;
using Xunit;
using StoryMaker;

namespace StoryMakerTests;

public class LLMLlamaWrapperTests
{
    [Fact]
    public void CanCreateWrapper()
    {
        Assert.Throws<System.IO.FileNotFoundException>(() => new LLMLlamaWrapper("dummy"));
    }
}
