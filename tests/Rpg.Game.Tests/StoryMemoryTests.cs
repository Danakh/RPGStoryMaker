using System.Runtime.CompilerServices;
using System.Text.Json;
using Rpg.AI;
using Rpg.Game.GameMaster;
using Rpg.Game.Story;
using Rpg.Game.World;
using Rpg.Localization;

namespace Rpg.Game.Tests;

/// <summary>Hierarchical memory: old summaries folded, past scenes recalled, bounded lists in the GM prompt.</summary>
public class StoryMemoryTests
{
    private static readonly FakeRules Rules = new();

    private static GameSession NewSession() =>
        GameSession.Create("test", "Test", Rules, Rules.LoadCharacter(JsonSerializer.SerializeToElement(new FakeCharacter.State("Ana", 0))), Language.French, seed: 7);

    private static string Gm(string narration, params object[] actions) =>
        JsonSerializer.Serialize(new { narration, actions });

    private static object EndScene(string title) => new { type = "end_scene", title };

    private static object EndChapter(string title) => new { type = "end_chapter", title };

    [Fact]
    public async Task LongChapter_FoldsItsOldestScenesIntoADigest()
    {
        // Opening + 6 inputs, each ending a scene: 7 ended scenes > 6, the oldest 4 are folded.
        var answers = new List<string>();
        for (int i = 1; i <= 7; i++)
        {
            answers.Add(Gm($"Scène {i}.", EndScene($"Titre {i}")));
            answers.Add($"Résumé-{i}.");
        }
        answers.Add("Début condensé.");
        answers.Add(Gm("Suite."));
        var provider = new ScriptedProvider(answers);
        var engine = new GameEngine(NewSession(), Rules, provider);

        await engine.StartAsync();
        for (int i = 2; i <= 7; i++)
            await engine.PlayAsync($"Action {i}");

        var condense = provider.Requests[14];
        Assert.Equal(GmPrompts.CondenseSystem(Language.French), condense.Messages[0].Content);
        Assert.Contains("Résumé-4.", condense.Messages[1].Content);
        Assert.DoesNotContain("Résumé-5.", condense.Messages[1].Content);
        var chapter = engine.Session.Story.CurrentChapter;
        Assert.Equal("Début condensé.", chapter.Digest);
        Assert.Equal(4, chapter.DigestedScenes);
        var logged = Assert.Single(engine.Session.Log.OfType<StoryCondensed>());
        Assert.Equal((false, 1, 4), (logged.Chapters, logged.First, logged.Last));

        await engine.PlayAsync("Et ensuite ?");
        var prompt = provider.Requests[^1].Messages[0].Content;
        Assert.Contains("Début du chapitre en cours : Début condensé.", prompt);
        Assert.Contains("Résumé-5.", prompt);
        Assert.Contains("Résumé-7.", prompt);
        Assert.DoesNotContain("Résumé-1.", prompt);
        Assert.Equal(0, provider.RemainingResponses);

        // Coming back to the game: the recap tells the digest and the last scenes, then where the story stands.
        var recap = GameHistory.Recap(engine.Session).French;
        Assert.StartsWith("Début condensé.", recap);
        Assert.Contains("Scène 7 — Titre 7 : Résumé-7.", recap);
        Assert.DoesNotContain("Résumé-4.", recap);
        Assert.Contains("Moment : jour 1", recap);
        Assert.Equal("", GameHistory.Recap(NewSession()).French);
    }

    [Fact]
    public async Task ManyChapters_AreFoldedIntoTheChronicle_AndTheChapterSummaryUsesTheDigest()
    {
        // 5 ended chapters > 4: the oldest 3 go into the chronicle.
        var answers = new List<string>();
        for (int i = 1; i <= 5; i++)
        {
            answers.Add(Gm($"Fin {i}.", EndChapter($"Chapitre {i}")));
            answers.Add($"Scène-{i}.");
            answers.Add($"Chapitre-{i}.");
        }
        answers.Add("La chronique.");
        answers.Add(Gm("Suite."));
        var provider = new ScriptedProvider(answers);
        var engine = new GameEngine(NewSession(), Rules, provider);

        await engine.StartAsync();
        for (int i = 2; i <= 5; i++)
            await engine.PlayAsync($"Action {i}");
        await engine.PlayAsync("Et ensuite ?");

        var story = engine.Session.Story;
        Assert.Equal("La chronique.", story.Chronicle);
        Assert.Equal(3, story.ChronicledChapters);
        var prompt = provider.Requests[^1].Messages[0].Content;
        Assert.Contains("Chronique des chapitres 1 à 3 : La chronique.", prompt);
        Assert.Contains("Chapitre-4.", prompt);
        Assert.Contains("Chapitre-5.", prompt);
        Assert.DoesNotContain("Chapitre-1.", prompt);
        Assert.Equal(0, provider.RemainingResponses);
    }

    [Fact]
    public void ChapterSummary_StartsFromTheDigest()
    {
        var chapter = new Chapter { Number = 1, Digest = "Le début.", DigestedScenes = 2 };
        for (int i = 1; i <= 4; i++)
            chapter.Scenes.Add(new Scene { Number = i, Title = $"T{i}", Summary = $"S{i}." });

        var text = GmPrompts.ChapterToSummarize(Language.French, chapter);

        Assert.Contains("Le début.", text);
        Assert.DoesNotContain("S1.", text);
        Assert.Contains("S3.", text);
    }

    private static GameSession SessionWithPast()
    {
        var session = NewSession();
        var world = session.World;
        world.Locations.Add(new Location { Id = "moulin", Name = "Le moulin", Description = "Un vieux moulin." });
        world.Locations.Add(new Location { Id = "port", Name = "Le port", Description = "Des quais." });
        world.CurrentLocationId = "moulin";
        world.Npcs.Add(new Npc { Id = "bertrand", Name = "Bertrand", Description = "Meunier.", LocationId = "port" });
        world.Npcs.Add(new Npc { Id = "odile", Name = "Odile", Description = "Pêcheuse.", LocationId = "port" });

        var story = session.Story;
        var first = story.CurrentChapter;
        first.Scenes.Clear();
        first.Scenes.AddRange([
            new Scene { Number = 1, Title = "Arrivée", Summary = "Ana arriva au port et parla à Odile." },
            new Scene { Number = 2, Title = "La dette", Summary = "Bertrand promit à Ana de rembourser sa dette au moulin." },
            new Scene { Number = 3, Title = "La pêche", Summary = "Ana aida Odile à remonter ses filets." },
        ]);
        first.Title = "Le port";
        first.Summary = "Ana découvrit le port.";
        story.StartChapter();
        story.CurrentScene.Summary = "Ana partit au moulin.";
        story.CurrentScene.Title = "Départ";
        story.StartScene();
        return session;
    }

    [Fact]
    public void PastScenes_AboutTheCurrentSceneAreRecalled()
    {
        var session = SessionWithPast();
        session.Story.CurrentScene.Transcript.Add(new(TranscriptRole.Player, "Je cherche Bertrand."));

        var prompt = GmPrompts.DescribeStory(session, Language.French,
            StoryMemory.ContextSubjects(session.World, [.. session.Story.CurrentScene.Transcript.Select(e => e.Content)]));

        Assert.Contains("Souvenirs", prompt);
        // Named and about the current place (the mill): first.
        Assert.Contains("- Scène 2 « La dette » (chapitre 1) : Bertrand promit", prompt);
        Assert.DoesNotContain("filets", prompt);
        // The current chapter's scene is shown with its own summary, not recalled.
        Assert.Contains("Scène 4 « Départ » : Ana partit au moulin.", prompt);
    }

    [Fact]
    public void NothingIsRecalled_WithoutASubjectInCommon()
    {
        var session = SessionWithPast();
        session.World.CurrentLocationId = null;
        session.Story.CurrentScene.Transcript.Add(new(TranscriptRole.Player, "J'attends."));

        var prompt = GmPrompts.DescribeStory(session, Language.French,
            StoryMemory.ContextSubjects(session.World, [.. session.Story.CurrentScene.Transcript.Select(e => e.Content)]));

        Assert.DoesNotContain("Souvenirs", prompt);
    }

    [Fact]
    public void RecallKeepsTheBestMatches_InStoryOrder()
    {
        var session = SessionWithPast();
        var chapter = session.Story.Chapters[0];
        for (int i = 0; i < 4; i++)
            chapter.Scenes.Add(new Scene { Number = 10 + i, Title = $"Retour {i}", Summary = "Odile pêcha." });

        var recalled = StoryMemory.Recall(session.Story, session.World, new HashSet<string> { Fact.NpcSubject("odile"), Fact.LocationSubject("port") });

        Assert.Equal(StoryMemory.MaxRecalled, recalled.Count);
        // Scene 1 names both subjects; then the latest ones naming one.
        Assert.Equal([1, 12, 13], recalled.Select(r => r.Scene.Number));
    }

    [Fact]
    public void GmWorldView_IsBounded_ThePlayersIsNot()
    {
        var world = new WorldState();
        for (int i = 1; i <= 20; i++)
            world.Facts.Add(new Fact($"Fait ancien {i:00}.", [], Chapter: 1));
        world.Facts.Add(new Fact("Fait du chapitre.", [], Chapter: 3));
        world.Facts.Add(new Fact("Canon.", [], Chapter: 0));
        world.Quests.Add(new Quest { Id = "a", Title = "Quête finie", Status = QuestStatus.Completed, Notes = ["note de la quête finie"] });
        world.Quests.Add(new Quest { Id = "b", Title = "Quête en cours", Notes = ["note en cours"] });
        var npc = new Npc { Id = "bob", Name = "Bob", Description = "Tavernier." };
        for (int i = 1; i <= 10; i++)
            npc.Knows.Add($"savoir {i:00}");
        world.Npcs.Add(npc);

        var gm = GmPrompts.DescribeWorld(world, Language.French, chapter: 3, context: []);

        Assert.DoesNotContain("Fait ancien 08.", gm);
        Assert.Contains("Fait ancien 09.", gm);
        Assert.Contains("Fait ancien 20.", gm);
        Assert.Contains("Fait du chapitre.", gm);
        Assert.Contains("Canon.", gm);
        Assert.Contains("Et 8 faits généraux plus anciens", gm);
        Assert.Contains("Quêtes closes : Quête finie (accomplie)", gm);
        Assert.DoesNotContain("note de la quête finie", gm);
        Assert.Contains("note en cours", gm);
        Assert.DoesNotContain("savoir 04", gm);
        Assert.Contains("savoir 05", gm);

        var player = GmPrompts.DescribeWorld(world, Language.French, chapter: 3);
        Assert.Contains("Fait ancien 01.", player);
        Assert.Contains("note de la quête finie", player);
        Assert.Contains("savoir 01", player);
    }

    [Fact]
    public async Task FiveAdventureCampaign_KeepsTheStoryPartOfThePromptBounded()
    {
        // 8 chapters (one per adventure: a campaign of 5 and some more) of 8 scenes; every scene goes somewhere new,
        // records a fact and meets an NPC.
        var model = new LongGameModel();
        var engine = new GameEngine(NewSession(), Rules, model);
        await engine.StartAsync();
        var sizes = new List<int>();
        var storySizes = new List<int>();
        for (int chapter = 1; chapter <= 8; chapter++)
        {
            for (int scene = 1; scene <= 8; scene++)
            {
                model.Next = (chapter, scene);
                await engine.PlayAsync($"Je continue ({chapter}.{scene}).");
                sizes.Add(model.LastPromptLength);
                storySizes.Add(model.LastStoryLength);
            }
        }

        var story = engine.Session.Story;
        Assert.True(story.ChronicledChapters >= 3, $"chronicled: {story.ChronicledChapters}");
        Assert.True(StoryMemory.ShownChapters(story).Count() <= StoryMemory.MaxChapterSummaries);
        Assert.All(story.Chapters, c => Assert.True(StoryMemory.ShownScenes(c).Count() <= StoryMemory.MaxSceneSummaries));
        // The story told to the GM stops growing once old chapters are chronicled (one chronicle of constant size here);
        // the whole prompt only grows by the names of the places and NPCs met (one name each, capped).
        var chronicle = story.Chronicle!.Length + 50;
        var early = storySizes.Take(40).Max();
        var late = storySizes.Skip(40).Max();
        Assert.True(late <= early + chronicle, $"story: chapters 1-5 up to {early} chars, 6-8 up to {late}");
        Assert.True(sizes.Skip(40).Max() < sizes.Take(40).Max() * 1.3, $"prompts: {string.Join(", ", sizes)}");
    }

    /// <summary>Answers by request kind: GM turns (each ends a scene, the 8th the chapter), summaries, condensations.</summary>
    private sealed class LongGameModel : ILlmProvider
    {
        public (int Chapter, int Scene) Next { get; set; } = (0, 0);
        public int LastPromptLength { get; private set; }
        public int LastStoryLength { get; private set; }

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            var system = request.Messages[0].Content;
            string content;
            if (system == GmPrompts.CondenseSystem(Language.French))
                content = string.Concat(Enumerable.Repeat("Condensé de l'histoire, avec ses noms et ses promesses. ", 8));
            else if (request.JsonSchema is null)
                content = string.Concat(Enumerable.Repeat("Résumé d'une scène où Ana parla à quelqu'un. ", 4));
            else
            {
                LastPromptLength = system.Length;
                var story = system.IndexOf("## L'histoire jusqu'ici", StringComparison.Ordinal);
                LastStoryLength = story < 0 ? 0 : system.Length - story;
                var (chapter, scene) = Next;
                var name = $"Pnj{chapter}x{scene}";
                content = chapter == 0
                    ? Gm("Début.")
                    : Gm($"Vous rencontrez {name}.",
                        new { type = "change_location", location = $"Lieu {chapter}.{scene}", description = "Un endroit du chemin." },
                        new { type = "create_npc", name, description = "Un habitant du coin.", attitude = "amical" },
                        new { type = "record_fact", fact = $"{name} a vu quelque chose au chapitre {chapter}.", about = "" },
                        scene == 8 ? EndChapter($"Aventure {chapter}") : EndScene($"Scène {chapter}.{scene}"));
            }
            return Task.FromResult(new LlmResponse(content, "stop", null));
        }

        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return (await CompleteAsync(request, cancellationToken)).Content;
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>(["long-game"]);
    }
}
