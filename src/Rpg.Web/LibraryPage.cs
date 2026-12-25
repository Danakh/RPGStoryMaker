using Microsoft.AspNetCore.Components;

namespace Rpg.Web;

/// <summary>
/// Base of the library pages showing one world, campaign or adventure ("library/{system}/{kind}/{id}"): loads its
/// detailed view, with the GM's secrets only when "?spoilers=true", and builds links to the other pages.
/// </summary>
/// <typeparam name="TView">The detailed view returned by "api/systems/{system}/{kind}s/{id}".</typeparam>
public abstract class LibraryPage<TView> : LocalizedComponent where TView : class
{
    [Inject]
    protected ApiClient Api { get; set; } = null!;

    [Inject]
    protected NavigationManager Nav { get; set; } = null!;

    [Inject]
    private LibrarySelection Selection { get; set; } = null!;

    [Parameter]
    public string SystemId { get; set; } = "";

    [Parameter]
    public string Id { get; set; } = "";

    [SupplyParameterFromQuery(Name = "spoilers")]
    public bool Spoilers { get; set; }

    /// <summary>"world", "campaign" or "adventure".</summary>
    protected abstract string Kind { get; }

    protected TView? View { get; private set; }

    protected string? Error { get; private set; }

    private string? _loaded;

    protected override async Task OnParametersSetAsync()
    {
        // Same-page navigations (anchors) call this again: reload only when the content or the spoilers change.
        var key = $"{SystemId}/{Id}/{Spoilers}";
        if (key != _loaded)
        {
            _loaded = key;
            await LoadAsync();
        }
    }

    protected override Task OnLanguageChangedAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        Error = null;
        try
        {
            View = await Api.GetAsync<TView>($"api/systems/{SystemId}/{Kind}s/{Uri.EscapeDataString(Id)}{(Spoilers ? "?spoilers=true" : "")}");
        }
        catch (ApiException ex)
        {
            View = null;
            Error = ex.Message;
        }
    }

    /// <summary>Shows or hides the GM's secrets (kept in the address).</summary>
    protected void ToggleSpoilers() => Nav.NavigateTo(Link(Kind, Id, !Spoilers));

    /// <summary>Another page of the library, keeping the spoilers choice; <paramref name="anchor"/> = an element id in it.</summary>
    protected string Link(string kind, string id, string? anchor = null) => Link(kind, id, Spoilers) + (anchor is null ? "" : "#" + anchor);

    /// <summary>An element of this page.</summary>
    protected string Anchor(string anchor) => Link(Kind, Id, anchor);

    private string Link(string kind, string id, bool spoilers) => $"library/{SystemId}/{kind}/{Uri.EscapeDataString(id)}{(spoilers ? "?spoilers=true" : "")}";

    protected string LibraryLink => Selection.Href(SystemId);

    /// <summary>Download of the player's content as a file (with its world when it is the player's: <paramref name="withWorld"/>).</summary>
    protected string ExportLink(bool withWorld = false) =>
        $"api/systems/{Uri.EscapeDataString(SystemId)}/content/export/{Kind}/{Uri.EscapeDataString(Id)}{(withWorld ? "?world=true" : "")}";

    protected string EditLink => $"content/edit/{Kind}/{Uri.EscapeDataString(Id)}?system={Uri.EscapeDataString(SystemId)}";

    /// <summary>The creation page, changing this content with a chatbot or the author model.</summary>
    protected string ReviseLink => $"library/create/{Kind}?system={Uri.EscapeDataString(SystemId)}&revise={Uri.EscapeDataString(Id)}";

    /// <summary>Deletes the player's content shown, then goes back to the library.</summary>
    protected async Task DeleteAsync()
    {
        try
        {
            await Api.DeleteAsync($"api/systems/{SystemId}/content/{Kind}/{Uri.EscapeDataString(Id)}");
            Nav.NavigateTo(LibraryLink);
        }
        catch (ApiException ex)
        {
            Error = ex.Message;
        }
    }
}
