using System.Text.Json;
using Rpg.AI;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>The memory the player can correct (option memory-editing).</summary>
public class MemoryEditingTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession(bool on = true)
    {
        var session = GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7,
            options: on ? GameOptions.With([GameOptions.MemoryEditingId]) : new GameOptions());
        session.World.Facts.Add(new Fact("Le pont est effondré."));
        session.World.Facts.Add(new Fact("Odile est la sœur du maire."));
        session.World.Npcs.Add(new Npc { Id = "odile", Name = "Odile", Description = "Une meunière.", Notes = ["Elle doit 5 po à Ana."], Met = true });
        var chapter = new Chapter { Number = 1, Title = "Le port" };
        chapter.Scenes.Add(new Scene { Number = 1, Title = "Arrivée", Summary = "Ana arriva au port et tua le passeur." });
        session.Story.Chapters.Insert(0, chapter);
        return session;
    }

    private static string Gm(string narration) => JsonSerializer.Serialize(new { narration, actions = Array.Empty<object>() });

    [Fact]
    public void TheMemory_ListsFactsNotesAndSummaries()
    {
        var engine = new GameEngine(NewSession(), Rules, new ScriptedProvider([]));

        var memory = engine.Memory();

        Assert.Contains(memory, e => e.Id == "fact:1" && e.Text == "Odile est la sœur du maire." && e.Removable);
        Assert.Contains(memory, e => e.Id == "npc-note:odile:0" && e.Label == "Odile" && e.Removable);
        var scene = Assert.Single(memory, e => e.Kind == MemoryKind.Scene);
        Assert.Equal("scene:1:1", scene.Id);
        Assert.False(scene.Removable);
    }

    [Fact]
    public void WithoutTheOption_TheMemoryIsClosed()
    {
        var engine = new GameEngine(NewSession(on: false), Rules, new ScriptedProvider([]));

        Assert.Throws<LocalizedException>(() => engine.Memory());
        Assert.Throws<LocalizedException>(() => engine.CorrectMemory("fact:0", "Le pont tient."));
    }

    [Fact]
    public async Task ACorrection_ChangesTheMemory_IsShown_AndTheGmTakesItAsTrue()
    {
        var provider = new ScriptedProvider([Gm("Le port."), Gm("Odile sourit.")]);
        var engine = new GameEngine(NewSession(), Rules, provider);
        await engine.StartAsync();

        var note = engine.CorrectMemory("scene:1:1", "Ana arriva au port et paya le passeur.");
        engine.CorrectMemory("fact:1", null);
        engine.CorrectMemory("npc-note:odile:0", "Elle doit 2 po à Ana.");
        await engine.PlayAsync("Je salue Odile.");

        Assert.Equal("Mémoire du MJ corrigée (Scène 1 du chapitre 1 « Arrivée ») : Ana arriva au port et paya le passeur.", note.French);
        Assert.Equal("Ana arriva au port et paya le passeur.", engine.Session.Story.Chapters[0].Scenes[0].Summary);
        Assert.Equal(["Le pont est effondré."], engine.Session.World.Facts.Select(f => f.Text));
        Assert.Equal(["Elle doit 2 po à Ana."], engine.Session.World.Npcs.Single(n => n.Id == "odile").Notes);
        Assert.Equal(3, engine.Session.Log.OfType<MemoryCorrected>().Count());
        var prompt = provider.Requests[^1].Messages[0].Content;
        Assert.Contains("Corrections du joueur sur ta mémoire", prompt);
        Assert.Contains("oublié (Fait) : « Odile est la sœur du maire. » n'est pas vrai", prompt);
        Assert.Contains(GameHistory.Replay(engine.Session), o => o.Text.French.StartsWith("Mémoire du MJ corrigée — oublié (Fait)"));
    }

    [Fact]
    public void ASummary_IsRewritten_NotErased_AndUnknownEntriesAreRefused()
    {
        var engine = new GameEngine(NewSession(), Rules, new ScriptedProvider([]));

        Assert.Throws<LocalizedException>(() => engine.CorrectMemory("scene:1:1", ""));
        Assert.Throws<LocalizedException>(() => engine.CorrectMemory("fact:9", "X"));
        Assert.Equal(LocalizedText.Empty, engine.CorrectMemory("fact:0", "Le pont est effondré."));
        Assert.Empty(engine.Session.Log.OfType<MemoryCorrected>());
    }
}
