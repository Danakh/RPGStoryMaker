using Rpg.Game.Adventures;
using Rpg.Localization;

namespace Rpg.Game;

/// <summary>
/// A way the engine offers to move a stalled adventure scene on (<see cref="GameEngine.ProgressOptions"/>): start one of its
/// planned fights, take one of its exits, or conclude the adventure in its final scene.
/// </summary>
/// <param name="Id">What to send back to <see cref="GameEngine.ForceProgressAsync"/>.</param>
/// <param name="Hint">What it means for the story (an exit's condition, rewards left behind), shown on demand.</param>
public sealed record ProgressOption(string Id, LocalizedText Label, LocalizedText? Hint = null);

/// <summary>
/// What the player may take next in the town of an open-world campaign (<see cref="GameEngine.TownChoices"/>): a quest of the
/// guild's board, or the next floor of the dungeon (<paramref name="Floor"/>, its number).
/// </summary>
/// <param name="Asked">Someone asked the hero for it (an event, <see cref="Settings.SettingEventOutcome.Quest"/>): not a contract of the board.</param>
public sealed record TownChoice(Adventure Adventure, int? Floor, bool Asked = false);
