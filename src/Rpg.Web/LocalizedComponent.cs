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
