namespace Rpg.Web;

/// <summary>
/// What the application hosting the interface offers. The server's client has everything; the browser demo answers the API
/// in the page itself: no live connection (hubs), no account, no administration; the models are the ones the page calls.
/// </summary>
/// <param name="LiveUpdates">SignalR hubs (streamed narration, models changing): else every turn goes through the API.</param>
/// <param name="Demo">Soroto in the browser (GitHub Pages): the page's own models, the games kept in the browser.</param>
/// <param name="Downloads">Where to get Soroto (the page links to its releases).</param>
public sealed record ClientFeatures(bool LiveUpdates = true, bool Demo = false, string? Downloads = null)
{
    public static ClientFeatures Server { get; } = new();

    public static ClientFeatures BrowserDemo { get; } = new(LiveUpdates: false, Demo: true);
}
