using Rpg.Game.GameMaster;
using Rpg.Game.World;
using Rpg.Localization;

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

/// <summary>
/// The memory the player can correct (option <see cref="GameOptions.MemoryEditing"/>): what the GM knows of the game — facts,
/// notes on NPCs and quests, summaries of scenes and chapters, the chronicle — and corrections (a text rewritten, a fact or a
/// note forgotten), each logged as <see cref="MemoryCorrected"/> and given to the GM as the truth (<see cref="SessionZero"/>).
/// No GM call.
/// </summary>
public sealed partial class GameEngine
{
    /// <summary>The latest corrections the GM is reminded of.</summary>
    public const int MaxCorrectionsShown = 12;

    /// <summary>What the GM remembers, in a stable order: facts, notes, then the story from the chronicle to the latest scene.</summary>
    /// <exception cref="LocalizedException">The option is off.</exception>
    public IReadOnlyList<MemoryEntry> Memory()
    {
        ThrowUnlessMemoryEditing();
        var l = Language;
        var world = Session.World;
        var entries = new List<MemoryEntry>();
        for (int i = 0; i < world.Facts.Count; i++)
            entries.Add(new($"fact:{i}", MemoryKind.Fact, l.Pick("Fait", "Fact"), world.Facts[i].Text));
        foreach (var npc in world.Npcs)
            for (int i = 0; i < npc.Notes.Count; i++)
                entries.Add(new($"npc-note:{npc.Id}:{i}", MemoryKind.NpcNote, npc.Name, npc.Notes[i]));
        foreach (var quest in world.Quests)
            for (int i = 0; i < quest.Notes.Count; i++)
                entries.Add(new($"quest-note:{quest.Id}:{i}", MemoryKind.QuestNote, quest.Title, quest.Notes[i]));
        var story = Session.Story;
        if (story.Chronicle is { } chronicle)
            entries.Add(new("chronicle", MemoryKind.Chronicle, l.Pick($"Chronique (chapitres 1 à {story.ChronicledChapters})", $"Chronicle (chapters 1 to {story.ChronicledChapters})"), chronicle));
        foreach (var chapter in story.Chapters)
        {
            if (chapter.Summary is { } summary)
                entries.Add(new($"chapter:{chapter.Number}", MemoryKind.Chapter, l.Pick($"Chapitre {chapter.Number}", $"Chapter {chapter.Number}") + Titled(chapter.Title), summary));
            if (chapter.Digest is { } digest)
                entries.Add(new($"digest:{chapter.Number}", MemoryKind.Digest, l.Pick($"Début du chapitre {chapter.Number}", $"Start of chapter {chapter.Number}"), digest));
            foreach (var scene in chapter.Scenes.Where(s => s.Summary is not null))
                entries.Add(new($"scene:{chapter.Number}:{scene.Number}", MemoryKind.Scene,
                    l.Pick($"Scène {scene.Number} du chapitre {chapter.Number}", $"Scene {scene.Number} of chapter {chapter.Number}") + Titled(scene.Title), scene.Summary!));
        }
        return entries;

        static string Titled(string? title) => title is { Length: > 0 } ? $" « {title} »" : "";
    }

    /// <summary>
    /// Corrects what the GM remembers: <paramref name="text"/> replaces the entry <paramref name="id"/> (<see cref="Memory"/>);
    /// empty, a fact or a note is forgotten (a summary must keep a text). Logged and shown; the GM takes it as the truth.
    /// </summary>
    /// <exception cref="LocalizedException">Option off, unknown entry, empty summary, or text too long.</exception>
    public LocalizedText CorrectMemory(string id, string? text)
    {
        ThrowUnlessMemoryEditing();
        var entry = Memory().FirstOrDefault(e => e.Id == id)
            ?? throw new LocalizedException($"Souvenir inconnu : {id}.", $"Unknown memory: {id}.");
        text = (text ?? "").Trim();
        if (text.Length > MaxCorrectionLength)
            throw new LocalizedException($"{MaxCorrectionLength} caractères au plus.", $"{MaxCorrectionLength} characters at most.");
        if (text.Length == 0 && !entry.Removable)
            throw new LocalizedException("Un résumé se réécrit, il ne s'efface pas.", "A summary is rewritten, not erased.");
        if (text == entry.Text)
            return LocalizedText.Empty;

        var parts = id.Split(':');
        var world = Session.World;
        var story = Session.Story;
        switch (entry.Kind)
        {
            case MemoryKind.Fact:
                int index = int.Parse(parts[1]);
                if (text.Length == 0)
                    world.Facts.RemoveAt(index);
                else
                    world.Facts[index] = world.Facts[index] with { Text = text };
                break;
            case MemoryKind.NpcNote:
                Replace(world.Npcs.First(n => n.Id == parts[1]).Notes, int.Parse(parts[2]), text);
                break;
            case MemoryKind.QuestNote:
                Replace(world.Quests.First(q => q.Id == parts[1]).Notes, int.Parse(parts[2]), text);
                break;
            case MemoryKind.Chronicle:
                story.Chronicle = text;
                break;
            case MemoryKind.Chapter:
                story.Chapters.First(c => c.Number == int.Parse(parts[1])).Summary = text;
                break;
            case MemoryKind.Digest:
                story.Chapters.First(c => c.Number == int.Parse(parts[1])).Digest = text;
                break;
            case MemoryKind.Scene:
                story.Chapters.First(c => c.Number == int.Parse(parts[1])).Scenes.First(s => s.Number == int.Parse(parts[2])).Summary = text;
                break;
        }
        var note = LocalizedText.Create(l => text.Length == 0
            ? l.Pick($"Mémoire du MJ corrigée — oublié ({entry.Label}) : {entry.Text}", $"GM's memory corrected — forgotten ({entry.Label}): {entry.Text}")
            : l.Pick($"Mémoire du MJ corrigée ({entry.Label}) : {text}", $"GM's memory corrected ({entry.Label}): {text}"));
        Log(new MemoryCorrected(id, entry.Label, entry.Text, text.Length == 0 ? null : text, note));
        return note;

        static void Replace(List<string> notes, int index, string text)
        {
            if (text.Length == 0)
                notes.RemoveAt(index);
            else
                notes[index] = text;
        }
    }

    /// <summary>Longest corrected text.</summary>
    public const int MaxCorrectionLength = 4000;

    private void ThrowUnlessMemoryEditing()
    {
        if (!Session.Options.MemoryEditing)
            throw new LocalizedException("La mémoire corrigeable n'est pas activée dans les options de la partie.", "Correctable memory is not on in the game's options.");
    }
}
