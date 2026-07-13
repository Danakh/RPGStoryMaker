using StoryMaker.Games;
using StoryMaker.Localization;
using StoryMaker.RawData;
using Xunit;

namespace StoryMakerTests;

// Parsing tests — no model file needed (the Narrator only touches the model when a scene starts).
public class NarratorParsingTests
{
    private static Narrator CreateNarrator(out StoryData story)
    {
        var localized = new FrenchLocalizedStrings();
        story = new StoryData { SceneTypes = localized.DefaultSceneTypes };
        return new Narrator(story, null!, localized);
    }

    [Fact]
    public void ParseSceneSuggestion_ReadsAllFrenchFields()
    {
        var narrator = CreateNarrator(out _);

        var suggestion = narrator.ParseSceneSuggestion(
            "TYPE: Combat\nTITRE: L'embuscade\nDESCRIPTION: Des bandits attaquent.\nCHAPITRE: NOUVEAU\nTITRE_CHAPITRE: La traque");

        Assert.Equal("Combat", suggestion.Type);
        Assert.Equal("L'embuscade", suggestion.Title);
        Assert.Equal("Des bandits attaquent.", suggestion.Description);
        Assert.True(suggestion.NewChapter);
        Assert.Equal("La traque", suggestion.NextChapterTitle);
    }

    [Fact]
    public void ParseSceneSuggestion_SameChapterAndUnknownType_FallsBack()
    {
        var narrator = CreateNarrator(out var story);

        var suggestion = narrator.ParseSceneSuggestion(
            "TYPE: Course-poursuite\nTITRE: Fuite\nDESCRIPTION: Ils fuient.\nCHAPITRE: MEME");

        // Unknown type snaps onto the first configured scene type.
        Assert.Equal(story.SceneTypes[0].Name, suggestion.Type);
        Assert.False(suggestion.NewChapter);
    }

    [Fact]
    public void ParseCharacters_ReadsBlocks()
    {
        var narrator = CreateNarrator(out _);

        var characters = narrator.ParseCharacters(
            "NOM: Garrick\nOCCUPATION: Forgeron\nMOTIVATIONS: Retrouver sa fille disparue\nTRAITS: bourru, honnête\n" +
            "NOM: Mira\nOCCUPATION: Aubergiste\nMOTIVATIONS: Protéger son commerce");

        Assert.Equal(2, characters.Count);
        Assert.Equal("Garrick", characters[0].Name);
        Assert.Equal("Forgeron", characters[0].Occupation);
        Assert.Equal(new[] { "bourru", "honnête" }, characters[0].Traits);
        Assert.Equal("Mira", characters[1].Name);
        Assert.Empty(characters[1].Traits);
    }

    [Fact]
    public void ParseCharacters_None_ReturnsEmpty()
    {
        var narrator = CreateNarrator(out _);
        Assert.Empty(narrator.ParseCharacters("AUCUN"));
    }
}
