using Rpg.Game.AutoPlay;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The questions of a creation answered without a player (<see cref="CreationReplay{TSheet}.Automatic"/>).</summary>
public class CreationReplayTests
{
    private static readonly LocalizedText Section = new("Test", "Test"), Refused = new("Non.", "No.");

    private static CreationQuestion Choice(params string[] ids) =>
        new(Section, Section, CreationInputKind.Choice) { Options = [.. ids.Select(id => new CreationOption(id, new(id, id)))] };

    /// <summary>Its rules refuse some of the first picks, one because of an answer before it.</summary>
    private static string Build(CreationReplay<string> replay)
    {
        var color = replay.Answer(Choice("red", "green", "blue"), a => a[0] == "red" ? Refused : null)[0];
        var shape = replay.Answer(Choice("square", "round"), a => a[0] == "square" && color == "green" ? Refused : null)[0];
        var points = replay.Answer(new(Section, Section, CreationInputKind.Numbers) { Options = [new("a", Section), new("b", Section)], Minimum = 1, Maximum = 4, Total = 6 });
        return $"{color} {shape} {string.Join('+', points)}";
    }

    [Fact]
    public void Automatic_GivesWhatReplayingEveryAnswerGives()
    {
        var answers = AutoChoices.Answer(given => CreationReplay<string>.Next(given, Build, _ => null));

        Assert.StartsWith("green round ", CreationReplay<string>.Automatic(Build));
        Assert.Equal(CreationReplay<string>.Complete(answers!, Build, Refused), CreationReplay<string>.Automatic(Build));
    }

    [Fact]
    public void Automatic_IsNull_WhenAQuestionRefusesEveryAnswer() =>
        Assert.Null(CreationReplay<string>.Automatic(replay => replay.Answer(Choice("red", "green"), _ => Refused)[0]));
}
