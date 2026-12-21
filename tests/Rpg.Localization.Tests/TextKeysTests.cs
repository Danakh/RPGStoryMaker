namespace Rpg.Localization.Tests;

public class TextKeysTests
{
    [Fact]
    public void Words_AreCutThenNormalized() =>
        Assert.Equal(["mira", "prends", "l", "epee", "no", "2"], TextKeys.Words("Mira, prends l’Épée no 2 !"));

    [Fact]
    public void Words_OfADecomposedAccent_AreNotCut() =>
        Assert.Equal(["epee"], TextKeys.Words("e\u0301pe\u0301e"));

    [Fact]
    public void Same_IgnoresCaseAccentsAndSpaces_InEitherLanguage()
    {
        Assert.True(TextKeys.Same("tres difficile", new LocalizedText("Très difficile", "Very hard")));
        Assert.True(TextKeys.Same("VeryHard", new LocalizedText("Très difficile", "Very hard")));
        Assert.False(TextKeys.Same(null, "x"));
    }
}
