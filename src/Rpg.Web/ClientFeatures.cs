namespace Rpg.Web;

/// <summary>
/// What the application hosting the interface offers. The server's client has everything; the browser demo answers the API
/// in the page itself: no live connection (hubs), no account, no model, no administration.
/// </summary>
/// <param name="LiveUpdates">SignalR hubs (streamed narration, models changing): else every turn goes through the API.</param>
/// <param name="Demo">The browser demo (GitHub Pages): a game master without model, the games kept in the browser.</param>
/// <param name="SuggestedAdventure">The adventure the new game form offers first (the demo's own).</param>
/// <param name="Downloads">Where to get Soroto (the demo links to its releases).</param>
public sealed record ClientFeatures(bool LiveUpdates = true, bool Demo = false, string? SuggestedAdventure = null, string? Downloads = null)
{
    public static ClientFeatures Server { get; } = new();

    public static ClientFeatures BrowserDemo { get; } = new(LiveUpdates: false, Demo: true);
}
