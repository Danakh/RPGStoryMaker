using Rpg.Game.AutoPlay;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

public class PartyNameTests
{
    private static readonly Party Group = new(new FakeCharacter(new("Ana", 0)),
        [new PartyMember("m", new FakeCharacter(new("Mira", 0))), new PartyMember("b", new FakeCharacter(new("Bran Alder", 0)))]);

    [Theory]
    [InlineData("Mira, allume ta lampe.", "Mira")]
    [InlineData("Je demande à Bran d'ouvrir la porte.", "Bran Alder")]
    [InlineData("I ask bran alder to wait.", "Bran Alder")]
    [InlineData("La vue est admirable.", null)]
    [InlineData("Ana ouvre la porte.", null)]
    public void Named_FindsTheCompanionByAWordOfTheText(string text, string? expected) =>
        Assert.Equal(expected, Group.Named(text)?.Name);

    /// <summary>Numbers that must add up are spread; the next attempts spread them elsewhere.</summary>
    [Fact]
    public void AnAutomaticAnswer_SpreadsATotal()
    {
        var question = new CreationQuestion(LocalizedText.Invariant("s"), LocalizedText.Invariant("p"), CreationInputKind.Numbers)
        {
            Options = [.. "abcd".Select(c => new CreationOption(c.ToString(), LocalizedText.Invariant(c.ToString())))],
            Maximum = 2,
            Total = 3,
        };
        CreationStep Next(IReadOnlyList<IReadOnlyList<string>> answers) =>
            CreationReplay<string>.Next(answers, replay => string.Join("", replay.Answer(question)), _ => null);

        var answer = Assert.Single(AutoChoices.Answer(Next)!);
        Assert.Equal(["1", "1", "1", "0"], answer);
        Assert.NotNull(Next([["2", "2", "0", "0"]]).Error);
        Assert.NotNull(Next([["3", "0", "0", "0"]]).Error);
    }
}
