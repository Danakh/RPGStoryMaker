using Rpg.Cli.Abstractions;

namespace Rpg.Systems.Srd521.Cli.Tests;

public class CliArgsTests
{
    /// <summary>A switch missing from <see cref="CliOptions.Flags"/> takes the next word for its value, or is refused at the end of the line.</summary>
    [Theory]
    [InlineData("no-highlights")]
    [InlineData("no-suggestions")]
    [InlineData("no-read-intents")]
    [InlineData("no-generate-scenes")]
    [InlineData("no-introduction")]
    [InlineData("no-quest-rewrite")]
    [InlineData("no-quest-writing")]
    [InlineData("no-map-writing")]
    public void ASwitchOfAGame_TakesNoValue(string flag)
    {
        var args = new CliArgs(["play", $"--{flag}", "new"], CliOptions.Flags);
        Assert.True(args.HasFlag(flag));
        Assert.Equal(["play", "new"], args.Positional);
    }
}
