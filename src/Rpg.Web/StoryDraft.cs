using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>
/// The story maker's settings and the stories written, kept while the page is open in the tab (leaving the page and coming
/// back finds them as they were).
/// </summary>
public sealed class StoryDraft
{
    /// <summary>"system/id" of the chosen game; empty: none.</summary>
    public string Game { get; set; } = "";
    public StoryCastDto? Cast { get; set; }
    public List<StoryPersonDto> People { get; } = [];
    public string Frame { get; set; } = "";
    public string Scene { get; set; } = "";
    public string Context { get; set; } = "";
    public int Words { get; set; } = 2000;
    /// <summary>fr or en; empty: the interface's.</summary>
    public string Language { get; set; } = "";
    /// <summary>The stories written, the latest first.</summary>
    public List<StoryDto> Stories { get; } = [];
}
