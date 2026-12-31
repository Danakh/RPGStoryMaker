using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Game.Storage;
using Rpg.Hosting;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// Soroto in the browser, outside the browser: its back end (<see cref="DemoBackend"/>: the API answered in process, documents
/// in memory) through the same HTTP calls as the web interface, without any model (the page's models: <see cref="PageModelsTests"/>).
/// Nothing here touches a file, a process or the network.
/// </summary>
public class DemoTests
{
    private const string System = "srd-5.2.1";

    private static (DemoBackend Backend, HttpClient Client) Demo(string language)
    {
        var systems = new RuleSystemRegistry().Register(Srd521System.Instance);
        var backend = new DemoBackend([Srd521GameRules.Instance], systems);
        var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://demo.example/soroto/") };
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        return (backend, client);
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    [Fact]
    public async Task TheDemo_AnswersTheInterfacesCalls()
    {
        var (backend, client) = Demo("fr");
        Assert.True((await client.GetFromJsonAsync<SessionDto>("api/auth/session"))!.SignedIn);
        Assert.False((await client.GetFromJsonAsync<ModelsDto>("api/models"))!.Available);
        Assert.Contains(await client.GetFromJsonAsync<List<RuleSystemDto>>("api/systems") ?? [], s => s.Id == System);
        Assert.Contains(await client.GetFromJsonAsync<List<AdventureSummaryDto>>($"api/systems/{System}/adventures") ?? [], a => a.Id == "willowford-shrine");
        Assert.NotEmpty(await client.GetFromJsonAsync<List<GlossaryCategoryDto>>($"api/systems/{System}/glossary") ?? []);

        // Character creation is the server's.
        var step = await Read<CreationStepDto>(await client.PostAsJsonAsync($"api/systems/{System}/characters/creation", new CreationRequest([])));
        Assert.NotNull(step.Question);

        // No model writes content, no administration, unknown routes are 404 with a message.
        var generate = await client.PostAsJsonAsync($"api/systems/{System}/content/generate", new AuthoringPromptRequest("world", "fr", "Un archipel"));
        Assert.Equal(HttpStatusCode.BadGateway, generate.StatusCode);
        Assert.Contains("chatbot", (await generate.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("api/admin/settings")).StatusCode);

        // A game deleted is gone from the documents.
        var created = await Read<GameStateDto>(await client.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest("pregen-pip", AdventureId: "willowford-shrine")));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"api/systems/{System}/games/{created.Id}")).StatusCode);
        Assert.Empty(backend.Store(System).List(Collections.Games));
    }

    /// <summary>The campaign assistant without a model: a draft kept from one call to the next, a step refused with its reasons, the campaign saved.</summary>
    [Fact]
    public async Task AnOpenCampaign_IsWrittenStepByStep()
    {
        var (backend, client) = Demo("en");
        var url = $"api/systems/{System}/campaign-drafts";
        var draft = await Read<CampaignDraftDto>(await client.PostAsJsonAsync(url, new NewCampaignDraftRequest("sunreach-lands")));
        Assert.Equal(("concept", 7), (draft.Next, draft.Steps.Count));
        var refused = await Read<DraftStepResultDto>(await client.PostAsJsonAsync($"{url}/{draft.Id}/steps", new DraftStepRequest("concept", Json: "{ }")));
        Assert.False(refused.Accepted);
        Assert.NotEmpty(refused.Errors);
        Assert.Equal(HttpStatusCode.BadGateway, (await client.PostAsJsonAsync($"{url}/{draft.Id}/ideas", new DraftStepRequest("concept"))).StatusCode);

        foreach (var (step, json) in new[] { ("concept", CampaignAssistantTests.Concept), ("powers", CampaignAssistantTests.Powers), ("standings", CampaignAssistantTests.Standings),
            ("goals", CampaignAssistantTests.Goals), ("companions", CampaignAssistantTests.Companions), ("events", CampaignAssistantTests.Events), ("quests", CampaignAssistantTests.Quests) })
        {
            Assert.Contains("properties", await client.GetStringAsync($"{url}/schema/{step}"));
            var result = await Read<DraftStepResultDto>(await client.PostAsJsonAsync($"{url}/{draft.Id}/steps", new DraftStepRequest(step, Json: json)));
            Assert.True(result.Accepted, string.Join("\n", result.Errors));
        }
        draft = Assert.Single(await client.GetFromJsonAsync<List<CampaignDraftDto>>(url) ?? []);
        Assert.Equal((null, "The Salt Road"), (draft.Next, draft.Title));

        // A step of the model's gives nothing away until asked.
        var drafts = new Rpg.Game.Settings.CampaignDrafts(backend.Store(System));
        var kept = drafts.Find(draft.Id);
        drafts.Save(kept.With(kept.Steps[1] with { Author = Rpg.Game.Settings.StepAuthor.Model }));
        var hidden = await client.GetStringAsync($"{url}/{draft.Id}");
        Assert.DoesNotContain("They serve the council", hidden);
        Assert.Contains("They serve the council", await client.GetStringAsync($"{url}/{draft.Id}?reveal=powers"));

        Assert.True((await Read<ContentImportDto>(await client.PostAsync($"{url}/{draft.Id}/finish", null))).Saved);
        Assert.Empty(await client.GetFromJsonAsync<List<CampaignDraftDto>>(url) ?? []);
        Assert.Contains(await client.GetFromJsonAsync<List<CampaignSummaryDto>>($"api/systems/{System}/campaigns") ?? [], c => c.Id == "the-salt-road");
    }

    /// <summary>The story maker: a game's party and context, then a story refused while no model is plugged in.</summary>
    [Fact]
    public async Task TheStoryMaker_OffersTheGamesParty_AndNeedsAModel()
    {
        var (_, client) = Demo("en");
        var game = await Read<GameStateDto>(await client.PostAsJsonAsync($"api/systems/{System}/games",
            new NewGameRequest("pregen-thorin", Language: "fr", AdventureId: "willowford-shrine", Companions: [new NewCompanionDto("pregen-mira")])));

        var cast = await Read<StoryCastDto>(await client.GetAsync($"api/systems/{System}/games/{game.Id}/story-cast"));

        Assert.Equal("fr", cast.Language);
        Assert.Equal([("Thorin", "hero"), ("Mira", "companion")], cast.Party.Select(p => (p.Name, p.Kind)));
        // The portrait, in the game's language, without the game's figures.
        Assert.StartsWith("Nain", cast.Party[0].Description);
        Assert.DoesNotContain("PV", cast.Party[0].Description);

        var story = await client.PostAsJsonAsync("api/stories",
            new StoryRequest("fr", cast.Party, "Léger", "Une soirée à la fête foraine", 2000, cast.Context));
        Assert.Equal(HttpStatusCode.BadGateway, story.StatusCode);
        var empty = await client.PostAsJsonAsync("api/stories", new StoryRequest("fr", cast.Party, null, "", null, null));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
    }

    /// <summary>A story told as it comes: pieces of text as the model writes them (its reasoning left out), then the finished story.</summary>
    [Fact]
    public async Task AStory_IsStreamedAsItIsWritten()
    {
        var writer = new ScriptedProvider(["<think>A plan.</think>\n# The Fair\n\nThorin laughed at the juggler.\n\nMira smiled."]);
        var host = new GameHost([Srd521GameRules.Instance], new ModelSet(writer), new TestSpace());
        var systems = new RuleSystemRegistry().Register(Srd521System.Instance);
        using var client = new HttpClient(new InProcessApi(host, systems, new SessionDto(true), new PageModels())) { BaseAddress = new Uri("https://demo.example/") };
        var request = new StoryRequest("en", [new StoryPersonDto("Thorin", "hero", "Dwarf", "cheerful")], "Light", "An evening at the fair", 500, null);

        using var response = await client.PostAsJsonAsync("api/stories/stream", request);
        Assert.Equal("application/x-ndjson", response.Content.Headers.ContentType?.MediaType);
        var lines = (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<StoryEventDto>(line, new JsonSerializerOptions(JsonSerializerDefaults.Web))!).ToList();

        Assert.True(lines.Count > 3);
        Assert.Equal("# The Fair\n\nThorin laughed at the juggler.\n\nMira smiled.", string.Concat(lines.Select(l => l.Text)));
        Assert.All(lines, l => Assert.False(l.Replace));
        var story = lines[^1].Story!;
        Assert.Equal(("The Fair", "Thorin laughed at the juggler.\n\nMira smiled."), (story.Title, story.Text));
        Assert.Contains("About 500 words", Assert.Single(writer.Requests).Messages[0].Content);

        // A failed model call once started is the last line; a story without scene is refused before anything is sent.
        var failing = await client.PostAsJsonAsync("api/stories/stream", request);
        Assert.Contains("\"error\"", await failing.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("api/stories/stream", request with { Scene = "" })).StatusCode);
    }

    private sealed class FakeImages(int pictures) : IImageProvider, IImageModels
    {
        public List<ImageRequest> Requests { get; } = [];
        public ImageModelChoice? Current => new(this, null, 768, 960);

        public Task<GeneratedImage> GenerateAsync(ImageRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Requests.Count > pictures
                ? throw new LlmException("Carte graphique pleine.", "Graphics card full.")
                : Task.FromResult(new GeneratedImage([1, 2, (byte)Requests.Count], "image/png"));
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>A story illustrated: the plan first (where each picture goes), then the pictures; a failure keeps those already sent.</summary>
    [Fact]
    public async Task AStorysIllustrations_ArePlannedThenDrawnOneByOne()
    {
        const string plan = "3 | Le départ | dwarf leaving at dawn\n1 | Les rires | dwarf laughing at a juggler";
        var systems = new RuleSystemRegistry().Register(Srd521System.Instance);
        HttpClient Client(ILlmProvider author, IImageModels? images) =>
            new(new InProcessApi(new GameHost([Srd521GameRules.Instance], new ModelSet(author), new TestSpace(), images: images), systems, new SessionDto(true), new PageModels()))
            { BaseAddress = new Uri("https://demo.example/") };
        static async Task<List<StoryEventDto>> Events(HttpResponseMessage response) =>
            [.. (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(line => JsonSerializer.Deserialize<StoryEventDto>(line, new JsonSerializerOptions(JsonSerializerDefaults.Web))!)];
        const string route = "api/stories/illustrations/stream";
        var request = new StoryIllustrationRequest("fr", "La foire", "Thorin rit.\n\nMira sourit.\n\nIls partent.", 2, [new StoryPersonDto("Thorin", "hero", "Nain")], null);

        var images = new FakeImages(2);
        var events = await Events(await Client(new ScriptedProvider([plan]), images).PostAsJsonAsync(route, request));
        Assert.Equal([(1, "Les rires"), (3, "Le départ")], events[0].Plan!.Select(p => (p.After, p.Caption)));
        Assert.Equal(["AQIB", "AQIC"], events.Skip(1).Select(e => e.Picture!.Data));
        // In landscape, in the order of the story.
        Assert.StartsWith("dwarf laughing at a juggler, ", images.Requests[0].Prompt);
        Assert.Equal((960, 768), (images.Requests[0].Width, images.Requests[0].Height));

        events = await Events(await Client(new ScriptedProvider([plan]), new FakeImages(1)).PostAsJsonAsync(route, request));
        Assert.NotNull(events[1].Picture);
        Assert.NotNull(events[2].Error);

        // Refused before any model call: no image model, no picture asked for, too many.
        var author = new ScriptedProvider([]);
        Assert.Equal(HttpStatusCode.BadRequest, (await Client(author, null).PostAsJsonAsync(route, request)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Client(author, images).PostAsJsonAsync(route, request with { Count = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Client(author, images).PostAsJsonAsync(route, request with { Count = 7 })).StatusCode);
        Assert.Empty(author.Requests);
    }

    /// <summary>The people of a game are illustrated from the prompts of their portraits: the hero, a companion taken along, an NPC; not a made-up namesake.</summary>
    [Fact]
    public async Task AStorysIllustrations_FollowThePortraitsOfTheGame()
    {
        const string plan = "1 | Rires | a dwarf laughing";
        var author = new ScriptedProvider([plan, plan, plan]);
        var space = new TestSpace();
        var host = new GameHost([Srd521GameRules.Instance], new ModelSet(author), space, images: new FakeImages(9));
        var l = Rpg.Localization.Language.English;
        var portraits = new Rpg.Game.Images.PortraitStore(space.Store(System));
        void Portrait(string id, string prompt) => portraits.Write(id, new GeneratedImage([1], "image/png"), prompt);
        Portrait(Rpg.Game.Images.PortraitStore.Character("pregen-mira"), "cleric with a silver braid");
        var game = host.Create(System, new NewGameRequest("pregen-thorin", Premise: "A fair.", Companions: [new NewCompanionDto("pregen-mira")]), l);
        Portrait(Rpg.Game.Images.PortraitStore.GameHero(game.Id), "dwarf with a red beard");
        var cast = await host.StoryCastAsync(System, game.Id);
        async Task<string> Asked(StoryIllustrationRequest request)
        {
            await foreach (var _ in host.StreamIllustrationsAsync(host.StoryToIllustrate(request, l), default)) { }
            return author.Requests[^1].Messages[1].Content;
        }

        var request = new StoryIllustrationRequest("en", null, "They laughed.", 1, cast.Party, null, System, game.Id);
        var asked = await Asked(request);
        Assert.Contains("Portrait: dwarf with a red beard", asked);
        Assert.Contains("Portrait: cleric with a silver braid", asked);

        Assert.DoesNotContain("Portrait:", await Asked(request with { People = [new StoryPersonDto("Thorin", "other", "A miller")] }));

        // The game deleted since: the story can still be illustrated.
        host.Delete(System, game.Id);
        Assert.DoesNotContain("Portrait:", await Asked(request));
    }

    /// <summary>A model that begins its answer, then never ends it.</summary>
    private sealed class EndlessProvider : ILlmProvider
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
        {
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("Never reached.");
        }

        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request,
            [global::System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return "{ \"narration\": \"The door";
            Started.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    /// <summary>The player interrupts the GM (to change models): the turn is cancelled, the game stays as it was and can be played again.</summary>
    [Fact]
    public async Task AnInterruptedTurn_LeavesTheGameAsItWas()
    {
        var model = new EndlessProvider();
        var host = new GameHost([Srd521GameRules.Instance], new ModelSet(model), new TestSpace());
        var game = host.Create(System, new NewGameRequest("pregen-pip", AdventureId: "willowford-shrine"), Rpg.Localization.Language.English);
        using var stop = new CancellationTokenSource();

        var turn = host.StartAsync(System, game.Id, Rpg.Localization.Language.English, stop.Token);
        await model.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // The panels read meanwhile show the game as saved, without waiting for the GM; the game itself comes once the turn has ended.
        await host.JournalAsync(System, game.Id, Rpg.Localization.Language.English).WaitAsync(TimeSpan.FromSeconds(30));
        await host.MerchantsAsync(System, game.Id).WaitAsync(TimeSpan.FromSeconds(30));
        var waiting = host.GetAsync(System, game.Id, Rpg.Localization.Language.English);
        Assert.False(waiting.IsCompleted);
        Assert.False(turn.IsCompleted);
        stop.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => turn);
        var after = await host.GetAsync(System, game.Id, Rpg.Localization.Language.English).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(after.IsStarted);
        Assert.Equal(game.History.Count, after.History.Count);
    }

    private sealed class TestSpace : IPlayerSpace
    {
        private readonly MemoryDocumentStore _store = new("test");
        public string Id => "test";
        public IDocumentStore Store(string systemId) => _store;
        public HostQuotas Quotas => HostQuotas.Unlimited;
        public bool RecordModelCalls => false;
        public void ReportError(Exception error) { }
    }

    /// <summary>A game's party and a character of the library against monsters, on a map: the game and the character stay as they were.</summary>
    [Fact]
    public async Task APracticeFight_CopiesAGamesParty_OntoAMap()
    {
        var (backend, client) = Demo("en");
        const string api = $"api/systems/{System}";
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync($"{api}/practice-fight")).StatusCode);
        var setup = (await client.GetFromJsonAsync<PracticeSetupDto>($"{api}/practice-fight/setup"))!;
        Assert.Equal(["tactical-combat", ""], setup.Modes.Select(m => m.Id));
        Assert.Contains(setup.Creatures, c => c.Id == "goblin-warrior" && c.Label.StartsWith("Goblin Warrior", StringComparison.Ordinal));
        Assert.Contains(setup.Terrains, t => t.Id == "forest");

        var game = await Read<GameStateDto>(await client.PostAsJsonAsync($"{api}/games",
            new NewGameRequest("pregen-thorin", AdventureId: "willowford-shrine", Companions: [new NewCompanionDto("pregen-mira")])));
        var saved = backend.Store(System).Read(Collections.Games, game.Id);
        var fighters = (await client.GetFromJsonAsync<List<FighterDto>>($"{api}/games/{game.Id}/fighters"))!;
        Assert.Equal([("Thorin", "hero"), ("Mira", "companion")], fighters.Select(f => (f.Name, f.Kind)));

        var request = new PracticeFightRequest([.. fighters.Select(f => new PracticeFighterDto(f.Id, game.Id)), new PracticeFighterDto("pregen-pip")],
            [new PracticeFoeDto("goblin-warrior", 2)], "tactical-combat", "forest", Seed: 5);
        var fight = await Read<PracticeFightDto>(await client.PostAsJsonAsync($"{api}/practice-fight", request));
        Assert.False(fight.IsOver);
        Assert.NotEmpty(fight.Lines);
        Assert.Equal(5, fight.Encounter!.Map!.Tokens.Count);
        Assert.Equal(3, fight.Encounter.Map.Tokens.Count(t => t.IsPlayer));

        // Read again (the page reloaded): the same fight, from its start.
        var again = (await client.GetFromJsonAsync<PracticeFightDto>($"{api}/practice-fight"))!;
        Assert.Equal(fight.Lines.Select(l => l.Text), again.Lines.Select(l => l.Text));
        Assert.Equal(fight.Encounter.Status, again.Encounter!.Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{api}/practice-fight/command", new PlayerInputRequest("no such command"))).StatusCode);

        for (int turn = 0; !fight.IsOver; turn++)
        {
            Assert.True(turn < 300);
            fight = await Read<PracticeFightDto>(await client.PostAsJsonAsync($"{api}/practice-fight/command", new PlayerInputRequest(fight.AutoCommand!)));
        }
        Assert.NotNull(fight.Encounter);
        Assert.Null((await client.GetFromJsonAsync<PracticeFightDto>($"{api}/practice-fight"))!.Encounter);
        Assert.Equal(saved, backend.Store(System).Read(Collections.Games, game.Id));

        // The same character from the game and from the library would be there twice.
        var twice = await client.PostAsJsonAsync($"{api}/practice-fight", request with { Party = [new("hero", game.Id), new("pregen-thorin")] });
        Assert.Equal(HttpStatusCode.BadRequest, twice.StatusCode);
        Assert.Contains("Thorin", (await twice.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    /// <summary>The solo play tools: all off for a new game, chosen at creation, changed during the game (logged in its history).</summary>
    [Fact]
    public async Task GameOptions_AreOffByDefault_ChosenAtCreation_AndChangedInPlay()
    {
        var (_, client) = Demo("en");
        var games = $"api/systems/{System}/games";
        var offered = await client.GetFromJsonAsync<List<GameOptionDto>>($"api/systems/{System}/game-options") ?? [];
        // Another system's way of playing is not offered here, nor accepted.
        Assert.Equal(global::Rpg.Game.GameOptions.Definitions.Where(d => !d.PerSystem || d.Id == "tactical-combat").Select(d => d.Id), offered.Select(o => o.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(games, new NewGameRequest("pregen-pip", AdventureId: "willowford-shrine", Options: ["formation-fights"]))).StatusCode);
        Assert.All(offered, o => Assert.False(o.Enabled));
        Assert.Equal("Random events", offered.Single(o => o.Id == "random-events").Name);
        var tone = offered.Single(o => o.Id == "tone");
        Assert.Equal("choice", tone.Kind);
        Assert.Equal(["unset", "dark", "heroic", "light"], tone.Choices!.Select(c => c.Id));
        Assert.Equal("text", offered.Single(o => o.Id == "lines").Kind);
        Assert.True(offered.Single(o => o.Id == "iron-mode").OneWay);
        Assert.DoesNotContain(offered, o => o.Id == "adult");

        var plain = await Read<GameStateDto>(await client.PostAsJsonAsync(games, new NewGameRequest("pregen-pip", AdventureId: "willowford-shrine")));
        Assert.All(plain.Options!, o => Assert.False(o.Enabled));

        var chosen = await Read<GameStateDto>(await client.PostAsJsonAsync(games, new NewGameRequest("pregen-pip", AdventureId: "willowford-shrine", Options: ["oracle", "tone=dark"])));
        Assert.Equal(["oracle", "tone"], chosen.Options!.Where(o => o.Enabled).Select(o => o.Id));
        Assert.Equal("dark", chosen.Options!.Single(o => o.Id == "tone").Value);

        var changed = await Read<GameStateDto>(await client.PostAsJsonAsync($"{games}/{chosen.Id}/options", new GameOptionRequest("random-events", true)));
        Assert.Contains(changed.Options!, o => o.Id == "random-events" && o.Enabled);
        Assert.Contains(changed.History, o => o.Text == "Option \"Random events\" on.");
        var lines = await Read<GameStateDto>(await client.PostAsJsonAsync($"{games}/{chosen.Id}/options", new GameOptionRequest("lines", true, "spiders")));
        Assert.Equal("spiders", lines.Options!.Single(o => o.Id == "lines").Value);
        var unknown = await client.PostAsJsonAsync($"{games}/{chosen.Id}/options", new GameOptionRequest("no-such-option", true));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        var hidden = await client.PostAsJsonAsync($"{games}/{chosen.Id}/options", new GameOptionRequest("adult", true, Attested: true));
        Assert.Equal(HttpStatusCode.BadRequest, hidden.StatusCode);
        Assert.Equal(["oracle", "random-events", "tone", "lines"],
            (await client.GetFromJsonAsync<GameStateDto>($"{games}/{chosen.Id}"))!.Options!.Where(o => o.Enabled).Select(o => o.Id));
    }

    /// <summary>The content editor's lists: worlds, the named world's places and NPCs, the system's creatures weakest first.</summary>
    [Fact]
    public async Task TheContentEditor_GetsItsReferenceLists()
    {
        var (_, client) = Demo("en");
        const string api = "api/systems/srd-5.2.1/content/references";

        var bare = await client.GetFromJsonAsync<ContentReferencesDto>(api);
        var world = await client.GetFromJsonAsync<ContentReferencesDto>(api + "?world=sunreach-lands");

        Assert.Contains(bare!.Worlds, w => w.Id == "sunreach-lands");
        Assert.Empty(bare.Places);
        Assert.Contains(world!.Places, p => p.Id == "highcairn" && p.Label == "Highcairn");
        Assert.Contains(world.Npcs, n => n.Id == "master-hobb" && n.Label == "Master Hobb");
        Assert.Contains(world.Creatures, c => c.Id == "wolf" && c.Label.StartsWith("Wolf (CR 1/4", StringComparison.Ordinal));
        Assert.True(world.Creatures.ToList().FindIndex(c => c.Id == "wolf") < world.Creatures.ToList().FindIndex(c => c.Id == "ogre"));
    }

    [Fact]
    public async Task JournalNotesAndMap_GoThroughTheApi()
    {
        var (_, client) = Demo("en");
        var games = $"api/systems/{System}/games";
        var game = await Read<GameStateDto>(await client.PostAsJsonAsync(games, new NewGameRequest("pregen-pip", AdventureId: "willowford-shrine")));
        var url = $"{games}/{game.Id}";

        var journal = await client.GetFromJsonAsync<JournalDto>($"{url}/journal");
        Assert.NotNull(journal);
        Assert.Empty(journal.Notes);
        Assert.NotEmpty(journal.Chapters);
        var notes = await Read<List<PlayerNoteDto>>(await client.PostAsJsonAsync($"{url}/notes", new PlayerNoteRequest(null, "Ask about the shrine.")));
        Assert.Equal("Ask about the shrine.", Assert.Single(notes).Text);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{url}/notes", new PlayerNoteRequest(3, "x"))).StatusCode);
        Assert.Single((await client.GetFromJsonAsync<JournalDto>($"{url}/journal"))!.Notes);

        var map = await client.GetFromJsonAsync<WorldMapDto>($"{url}/map");
        Assert.NotNull(map);
        Assert.All(map.Ways, w => Assert.Contains(map.Places, p => p.Id == w.From));
        Assert.All(map.Ways, w => Assert.Contains(map.Places, p => p.Id == w.To));
        Assert.NotNull(await client.GetFromJsonAsync<List<MerchantDto>>($"{url}/merchants"));
        // Places of the world keep where its author drew them.
        Assert.Contains(map.Places, p => p.Id == "willowford" && p.X == 50 && p.Y == 59);
        // Every place is on it, or inside one that is.
        Assert.All(map.Places, p => Assert.True(p.X is not null || map.Places.Any(h => h.Id == p.Within), p.Id));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{url}/travel", new TravelRequest("nowhere@normal"))).StatusCode);
        var world = await client.GetFromJsonAsync<WorldDetailDto>($"api/systems/{System}/worlds/sunreach-lands");
        Assert.Contains(world!.Map!.Places, p => p.Id == "highcairn" && p.X == 60);
        var story = await client.GetStringAsync($"{url}/story");
        Assert.StartsWith("# ", story);
        Assert.Contains("System Reference Document 5.2.1", story);
        var page = await client.GetAsync($"{url}/story?format=html");
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        var html = await page.Content.ReadAsStringAsync();
        Assert.StartsWith("<!DOCTYPE html>", html);
        Assert.Contains("<a href=\"https://creativecommons.org/licenses/by/4.0/legalcode\">", html);
    }

    [Fact]
    public async Task MemoryAndBranches_GoThroughTheApi()
    {
        var (_, client) = Demo("en");
        var games = $"api/systems/{System}/games";
        var game = await Read<GameStateDto>(await client.PostAsJsonAsync(games, new NewGameRequest("pregen-pip", AdventureId: "willowford-shrine", Options: ["memory-editing", "branches"])));
        var url = $"{games}/{game.Id}";

        var memory = await client.GetFromJsonAsync<List<MemoryEntryDto>>($"{url}/memory") ?? [];
        Assert.All(memory, e => Assert.False(string.IsNullOrEmpty(e.Id)));
        var unknown = await client.PostAsJsonAsync($"{url}/memory", new MemoryCorrectionRequest("fact:999", "x"));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var points = await Read<List<SavePointDto>>(await client.PostAsJsonAsync($"{url}/points", new SavePointRequest("Start")));
        Assert.Equal("Start", Assert.Single(points).Name);
        var branch = await Read<GameSummaryDto>(await client.PostAsJsonAsync($"{url}/branch", new BranchRequest("Pip again", points[0].Number)));
        Assert.Equal("Pip again", branch.Title);
        Assert.Empty((await client.DeleteFromJsonAsync<List<SavePointDto>>($"{url}/points/{points[0].Number}"))!);
        Assert.Equal(2, (await client.GetFromJsonAsync<List<GameSummaryDto>>(games))!.Count);
    }

    [Fact]
    public void TheDocuments_ComeBackFromTheirExport()
    {
        var store = new MemoryDocumentStore();
        store.Write(Collections.Games, "a", "{\"x\":1}");
        store.Write(Collections.Characters, "b", "{}");
        var copy = new MemoryDocumentStore();
        copy.Import(store.Export());
        Assert.Equal("{\"x\":1}", copy.Read(Collections.Games, "a"));
        Assert.Single(copy.List(Collections.Characters));
        copy.Import("not json");
        Assert.Empty(copy.List(Collections.Games));
    }

    /// <summary>A game saved to a file and taken back, here or in another Soroto: a new game, the same story; another system's file is refused.</summary>
    [Fact]
    public async Task AGame_IsExported_ThenImportedAsANewGame()
    {
        var (_, client) = Demo("en");
        var games = $"api/systems/{System}/games";
        var state = await Read<GameStateDto>(await client.PostAsJsonAsync(games, new NewGameRequest("pregen-thorin", AdventureId: "willowford-shrine", Seed: 3)));

        using var export = await client.GetAsync($"{games}/{state.Id}/export");
        Assert.True(export.IsSuccessStatusCode);
        Assert.Equal($"{state.Id}.soroto-game.json", export.Content.Headers.ContentDisposition?.FileNameStar ?? export.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var json = await export.Content.ReadAsStringAsync();

        var imported = await Read<GameSummaryDto>(await client.PostAsJsonAsync($"{games}/import", new GameImportRequest(json)));
        Assert.NotEqual(state.Id, imported.Id);
        var copy = await Read<GameStateDto>(await client.GetAsync($"{games}/{imported.Id}"));
        Assert.Equal(state.Title, copy.Title);
        Assert.Equal(2, (await client.GetFromJsonAsync<List<GameSummaryDto>>(games))!.Count);

        var other = json.Replace($"\"systemId\": \"{System}\"", "\"systemId\": \"another-system\"");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{games}/import", new GameImportRequest(other))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{games}/import", new GameImportRequest("not json"))).StatusCode);
    }
}
