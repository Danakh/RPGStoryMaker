using Microsoft.AspNetCore.Components;

namespace Rpg.Web;

/// <summary>Base for components with translated texts: exposes <see cref="T"/> and re-renders when the language changes.</summary>
public abstract class LocalizedComponent : ComponentBase, IDisposable
{
    [Inject]
    protected UiLanguage L { get; set; } = null!;

    protected string T(string french, string english) => L.T(french, english);

    protected override void OnInitialized()
    {
        L.Changed += OnLanguageChanged;
        base.OnInitialized();
    }

    private void OnLanguageChanged() => InvokeAsync(StateHasChanged);

    public void Dispose()
    {
        L.Changed -= OnLanguageChanged;
        GC.SuppressFinalize(this);
    }
}
