namespace StoryMaker.Games;

public class StoryContext
{
    public string WorldDescription { get; init; } = "";
    public IReadOnlyList<string> PlayerDescriptions { get; init; } = Array.Empty<string>();
    public List<string> ArchivedSummaries { get; } = new();

    public void Archive(string summary) => ArchivedSummaries.Add(summary);

    public string BuildPastSummary() =>
        ArchivedSummaries.Count == 0
            ? ""
            : string.Join("\n---\n", ArchivedSummaries);
}
