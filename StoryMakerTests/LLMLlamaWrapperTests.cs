using System.Threading.Tasks;
using Xunit;
using StoryMaker;

namespace StoryMakerTests;

public class LLMLlamaWrapperTests
{
    [Fact]
    public void CanCreateWrapper()
    {
        var w = new LLMLlamaWrapper("dummy");
        Assert.False(w.IsInitialized);
        Assert.NotNull(w.InitError);
    }

    [Fact]
    public async Task GenerateAsync_ThrowsWhenNotInitialized()
    {
        var w = new LLMLlamaWrapper("dummy");
        await Assert.ThrowsAsync<System.Exception>(() => w.GenerateAsync("hi"));
    }
}
