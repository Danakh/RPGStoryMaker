using Rpg.Localization;

namespace Rpg.Game.Rules;

// Structured views of the rule system's state, for graphical interfaces (the web client).
// The text forms (IPlayerCharacter.Describe, IEncounter.Status) stay the reference for the GM prompt and the CLI.

/// <summary>A value with a maximum, shown as a bar: hit points, uses of a feature…</summary>
/// <param name="Hint">What it is for and how its maximum is worked out; null: nothing to say.</param>
public sealed record Gauge(LocalizedText Label, int Value, int Maximum, LocalizedText? Hint = null);

/// <summary>
/// A button on a line of the sheet (equip an item…). Out of encounters <see cref="Command"/> goes to
/// <see cref="IPlayerCharacter.Command(string, Core.Dice.IRandomSource)"/> (<see cref="GameEngine.CharacterCommand"/>); during one, the system offers only
/// encounter commands, sent as the player's input (<see cref="IEncounter.Act"/>), colored like the encounter's buttons.
/// </summary>
public sealed record SheetCommand(LocalizedText Label, string Command, LocalizedText? Hint = null, CommandColor Color = CommandColor.None)
{
    /// <summary>The command names the member it is about: it is also offered on a companion's sheet, whose other commands would act on the hero.</summary>
    public bool NamesMember { get; init; }
}

/// <summary>One line of a sheet: a label, a value and an optional explanation (e.g. the modifiers of a skill).</summary>
public sealed record SheetEntry(LocalizedText Label, LocalizedText Value, LocalizedText? Hint = null)
{
    public IReadOnlyList<SheetCommand> Commands { get; init; } = [];
}

/// <param name="HintTips">The hints only show when a line is pointed at, however long; otherwise long ones are written under the lines.</param>
public sealed record SheetSection(LocalizedText Title, IReadOnlyList<SheetEntry> Entries, bool HintTips = false);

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
    EncounterRow Row = EncounterRow.None)
{
    /// <summary>What <see cref="EncounterCommand.Target"/> calls them; null: no command names them.</summary>
    public string? Id { get; init; }
    /// <summary>Place among those who still act this round, 0 for whoever acts now; null: not told, or they have already acted.</summary>
    public int? Turn { get; init; }
    /// <summary>What they spend besides their hit points (MP); null: nothing, or not told.</summary>
    public Gauge? Power { get; init; }
    /// <summary>Address of the picture of their kind (<see cref="IGameRules.Pictures"/>), shown when they have no portrait of their own; null: none.</summary>
    public string? Picture { get; init; }
}

/// <summary>Place of a participant in a formation; <see cref="Reserve"/>: waiting for a free place, out of play.</summary>
public enum EncounterRow { None, Front, Back, Reserve }

/// <summary>
/// Colors a rule system may give to encounter buttons. Their meaning belongs to the system (SRD: what the button
/// spends — action, movement, bonus action…; the hint says it too); interfaces only pick the shade.
/// </summary>
public enum CommandColor { None, Red, Orange, Yellow, Green, Blue, Purple }

/// <summary>A button of the encounter: <see cref="Command"/> is sent as the player's input (<see cref="IEncounter.Act"/>).</summary>
/// <param name="Cells">On a map, the squares it can be aimed at: interfaces have the player choose one and send the command followed by it.</param>
public sealed record EncounterCommand(LocalizedText Label, string Command, LocalizedText? Hint = null, CommandColor Color = CommandColor.None, IReadOnlyList<string>? Cells = null)
{
    /// <summary>On a map, the area it lays: interfaces have the player aim it at a square, showing what it covers, and send the command followed by the square.</summary>
    public EncounterArea? Area { get; init; }
    /// <summary>
    /// The participant it is aimed at (<see cref="EncounterParticipant.Id"/>), <see cref="Action"/> being what is done to them, without
    /// their name: interfaces may have the player choose the action, then the target. Null: aimed at nobody.
    /// </summary>
    public string? Target { get; init; }
    public LocalizedText? Action { get; init; }
}

/// <summary>An area to aim on the map, in squares; which squares it can be aimed at and covers is <c>Rpg.Tactics</c>' to say (<c>GridAims</c>, <c>GridAreas</c>).</summary>
/// <param name="Shape">"sphere", "cone", "cube", "line" or "wall".</param>
/// <param name="Size">Radius, length or side.</param>
/// <param name="Width">Of a line or a wall.</param>
/// <param name="FromSelf">A cube set against whoever makes it.</param>
/// <param name="Range">How far it can be aimed.</param>
/// <param name="Cell">The top left square of the space it comes from, <paramref name="Side"/> squares wide.</param>
/// <param name="Untouched">Ids of the tokens it never harms, wherever they stand.</param>
/// <param name="Spared">How many friends caught in it come to no harm.</param>
public sealed record EncounterArea(string Shape, int Size, int Width, bool FromSelf, int Range, string Cell, int Side, IReadOnlyList<string> Untouched, int Spared);

/// <param name="Token">On a map, the token these commands are about (<see cref="EncounterToken.Id"/>): shown when it is chosen.</param>
public sealed record EncounterCommandGroup(LocalizedText Title, IReadOnlyList<EncounterCommand> Commands, string? Token = null)
{
    /// <summary>What to know before choosing (what is worn now); a group with one is shown even without commands.</summary>
    public LocalizedText? Note { get; init; }
}

/// <summary>A fight on a map. A square is written "e5": the column's letters, then the row from the top.</summary>
/// <param name="Rows">The ground, a character per square: <c>.</c> open, <c>,</c> difficult, <c>~</c> water, <c>o</c> obstacle, <c>#</c> wall, <c>+</c> closed door, <c>/</c> open door, <c>=</c> locked door, <c>v</c> pit.</param>
/// <param name="Moves">Where the one playing can walk now.</param>
/// <param name="Lights">The squares of the map's own lights.</param>
/// <param name="Areas">The squares under a lasting effect.</param>
public sealed record EncounterMap(IReadOnlyList<string> Rows, IReadOnlyList<EncounterToken> Tokens, IReadOnlyList<EncounterMove> Moves, IReadOnlyList<string> Lights, IReadOnlyList<string> Areas)
{
    /// <summary>What the place is known by (the altar), with the squares it fills.</summary>
    public IReadOnlyList<EncounterFeature> Features { get; init; } = [];
}

public sealed record EncounterFeature(LocalizedText Name, IReadOnlyList<string> Cells);

/// <summary>Someone on the map; an enemy nobody in the party sees has no token.</summary>
/// <param name="Cell">The top left square of its space.</param>
/// <param name="Side">The side of its space, in squares.</param>
/// <param name="Mark">What is written on it: an enemy's number, a name's first letter.</param>
public sealed record EncounterToken(string Id, LocalizedText Name, string Mark, string Cell, int Side, bool IsPlayer, bool IsActive, bool IsDown, int HitPoints, int MaxHitPoints)
{
    /// <summary>How high above the ground it flies, as told; null on the ground.</summary>
    public LocalizedText? Height { get; init; }
    /// <inheritdoc cref="EncounterParticipant.Picture"/>
    public string? Picture { get; init; }
}

/// <param name="Path">The squares walked, the last one being <paramref name="Cell"/>.</param>
/// <param name="Warnings">What the way brings about (an attack on leaving someone's reach).</param>
public sealed record EncounterMove(string Cell, LocalizedText Cost, IReadOnlyList<string> Path, IReadOnlyList<LocalizedText> Warnings, string Command);

/// <param name="Title">E.g. "Round 2 — your turn".</param>
/// <param name="Menus">The groups of commands are menus, opened one at a time (Attack, Magic, Items…).</param>
/// <param name="Map">The ground, when the fight is played on a map; null otherwise.</param>
/// <param name="Resources">The player's resources for this turn: action, bonus action, movement…</param>
public sealed record EncounterView(LocalizedText Title, IReadOnlyList<EncounterParticipant> Participants, IReadOnlyList<SheetEntry> Resources, IReadOnlyList<EncounterCommandGroup> Commands,
    bool Menus = false, EncounterMap? Map = null)
{
    /// <summary>Fallback for systems without a structured view: the status text, no buttons.</summary>
    public static EncounterView FromText(LocalizedText status) => new(status, [], [], []);
}
