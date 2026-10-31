using System.Text.Json;

namespace Rpg.Localization.Tests;

public class LocalizedTextTests
{
    [Fact]
    public void Get_ReturnsTheRequestedLanguage()
    {
        var text = new LocalizedText("Bâton de combat", "Quarterstaff");

        Assert.Equal("Bâton de combat", text[Language.French]);
        Assert.Equal("Quarterstaff", text[Language.English]);
    }

    [Fact]
    public void Create_EvaluatesOncePerLanguage()
    {
        var name = new LocalizedText("Intuition", "Insight");

        var text = LocalizedText.Create(l => l.Pick($"Test de Sagesse ({name[l]})", $"Wisdom ({name[l]}) check"));

        Assert.Equal("Test de Sagesse (Intuition)", text.French);
        Assert.Equal("Wisdom (Insight) check", text.English);
    }

    [Fact]
    public void Json_RoundTrips()
    {
        var text = new LocalizedText("Arc long", "Longbow");

        var json = JsonSerializer.Serialize(text);
        var back = JsonSerializer.Deserialize<LocalizedText>(json);

        Assert.Equal("""{"fr":"Arc long","en":"Longbow"}""", json);
        Assert.Equal(text, back);
    }

    [Theory]
    [InlineData("""{"fr":"Arc long"}""")]
    [InlineData("""{"en":"Longbow"}""")]
    [InlineData("""{"fr":"Arc long","en":""}""")]
    [InlineData("""{"fr":"Arc long","en":"Longbow","de":"Langbogen"}""")]
    [InlineData("\"Arc long\"")]
    public void Json_RejectsMissingOrUnsupportedTranslations(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<LocalizedText>(json));
    }

    [Fact]
    public void ToString_ShowsBothLanguagesToRevealMissingLanguageChoice()
    {
        Assert.Equal("Arc long | Longbow", new LocalizedText("Arc long", "Longbow").ToString());
    }

    [Theory]
    [InlineData("fr", Language.French)]
    [InlineData("fr-FR", Language.French)]
    [InlineData("Français", Language.French)]
    [InlineData("en", Language.English)]
    [InlineData("en-GB", Language.English)]
    [InlineData("english", Language.English)]
    public void Languages_TryParse(string text, Language expected)
    {
        Assert.True(Languages.TryParse(text, out var language));
        Assert.Equal(expected, language);
    }

    [Theory]
    [InlineData("de")]
    [InlineData("")]
    [InlineData(null)]
    public void Languages_TryParse_RejectsUnsupported(string? text)
    {
        Assert.False(Languages.TryParse(text, out _));
    }

    [Fact]
    public void LocalizedException_MessageIsEnglish()
    {
        var ex = new LocalizedException("Objet inconnu.", "Unknown item.");

        Assert.Equal("Unknown item.", ex.Message);
        Assert.Equal("Objet inconnu.", ex.Text.French);
    }
}
