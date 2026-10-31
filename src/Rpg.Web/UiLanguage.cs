using System.Net.Http.Headers;
using Rpg.Localization;

namespace Rpg.Web;

/// <summary>
/// Current interface language. Components translate their texts with <see cref="T"/> and re-render on <see cref="Changed"/>;
/// API calls carry the language in Accept-Language so server-generated texts (dice breakdowns, errors) match.
/// </summary>
public sealed class UiLanguage(HttpClient http)
{
    public Language Current { get; private set; } = Languages.Default;

    public event Action? Changed;

    public string T(string french, string english) => Current.Pick(french, english);

    public void Set(Language language)
    {
        Current = language;
        http.DefaultRequestHeaders.AcceptLanguage.Clear();
        http.DefaultRequestHeaders.AcceptLanguage.Add(new StringWithQualityHeaderValue(language.Code()));
        Changed?.Invoke();
    }

    /// <summary>Initial language from the browser, if supported.</summary>
    public void InitializeFrom(string? browserLanguage) =>
        Set(Languages.TryParse(browserLanguage, out var language) ? language : Languages.Default);
}
