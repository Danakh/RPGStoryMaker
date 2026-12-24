using Rpg.AI;
using Rpg.Game.Images;
using Rpg.Game.Story;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The illustrations of a told story: chosen and placed by the author model.</summary>
public class StoryIllustrationsTests
{
    private static readonly StoryToIllustrate Story = new(Language.French, "Le pari", "Thorin leva sa chope.\n\nLéa rit.\n\nLa nuit tomba.", 2,
        [new("Thorin", StoryPersonKind.Companion, "Nain à la barbe rousse")], "Lieu : la taverne.");

    [Fact]
    public async Task TheAuthor_ReadsTheNumberedStory_AndPlacesThePictures()
    {
        var author = new ScriptedProvider(["<think>1 | no | no</think>\n3 | La nuit | dark village street\n1 | Le toast | red-bearded dwarf raising a mug"]);

        var plan = await StoryIllustrations.PlanAsync(Story, author);

        Assert.Equal([new PlannedIllustration(1, "Le toast", "red-bearded dwarf raising a mug"), new(3, "La nuit", "dark village street")], plan);
        var request = Assert.Single(author.Requests);
        Assert.Contains("exactly 2 moment(s)", request.Messages[0].Content);
        Assert.Contains("in French", request.Messages[0].Content);
        Assert.Contains("[1] Thorin leva sa chope.\n[2] Léa rit.\n[3] La nuit tomba.", request.Messages[1].Content);
        Assert.Contains("Nain à la barbe rousse", request.Messages[1].Content);
    }

    [Fact]
    public void AnUntidyAnswer_KeepsItsUsableLines()
    {
        var plan = StoryIllustrations.Read("""
            Here are the pictures:
            | paragraph | caption | prompt |
            |---|---|---|
            | [2] | **Le rire** | "a laughing waitress" |
            2. 4 | « Le départ » | travellers on a road
            4 | twice the same place | another road
            9 | beyond the end | nothing
            0 | before the start | nothing
            """, paragraphs: 5, count: 6);

        Assert.Equal([new PlannedIllustration(2, "Le rire", "a laughing waitress"), new(4, "Le départ", "travellers on a road")], plan);
        Assert.Single(StoryIllustrations.Read("1 | a | b\n2 | c | d", 5, 1));
        Assert.Throws<LlmException>(() => StoryIllustrations.Read("I cannot draw.", 5, 2));
    }

    [Fact]
    public void ThePortraitOfAPerson_IsGivenToTheAuthor()
    {
        var user = StoryIllustrations.Prompt(Story with
        {
            People = [new("Thorin", StoryPersonKind.Companion, "Nain", Portrait: "dwarf, braided red beard"), new("Léa", StoryPersonKind.Other, "serveuse")],
        }).Messages[1].Content;

        Assert.Contains("- Thorin: Nain\n  Portrait: dwarf, braided red beard\n- Léa: serveuse\n\n", user);
    }

    [Fact]
    public void AStoryShorterThanThePicturesAskedFor_GetsOnePerParagraph() =>
        Assert.Contains("exactly 3 moment(s)", StoryIllustrations.Prompt(Story with { Count = 6 }).Messages[0].Content);
}
