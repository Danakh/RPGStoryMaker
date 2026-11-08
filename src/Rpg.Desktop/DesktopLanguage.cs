using System.Globalization;
using Rpg.Localization;

namespace Rpg.Desktop;

/// <summary>Language of a desktop application's windows (French or English); windows re-translate on <see cref="Changed"/>.</summary>
public sealed class DesktopLanguage
{
    public DesktopLanguage(string? code = null) =>
        Current = Languages.TryParse(code ?? CultureInfo.CurrentUICulture.Name, out var language) ? language : Languages.Default;

    public Language Current { get; private set; }

    public event Action? Changed;

    public string T(string french, string english) => Current.Pick(french, english);

    public string T(LocalizedText text) => text[Current];

    public void Set(Language language)
    {
        if (language == Current)
            return;
        Current = language;
        Changed?.Invoke();
    }
}
