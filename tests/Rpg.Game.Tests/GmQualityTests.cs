using Rpg.AI;

namespace Rpg.Game.Tests;

/// <summary>How much the engine asks of the GM model: low for local servers, medium for hosted models.</summary>
public class GmQualityTests
{
    [Theory]
    [InlineData(LlmProviderKind.OpenAiCompatible, GmQuality.Low)]
    [InlineData(LlmProviderKind.ServerTestModel, GmQuality.Low)]
    [InlineData(LlmProviderKind.ClaudeCode, GmQuality.Medium)]
    [InlineData(LlmProviderKind.Anthropic, GmQuality.Medium)]
    [InlineData(LlmProviderKind.Codex, GmQuality.Medium)]
    public void TheDefault_DependsOnTheProvider(LlmProviderKind kind, GmQuality expected) => Assert.Equal(expected, GmQualities.Default(kind));

    [Fact]
    public void Parse_ReadsLowAndMedium_CaseIgnored()
    {
        Assert.Equal(GmQuality.Low, GmQualities.Parse("low"));
        Assert.Equal(GmQuality.Medium, GmQualities.Parse(" Medium "));
        Assert.Null(GmQualities.Parse("high"));
        Assert.Null(GmQualities.Parse(null));
        Assert.Equal("medium", GmQualities.Name(GmQuality.Medium));
    }
}
