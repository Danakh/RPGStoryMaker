namespace Rpg.Game;

/// <summary>The kinds of what the GM remembers (<see cref="GameEngine.Memory"/>).</summary>
public enum MemoryKind
{
    Fact,
    NpcNote,
    QuestNote,
    Scene,
    Chapter,
    Digest,
    Chronicle,
}

/// <summary>
/// One thing the GM remembers of the game: <see cref="Id"/> addresses it for a correction ("fact:3", "npc-note:veyra:0",
/// "quest-note:lost-ring:1", "scene:2:4", "chapter:1", "digest:2", "chronicle"), <see cref="Label"/> says what it is about.
/// <see cref="Removable"/>: a fact or a note may be forgotten; a summary is only rewritten.
/// </summary>
public sealed record MemoryEntry(string Id, MemoryKind Kind, string Label, string Text)
{
    public bool Removable => Kind is MemoryKind.Fact or MemoryKind.NpcNote or MemoryKind.QuestNote;
}
