using Rpg.Contracts;

namespace Rpg.Web;

/// <summary>
/// The story maker's settings while the page is open in the tab (leaving the page and coming back finds them as they were),
/// and the latest stories written with the settings they were written from (<see cref="History"/>, kept in the browser).
/// </summary>
public sealed class StoryDraft
{
    /// <summary>How many stories <see cref="History"/> keeps.</summary>
    public const int MaxHistory = 20;

    /// <summary>How many stories can be written in a row from the same settings: fewer than <see cref="MaxHistory"/>, so that a series never drops its own.</summary>
    public const int MaxCopies = 10;

    /// <summary>"system/id" of the chosen game; empty: none.</summary>
    public string Game { get; set; } = "";
    public StoryCastDto? Cast { get; set; }
    public List<StoryPersonDto> People { get; } = [];
    public string Frame { get; set; } = "";
    public string Scene { get; set; } = "";
    public string Context { get; set; } = "";
    public int Words { get; set; } = 2000;
    /// <summary>How many illustrations are drawn once the story is written.</summary>
    public int Images { get; set; }
    /// <summary>How many stories are written in a row from the same settings, to compare them.</summary>
    public int Copies { get; set; } = 1;
    /// <summary>fr or en; empty: the interface's.</summary>
    public string Language { get; set; } = "";
    /// <summary>The settings column is folded: the story takes the whole width.</summary>
    public bool SettingsHidden { get; set; }

    /// <summary>The latest stories, the latest first; null until read from the browser.</summary>
    public List<StoryRecord>? History { get; set; }
    /// <summary>The story shown.</summary>
    public StoryRecord? Shown { get; set; }
    /// <summary>The pictures read from the browser or drawn since the page is open, by <see cref="StoryIllustration.Id"/>: data URLs.</summary>
    public Dictionary<string, string> Pictures { get; } = [];

    /// <summary>The settings as they are now, with the story written from them.</summary>
    public StoryRecord Record(StoryDto story) =>
        new(DateTimeOffset.Now, Game, [.. People], Frame, Scene, Context, Words, Language, story) { Images = Images };

    /// <summary>Puts back the settings a story was written from.</summary>
    public void Restore(StoryRecord record)
    {
        Game = record.Game;
        People.Clear();
        People.AddRange(record.People);
        Frame = record.Frame;
        Scene = record.Scene;
        Context = record.Context;
        Words = record.Words;
        Images = record.Images;
        Language = record.Language;
        Shown = record;
    }
}

/// <summary>A story written and the settings it was written from.</summary>
public sealed record StoryRecord(DateTimeOffset Written, string Game, IReadOnlyList<StoryPersonDto> People, string Frame, string Scene,
    string Context, int Words, string Language, StoryDto Story)
{
    /// <summary>How many illustrations were asked for.</summary>
    public int Images { get; init; }
    /// <summary>Its place in a series written from the same settings ("2/5"); null: written alone.</summary>
    public string? Series { get; init; }
    /// <summary>The illustrations drawn, their pictures being kept apart.</summary>
    public List<StoryIllustration> Illustrations { get; init; } = [];
}

/// <summary>An illustration in a story; its picture is kept apart, in the browser's IndexedDB (<c>rpg.pictures</c>): localStorage is too small.</summary>
/// <param name="After">The paragraph it goes after, counted from 1 (0: before the first).</param>
public sealed record StoryIllustration(string Id, int After, string Caption, string? Prompt);
