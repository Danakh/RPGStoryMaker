using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rpg.Localization;

/// <summary>
/// A user-facing text in every supported language. Rules and content never produce plain strings for the user:
/// they produce <see cref="LocalizedText"/>, and the presentation layer (CLI, server, web) picks the language.
/// In JSON: <c>{ "fr": "…", "en": "…" }</c>, both required.
/// </summary>
[JsonConverter(typeof(LocalizedTextJsonConverter))]
public sealed class LocalizedText : IEquatable<LocalizedText>
{
    public LocalizedText(string french, string english)
    {
        French = french ?? throw new ArgumentNullException(nameof(french));
        English = english ?? throw new ArgumentNullException(nameof(english));
    }

    public string French { get; }
    public string English { get; }

    public string this[Language language] => Get(language);

    public string Get(Language language) => language == Language.English ? English : French;

    /// <summary>Builds a text by evaluating <paramref name="build"/> once per language, e.g. to compose other texts.</summary>
    public static LocalizedText Create(Func<Language, string> build) => new(build(Language.French), build(Language.English));

    /// <summary>A text identical in every language (proper nouns, numbers).</summary>
    public static LocalizedText Invariant(string text) => new(text, text);

    public static LocalizedText Empty { get; } = Invariant("");

    public bool Equals(LocalizedText? other) =>
        other is not null && French == other.French && English == other.English;

    public override bool Equals(object? obj) => Equals(obj as LocalizedText);

    public override int GetHashCode() => HashCode.Combine(French, English);

    /// <summary>
    /// Shows both languages on purpose: a LocalizedText interpolated into a string without choosing
    /// a language is a bug, and this makes it visible.
    /// </summary>
    public override string ToString() => $"{French} | {English}";
}

public sealed class LocalizedTextJsonConverter : JsonConverter<LocalizedText>
{
    public LocalizedTextJsonConverter()
    {
    }

    /// <param name="monolingual">
    /// Also accepts a plain JSON string, read as <see cref="LocalizedText.Invariant"/>, and writes invariant texts as plain strings:
    /// for content written by players in a single language (worlds, campaigns, adventures of their own). Put it in the
    /// serializer options of that content only; the system's content stays bilingual.
    /// </param>
    public LocalizedTextJsonConverter(bool monolingual) => Monolingual = monolingual;

    public bool Monolingual { get; }

    public override LocalizedText Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (Monolingual && reader.TokenType == JsonTokenType.String)
        {
            var text = reader.GetString();
            if (string.IsNullOrWhiteSpace(text))
                throw new JsonException("Empty text.");
            return LocalizedText.Invariant(text);
        }
        if (reader.TokenType != JsonTokenType.StartObject)
            throw new JsonException("A localized text must be an object { \"fr\": \"…\", \"en\": \"…\" }.");

        string? french = null, english = null;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var property = reader.GetString();
            reader.Read();
            var value = reader.GetString();
            switch (property)
            {
                case "fr": french = value; break;
                case "en": english = value; break;
                default: throw new JsonException($"Unsupported language \"{property}\" in localized text.");
            }
        }

        if (string.IsNullOrWhiteSpace(french) || string.IsNullOrWhiteSpace(english))
            throw new JsonException($"Localized text missing a translation (fr: \"{french}\", en: \"{english}\").");
        return new LocalizedText(french, english);
    }

    public override void Write(Utf8JsonWriter writer, LocalizedText value, JsonSerializerOptions options)
    {
        if (Monolingual && value.French == value.English)
        {
            writer.WriteStringValue(value.French);
            return;
        }
        writer.WriteStartObject();
        writer.WriteString("fr", value.French);
        writer.WriteString("en", value.English);
        writer.WriteEndObject();
    }
}

/// <summary>An error meant for the user, carrying its message in every language. <see cref="Exception.Message"/> is English, for logs.</summary>
public class LocalizedException(LocalizedText text, Exception? innerException = null) : Exception(text.English, innerException)
{
    public LocalizedText Text { get; } = text;

    public LocalizedException(string french, string english, Exception? innerException = null)
        : this(new LocalizedText(french, english), innerException)
    {
    }
}
