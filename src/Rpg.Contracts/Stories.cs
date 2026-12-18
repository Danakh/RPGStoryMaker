namespace Rpg.Contracts;

/// <summary>A person of a told story.</summary>
/// <param name="Kind">hero, companion, follower, npc or other (made up for the story).</param>
/// <param name="Mood">State of mind when the story starts.</param>
public sealed record StoryPersonDto(string Name, string Kind, string Description, string? Mood = null);

/// <summary>What a game offers to the story maker (<c>GET games/{id}/story-cast</c>), in the game's language.</summary>
/// <param name="Party">The hero first, then the living companions and the followers.</param>
/// <param name="Npcs">The living NPCs the character knows of.</param>
/// <param name="Context">The world, the place and the story so far.</param>
public sealed record StoryCastDto(string Language, IReadOnlyList<StoryPersonDto> Party, IReadOnlyList<StoryPersonDto> Npcs, string Context);

/// <summary>A story to write (<c>POST /api/stories</c>).</summary>
/// <param name="Language">fr or en; null: the interface's.</param>
/// <param name="Frame">How to tell it: tone, point of view, style.</param>
/// <param name="Scene">What happens.</param>
/// <param name="Words">About how many words; null: 2000.</param>
public sealed record StoryRequest(string? Language, IReadOnlyList<StoryPersonDto> People, string? Frame, string Scene, int? Words, string? Context);

/// <param name="Seconds">How long the model took.</param>
public sealed record StoryDto(string? Title, string Text, int Words, double Seconds);

/// <summary>
/// One line of a story written as it comes (<c>POST /api/stories/stream</c>, one JSON object per line): text to add, the text
/// so far to show instead (<paramref name="Replace"/>), the finished story, or an error that stopped it.
/// </summary>
public sealed record StoryEventDto(string? Text = null, bool Replace = false, StoryDto? Story = null, string? Error = null);
