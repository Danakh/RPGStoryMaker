using Microsoft.AspNetCore.Components;

namespace Rpg.Web;

/// <summary>Base for the pages that show the active rule system's content and follow the header's choice.</summary>
public abstract class SystemComponent : LocalizedComponent
{
    [Inject]
    protected ActiveSystem Systems { get; set; } = null!;

    protected override void OnInitialized()
    {
        base.OnInitialized();
        Systems.Changed += OnSystemChanged;
    }

    private void OnSystemChanged() => InvokeAsync(async () =>
    {
        await OnSystemChangedAsync();
        StateHasChanged();
    });

    /// <summary>Another system is active (<see cref="ActiveSystem.Id"/>), perhaps by the component's own doing; it re-renders afterwards.</summary>
    protected abstract Task OnSystemChangedAsync();

    protected override void OnDispose() => Systems.Changed -= OnSystemChanged;
}
