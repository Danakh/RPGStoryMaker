using Rpg.Localization;

namespace Rpg.Localization.Tests;

public class NumberWordsTests
{
    [Theory]
    [InlineData(0, "zéro", "zero")]
    [InlineData(16, "seize", "sixteen")]
    [InlineData(21, "vingt et un", "twenty-one")]
    [InlineData(48, "quarante-huit", "forty-eight")]
    [InlineData(70, "soixante-dix", "seventy")]
    [InlineData(71, "soixante et onze", "seventy-one")]
    [InlineData(80, "quatre-vingts", "eighty")]
    [InlineData(81, "quatre-vingt-un", "eighty-one")]
    [InlineData(99, "quatre-vingt-dix-neuf", "ninety-nine")]
    public void SmallNumbers(int number, string french, string english) =>
        Assert.Equal((french, english), (NumberWords.Of(number, Language.French), NumberWords.Of(number, Language.English)));

    [Theory]
    [InlineData("Il y a 3 jours, 12 hommes.", "Il y a trois jours, douze hommes.")]
    [InlineData("À 2-3 km, 1d6, 14:30, 2,5 kg, 1204", "À 2-3 km, 1d6, 14:30, 2,5 kg, 1204")]
    public void OnlyWhatStandsAlone_IsSpelledOut(string text, string spelled) => Assert.Equal(spelled, NumberWords.SpellOut(text, Language.French));

    [Fact]
    public void AnEnglishCompound_IsSpelledOut() => Assert.Equal("A three-day walk.", NumberWords.SpellOut("A 3-day walk.", Language.English));
}
