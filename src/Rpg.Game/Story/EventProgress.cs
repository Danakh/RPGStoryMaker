namespace Rpg.Game.Story;

/// <summary>Where a written event (<see cref="Settings.SettingEvent"/>) stands in a game.</summary>
public sealed class EventProgress
{
    /// <summary>Id of the event.</summary>
    public required string Event { get; init; }
    /// <summary>Id of the step being played, or the next one to begin.</summary>
    public required string Step { get; set; }
    /// <summary>The step has begun and waits for its outcome.</summary>
    public bool Open { get; set; }
    public bool Ended { get; set; }
    /// <summary>Label (English) of the outcome the player's input chose, until it is applied.</summary>
    public string? Chosen { get; set; }
    /// <summary>What the player tried for <see cref="Chosen"/> failed on a roll: it waits for a success, or for the GM to name the outcome.</summary>
    public bool Failed { get; set; }
    /// <summary>Id of the adventure the event offered: the next step waits for its end.</summary>
    public string? Quest { get; set; }
    /// <summary>Id (setting) of the NPC who goes along during the <see cref="Quest"/>.</summary>
    public string? Escort { get; set; }
    /// <summary>The <see cref="Quest"/> was forced on the hero (<see cref="Settings.ImposedQuest"/>): refusing it has a price.</summary>
    public bool Imposed { get; set; }
    /// <summary>The imposed <see cref="Quest"/> starts as soon as the player is free to act.</summary>
    public bool AtOnce { get; set; }
    /// <summary>Game time past which the imposed <see cref="Quest"/> is failed; null: none.</summary>
    public long? Due { get; set; }
    /// <summary>Nothing comes after the <see cref="Quest"/>: the event ends with it.</summary>
    public bool Last { get; set; }
    /// <summary>How many times the step was left without an outcome.</summary>
    public int Lapses { get; set; }
    /// <summary>Game time when it began (0 in older saves): an event that repeats counts its days from there.</summary>
    public long BegunAt { get; init; }
}

/// <summary>The written events of a game (option <see cref="GameOptions.StoryEvents"/>).</summary>
public sealed class EventState
{
    /// <summary>The events that began, in order; the last one is the one going on unless it ended.</summary>
    public List<EventProgress> Begun { get; init; } = [];
    /// <summary>How many times an event was drawn for, whatever came: the seed of the next draw.</summary>
    public int Draws { get; set; }
    /// <summary>Draws in a row that brought nothing: each one makes the next likelier.</summary>
    public int Misses { get; set; }
    /// <summary>Game time when the latest imposed quest was over: the respite counts from there.</summary>
    public long? ImposedOverAt { get; set; }
}
