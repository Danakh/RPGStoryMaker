namespace Rpg.Web;

/// <summary>
/// What is selected in the library (a world, a campaign: the columns to their right show only what belongs to them), kept
/// while the page is open in the tab so that every "back to the library" link finds it again.
/// </summary>
public sealed class LibrarySelection
{
    /// <summary>Selects what belongs to nothing: the adventures without a world, or without a campaign. Not a valid content id.</summary>
    public const string None = "-";

    public string? SystemId { get; private set; }
    /// <summary>Id of the world, <see cref="None"/>, or null: every world.</summary>
    public string? WorldId { get; private set; }
    /// <summary>Id of the campaign, <see cref="None"/>, or null: every campaign.</summary>
    public string? CampaignId { get; private set; }

    public void Select(string systemId, string? worldId, string? campaignId) => (SystemId, WorldId, CampaignId) = (systemId, worldId, campaignId);

    /// <summary>The library of this system, with its selection.</summary>
    public string Href(string systemId)
    {
        var href = $"library?system={Uri.EscapeDataString(systemId)}";
        if (systemId != SystemId)
            return href;
        return href + (WorldId is null ? "" : $"&world={Uri.EscapeDataString(WorldId)}") + (CampaignId is null ? "" : $"&campaign={Uri.EscapeDataString(CampaignId)}");
    }
}
