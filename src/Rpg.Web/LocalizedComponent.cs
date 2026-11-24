using Microsoft.AspNetCore.Components;

namespace Rpg.Web;

/// <summary>Base for components with translated texts: exposes <see cref="T"/> and re-renders when the language changes.</summary>
public abstract class LocalizedComponent : ComponentBase, IDisposable
{
    [Inject]
    protected UiLanguage L { get; set; } = null!;

    protected string T(string french, string english) => L.T(french, english);

    /// <summary>A colon after a label: French puts a space before it.</summary>
    protected string Colon => T(" :", ":");

    /// <summary>
    /// The party an adventure or a campaign is balanced for ("advised party: hero + 1 companion"); empty for a character
    /// alone (<c>PartySize</c> 1).
    /// </summary>
    protected string PartyAdvice(int partySize)
    {
        if (partySize <= 1)
            return "";
        var companions = partySize - 1;
        var plural = companions > 1 ? "s" : "";
        return T($"groupe conseillé : héros + {companions} compagnon{plural}", $"advised party: hero + {companions} companion{plural}");
    }

    /// <summary><see cref="PartyAdvice"/> after a dash, to follow other details; empty for a character alone.</summary>
    protected string PartySuffix(int partySize) => partySize <= 1 ? "" : " — " + PartyAdvice(partySize);

    protected override void OnInitialized()
    {
        L.Changed += OnLanguageChanged;
        base.OnInitialized();
    }

    private void OnLanguageChanged() => InvokeAsync(async () =>
    {
        await OnLanguageChangedAsync();
        StateHasChanged();
    });

    /// <summary>Reloads server-generated texts in the new language; the component re-renders afterwards.</summary>
    protected virtual Task OnLanguageChangedAsync() => Task.CompletedTask;

    public void Dispose()
    {
        L.Changed -= OnLanguageChanged;
        OnDispose();
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the component's own resources.</summary>
    protected virtual void OnDispose()
    {
    }
}
