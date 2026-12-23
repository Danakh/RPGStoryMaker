using Rpg.Localization;

namespace Rpg.Game.Rules;

// Structured views of the rule system's state, for graphical interfaces (the web client).
// The text forms (IPlayerCharacter.Describe, IEncounter.Status) stay the reference for the GM prompt and the CLI.

/// <summary>A value with a maximum, shown as a bar: hit points, uses of a feature…</summary>
public sealed record Gauge(LocalizedText Label, int Value, int Maximum);

/// <summary>
/// A button on a line of the sheet (equip an item…). Out of encounters <see cref="Command"/> goes to
/// <see cref="IPlayerCharacter.Command(string, Core.Dice.IRandomSource)"/> (<see cref="GameEngine.CharacterCommand"/>); during one, the system offers only
/// encounter commands, sent as the player's input (<see cref="IEncounter.Act"/>), colored like the encounter's buttons.
/// </summary>
public sealed record SheetCommand(LocalizedText Label, string Command, LocalizedText? Hint = null, CommandColor Color = CommandColor.None);

/// <summary>One line of a sheet: a label, a value and an optional explanation (e.g. the modifiers of a skill).</summary>
public sealed record SheetEntry(LocalizedText Label, LocalizedText Value, LocalizedText? Hint = null)
{
    public IReadOnlyList<SheetCommand> Commands { get; init; } = [];
}

public sealed record SheetSection(LocalizedText Title, IReadOnlyList<SheetEntry> Entries);

/// <summary>The character sheet as the player sees it.</summary>
/// <param name="Subtitle">E.g. "Dwarf, level 1 Fighter".</param>
/// <param name="Gauges">Resources: hit points, hit dice, limited uses…</param>
/// <param name="Stats">Key figures shown as tiles: armor class, speed…</param>
public sealed record CharacterView(LocalizedText Subtitle, IReadOnlyList<Gauge> Gauges, IReadOnlyList<SheetEntry> Stats, IReadOnlyList<SheetSection> Sections)
{
    /// <summary>Fallback for systems without a structured sheet: the text description as a single section.</summary>
    public static CharacterView FromText(LocalizedText description) =>
        new(LocalizedText.Empty, [], [], [new SheetSection(new("Fiche", "Sheet"), [new SheetEntry(LocalizedText.Empty, description)])]);
}

/// <summary>A participant of an encounter, in turn order.</summary>
/// <param name="State">Distance, conditions… ("melee, Prone").</param>
/// <param name="IsActive">Whose turn it is.</param>
/// <param name="IsDown">Dead or out of the fight.</param>
/// <param name="Row">The place held in a fight in formation: with it, interfaces draw the two sides face to face instead of a list.</param>
public sealed record EncounterParticipant(LocalizedText Name, bool IsPlayer, int HitPoints, int MaxHitPoints, LocalizedText State, bool IsActive, bool IsDown,
    EncounterRow Row = EncounterRow.None);

/// <summary>Place of a participant in a formation; <see cref="Reserve"/>: waiting for a free place, out of play.</summary>
public enum EncounterRow { None, Front, Back, Reserve }

/// <summary>
/// Colors a rule system may give to encounter buttons. Their meaning belongs to the system (SRD: what the button
/// spends — action, movement, bonus action…; the hint says it too); interfaces only pick the shade.
/// </summary>
public enum CommandColor { None, Red, Orange, Yellow, Green, Blue, Purple }

/// <summary>A button of the encounter: <see cref="Command"/> is sent as the player's input (<see cref="IEncounter.Act"/>).</summary>
public sealed record EncounterCommand(LocalizedText Label, string Command, LocalizedText? Hint = null, CommandColor Color = CommandColor.None);

public sealed record EncounterCommandGroup(LocalizedText Title, IReadOnlyList<EncounterCommand> Commands);

/// <param name="Title">E.g. "Round 2 — your turn".</param>
/// <param name="Menus">The groups of commands are menus, opened one at a time (Attack, Magic, Items…).</param>
/// <param name="Resources">The player's resources for this turn: action, bonus action, movement…</param>
public sealed record EncounterView(LocalizedText Title, IReadOnlyList<EncounterParticipant> Participants, IReadOnlyList<SheetEntry> Resources, IReadOnlyList<EncounterCommandGroup> Commands,
    bool Menus = false)
{
    /// <summary>Fallback for systems without a structured view: the status text, no buttons.</summary>
    public static EncounterView FromText(LocalizedText status) => new(status, [], [], []);
}
