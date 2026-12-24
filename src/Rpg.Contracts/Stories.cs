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
/// so far to show instead (<paramref name="Replace"/>), the finished story, or an error that stopped it. For its illustrations
/// (<c>POST /api/stories/illustrations/stream</c>): first the <paramref name="Plan"/>, then a <paramref name="Picture"/> for each
/// of its entries, in the same order.
/// </summary>
public sealed record StoryEventDto(string? Text = null, bool Replace = false, StoryDto? Story = null, string? Error = null,
    IReadOnlyList<StoryIllustrationDto>? Plan = null, StoryPictureDto? Picture = null);

/// <summary>Illustrates a written story (<c>POST /api/stories/illustrations/stream</c>).</summary>
/// <param name="Language">The story's: fr or en; null: the interface's.</param>
/// <param name="Count">How many pictures (1 to 6).</param>
/// <param name="People">The people of the story, as given to the writer.</param>
/// <param name="Context">What the writer was given of the world.</param>
/// <param name="SystemId">With <paramref name="GameId"/>, the game the people come from: they are drawn as in their portraits; null: none.</param>
public sealed record StoryIllustrationRequest(string? Language, string? Title, string Text, int Count, IReadOnlyList<StoryPersonDto> People, string? Context,
    string? SystemId = null, string? GameId = null);

/// <summary>A picture to come in a story.</summary>
/// <param name="After">The paragraph (a line of the text that is not blank) it goes after, counted from 1.</param>
/// <param name="Caption">In the story's language.</param>
/// <param name="Prompt">What the image model is asked.</param>
public sealed record StoryIllustrationDto(int After, string Caption, string Prompt);

/// <param name="Data">The picture in base64.</param>
public sealed record StoryPictureDto(string MediaType, string Data);
