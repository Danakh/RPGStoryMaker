using System.Net;
using Microsoft.AspNetCore.Builder;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Server.Data;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Systems.Srd521.Definitions;
using Rpg.Game.Storage;
using Rpg.Web;

namespace Rpg.Server.Tests;

/// <summary>The game API end to end, with a scripted GM and a temporary saves directory.</summary>
public sealed class GameApiTests : IDisposable
{
    private const string Games = "api/systems/srd-5.2.1/games";
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-server-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ScriptedModels _models = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly AccountService _accounts;
    private readonly Rpg.Game.Storage.IDocumentStore _system;
    private readonly HttpClient _client;

    public GameApiTests()
    {
        _accounts = TestAccounts.Prepare(Path.Combine(_saves, "soroto.db"));
        // The default account's saves (the server keeps each account's games, characters and content apart).
        _system = AccountSaves.Store(_saves, "srd-5.2.1", _accounts.FindByEmail(TestAccounts.Email)!.Id);
        var catalog = Srd521System.Instance.Catalog;
        var sheet = new CharacterSheet
        {
            Id = "thorin",
            Name = "Thorin",
            SpeciesId = "dwarf",
            BackgroundId = "soldier",
            ClassId = "fighter",
            BaseAbilityScores = new AbilityScores(Strength: 15, Dexterity: 13, Constitution: 14, Intelligence: 10, Wisdom: 12, Charisma: 8),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Strength] = 2, [Ability.Constitution] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["dwarvish", "giant"],
                ["background.soldier.gamingSet"] = ["dice-set"],
                ["class.fighter.skills"] = ["Perception", "Survival"],
                ["class.fighter.fightingStyle"] = ["fighting-style-defense"],
                ["class.fighter.weaponMastery"] = ["greatsword", "flail", "javelin"],
            },
        };
        new CharacterRepository(_system)
            .Save(CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, catalog, "A", "A"), catalog));

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Saves", _saves);
            builder.UseSetting("Database", Path.Combine(_saves, "soroto.db"));
            builder.UseSetting("LlmSettingsFile", Path.Combine(_saves, "llm-settings.json"));
            builder.UseSetting("AdminSettingsFile", Path.Combine(_saves, "admin-settings.json"));
            // "Server Test Model" never reaches a real LM Studio: nothing listens on port 1.
            builder.UseSetting("ServerTestModelUrl", "http://127.0.0.1:1/v1");
            builder.ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IAccountModels>(_models));
                // Requests come from the server's own machine unless a test says otherwise (ClientFrom).
                services.AddSingleton<IStartupFilter>(new ClientAddress(IPAddress.Loopback));
            });
        });
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
        TestAccounts.SignInAsync(_client).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        TestAccounts.Release();
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    /// <summary>A GM answering from a shared queue of recorded answers; an empty queue fails like a server that is down.</summary>
    private sealed class ScriptedModels : IAccountModels, IModelSet, ILlmProvider
    {
        public Queue<string> Answers { get; } = new();

        /// <summary>Set: a streamed answer signals it, then never comes (until cancelled).</summary>
        public TaskCompletionSource? Stuck { get; set; }

        public IModelSet For(int accountId) => this;

        public ILlmProvider For(ModelRole role) => this;

        /// <summary>The recorded answers play the game master; what the player attempts is always sorted the same way.</summary>
        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            request.JsonSchema?.Name == "player_intents"
                ? Task.FromResult(new LlmResponse("""{ "intents": [{ "text": "agir", "kind": "other" }] }""", "stop", null))
            : Answers.TryDequeue(out var answer)
                ? Task.FromResult(new LlmResponse(answer, "stop", null))
                : throw new LlmException("Modèle injoignable (test).", "Model unreachable (test).");

        /// <summary>Streams the answer in chunks of 7 characters.</summary>
        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (Stuck is { } stuck)
            {
                stuck.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            var answer = (await CompleteAsync(request, cancellationToken)).Content;
            for (int i = 0; i < answer.Length; i += 7)
                yield return answer.Substring(i, Math.Min(7, answer.Length - i));
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>The story maker on the server: the game's cast, then the story sent as lines of JSON as it is written.</summary>
    [Fact]
    public async Task AStory_IsStreamedAsLinesOfJson()
    {
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", Premise: "Une fête.")));
        var cast = await Read<StoryCastDto>(await _client.GetAsync($"{Games}/{created.Id}/story-cast"));
        Assert.Equal("Thorin", cast.Party[0].Name);
        Assert.Contains("Une fête.", cast.Context);

        _models.Answers.Enqueue("# La foire\n\nThorin rit.");
        using var response = await _client.PostAsJsonAsync("api/stories/stream", new StoryRequest("fr", cast.Party, null, "Une soirée à la foire", 500, cast.Context));
        Assert.Equal("application/x-ndjson", response.Content.Headers.ContentType?.MediaType);
        var lines = (await response.Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => System.Text.Json.JsonSerializer.Deserialize<StoryEventDto>(line, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!).ToList();
        Assert.Equal("# La foire\n\nThorin rit.", string.Concat(lines.Select(l => l.Text)));
        Assert.Equal("La foire", lines[^1].Story!.Title);

        // The model down once the answer started: an error line.
        var failed = await (await _client.PostAsJsonAsync("api/stories/stream", new StoryRequest("fr", cast.Party, null, "Une soirée", 500, null))).Content.ReadAsStringAsync();
        Assert.Contains("\"error\"", failed);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("api/stories/stream", new StoryRequest("fr", [], null, "Une soirée", 500, null))).StatusCode);

        // The server has no image model: its illustrations are refused with what to do.
        var pictures = await _client.PostAsJsonAsync("api/stories/illustrations/stream", new StoryIllustrationRequest("fr", "La foire", "Thorin rit.", 1, cast.Party, null));
        Assert.Equal(HttpStatusCode.BadRequest, pictures.StatusCode);
        Assert.Contains("LLM", (await pictures.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    [Fact]
    public async Task AGame_WithACompanion_ShowsIt_AndItsTacticsCanBeChanged()
    {
        var repository = new CharacterRepository(_system);
        repository.Save(repository.Find("thorin") with { Id = "borin", Name = "Borin" });

        var tactics = await _client.GetFromJsonAsync<List<CompanionTacticsDto>>("api/systems/srd-5.2.1/companion-tactics");
        Assert.Contains(tactics!, t => t.Id == "healer" && t.Name == "Soigneur");

        var created = (await (await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", Premise: "Un pont.",
            Companions: [new NewCompanionDto("borin", "guardian")]))).Content.ReadFromJsonAsync<GameStateDto>())!;
        var companion = Assert.Single(created.Companions!);
        Assert.Equal("Borin", companion.Name);
        Assert.Equal("Garde du corps", companion.TacticsName);
        Assert.Contains("Guerrier niveau 1", companion.Summary);

        var changed = await _client.PostAsJsonAsync($"{Games}/{created.Id}/companions/{companion.Id}/tactics", new CompanionTacticsRequest("fighter"));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("fighter", (await changed.Content.ReadFromJsonAsync<GameStateDto>())!.Companions![0].Tactics);
        var invalid = await _client.PostAsJsonAsync($"{Games}/{created.Id}/companions/{companion.Id}/tactics", new CompanionTacticsRequest("berserk"));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    /// <summary>The player's own goal through the API: shown without its hidden truth, dropped with the engine's option, undone like any turn.</summary>
    [Fact]
    public async Task AGoalOfThePlayersOwn_IsShownBeforeItBegins()
    {
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin")));
        Assert.False(created.CanSetGoal);
        _models.Answers.Enqueue("""{ "narration": "Un feu s'éteint.", "actions": [ { "type": "change_location", "location": "Le vieux camp", "description": "Des cendres.", "settlement": "hors localité" } ] }""");
        var started = await Read<GameTurnResponse>(await _client.PostAsync($"{Games}/{created.Id}/start", null));
        Assert.Equal((true, null), (started.State.CanSetGoal, started.State.Goal));

        _models.Answers.Enqueue("""
            { "goal": "retrouver mon frère", "firstStep": true, "title": "Sur les traces de Tam", "objective": "Atteindre la chapelle.", "lead": "Une écharpe dans les cendres.",
              "assumes": ["Le frère de Thorin s'appelle Tam."], "place": { "name": "La chapelle noyée", "description": "Un clocher." }, "truth": "Tam se cache." }
            """);
        var response = await _client.PostAsJsonAsync($"{Games}/{created.Id}/goal", new PlayerInputRequest("Retrouver mon frère."));
        Assert.DoesNotContain("se cache", await response.Content.ReadAsStringAsync());
        var goal = (await Read<GameTurnResponse>(response)).State.Goal!;
        Assert.Equal(("Sur les traces de Tam", "Une écharpe dans les cendres.", "retrouver mon frère"), (goal.Title, goal.Lead, goal.FirstStepOf));
        Assert.Equal(["Le frère de Thorin s'appelle Tam."], goal.Assumes);

        var dropped = await Read<GameTurnResponse>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/progress", new ProgressRequest(goal.Drop)));
        Assert.Null(dropped.State.Goal);
        Assert.NotNull((await Read<UndoResponse>(await _client.PostAsync($"{Games}/{created.Id}/undo", null))).State.Goal);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync($"{Games}/{created.Id}/goal", new PlayerInputRequest(" "))).StatusCode);
    }

    /// <summary>The last turns are undone one by one: the roll pending again, the player's text given back, then nothing left.</summary>
    [Fact]
    public async Task TheLastTurns_AreUndone()
    {
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin")));
        Assert.False(created.CanUndo);
        _models.Answers.Enqueue("""{ "narration": "Un pont.", "actions": [] }""");
        Assert.True((await Read<GameTurnResponse>(await _client.PostAsync($"{Games}/{created.Id}/start", null))).State.CanUndo);
        _models.Answers.Enqueue("""{ "narration": "Glissant.", "actions": [ { "type": "request_check", "test": "Athlétisme", "dc": 10, "mode": "normal", "reason": "traverser" } ] }""");
        await Read<GameTurnResponse>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("Je traverse.")));
        _models.Answers.Enqueue("""{ "narration": "Vous traversez.", "actions": [] }""");
        await Read<GameTurnResponse>(await _client.PostAsync($"{Games}/{created.Id}/roll", null));

        var undone = await Read<UndoResponse>(await _client.PostAsync($"{Games}/{created.Id}/undo", null));
        Assert.Null(undone.Input);
        Assert.Single(undone.State.PendingRolls);
        Assert.DoesNotContain(undone.State.History, o => o.Text == "Vous traversez.");

        undone = await Read<UndoResponse>(await _client.PostAsync($"{Games}/{created.Id}/undo", null));
        Assert.Equal("Je traverse.", undone.Input);
        Assert.Empty(undone.State.PendingRolls);
        Assert.True(undone.State.CanUndo);
        Assert.Empty(undone.State.ProgressOptions!);

        undone = await Read<UndoResponse>(await _client.PostAsync($"{Games}/{created.Id}/undo", null));
        Assert.False(undone.State.IsStarted);
        Assert.False(undone.State.CanUndo);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsync($"{Games}/{created.Id}/undo", null)).StatusCode);
    }

    [Fact]
    public async Task AGame_IsCreatedStartedAndPlayed()
    {
        var characters = await _client.GetFromJsonAsync<List<CharacterSummaryDto>>("api/systems/srd-5.2.1/characters");
        Assert.Equal("Nain, Guerrier niveau 1", Assert.Single(characters!, c => !c.Pregenerated).Summary);
        Assert.True(characters!.Last().Pregenerated); // the system's pregenerated characters come last
        // The companion the new game form offers when the party is short: the Barbarian for a Fighter.
        Assert.Equal(["pregen-korga"], characters!.Single(c => !c.Pregenerated).SuggestedCompanions);

        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", Premise: "Un pont.")));
        Assert.False(created.IsStarted);
        Assert.Equal("Thorin", created.CharacterName);

        _models.Answers.Enqueue("""{ "narration": "Un pont de pierre enjambe le fleuve.", "actions": [ { "type": "change_location", "location": "Pont", "description": "Un vieux pont." } ] }""");
        var start = await Read<GameTurnResponse>(await _client.PostAsync($"{Games}/{created.Id}/start", null));
        Assert.Contains(start.Outputs, o => o.Kind == "narration" && o.Text == "Un pont de pierre enjambe le fleuve.");
        Assert.True(start.State.IsStarted);
        Assert.Equal("Pont", start.State.Location);

        _models.Answers.Enqueue("""{ "narration": "Les pierres sont glissantes.", "actions": [ { "type": "request_check", "test": "Athlétisme", "dc": 10, "mode": "normal", "reason": "traverser" } ] }""");
        var input = await Read<GameTurnResponse>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("Je traverse.")));
        Assert.Equal("Test de Force (Athlétisme), DD 10 — traverser", Assert.Single(input.State.PendingRolls));
        Assert.DoesNotContain(input.Outputs, o => o.Kind == "narration");

        _models.Answers.Enqueue("""{ "narration": "Vous traversez.", "actions": [] }""");
        var roll = await Read<GameTurnResponse>(await _client.PostAsync($"{Games}/{created.Id}/roll", null));
        Assert.Contains(roll.Outputs, o => o.Kind == "roll" && o.Text.StartsWith("Test de Force (Athlétisme)"));
        Assert.Empty(roll.State.PendingRolls);

        // Reloading the game shows the whole story; texts in the request's language.
        var english = new HttpRequestMessage(HttpMethod.Get, $"{Games}/{created.Id}");
        english.Headers.AcceptLanguage.ParseAdd("en");
        var state = await Read<GameStateDto>(await _client.SendAsync(english));
        // The narration written along with the roll request is dropped (it tends to tell the outcome before the dice).
        Assert.Equal(["narration", "note", "player", "roll", "narration"], state.History.Select(o => o.Kind));
        Assert.StartsWith("Strength (Athletics) check", state.History[3].Text);
        Assert.Contains("Thorin — Dwarf, level 1 Fighter", state.Character);

        var game = Assert.Single((await _client.GetFromJsonAsync<List<GameSummaryDto>>(Games))!);
        Assert.Equal((created.Id, 1, "Pont"), (game.Id, game.Turn, game.Location));
    }

    [Fact]
    public async Task ALevelGained_AsksForItsChoices_WhichAreMadeWithoutTheGm()
    {
        var catalog = Srd521System.Instance.Catalog;
        var mira = new CharacterSheet
        {
            Id = "mira",
            Name = "Mira",
            SpeciesId = "human",
            BackgroundId = "acolyte",
            ClassId = "cleric",
            Size = Size.Medium,
            Experience = 290,
            BaseAbilityScores = new AbilityScores(Strength: 10, Dexterity: 12, Constitution: 14, Intelligence: 8, Wisdom: 15, Charisma: 13),
            AbilityIncreases = new Dictionary<Ability, int> { [Ability.Wisdom] = 2, [Ability.Charisma] = 1 },
            Choices = new Dictionary<string, IReadOnlyList<string>>
            {
                ["creation.languages"] = ["dwarvish", "elvish"],
                ["species.human.skillful"] = ["Perception"],
                ["species.human.versatile"] = ["skilled"],
                ["feat.skilled.skills"] = ["Athletics", "Stealth", "Arcana"],
                ["class.cleric.skills"] = ["History", "Persuasion"],
                ["class.cleric.divineOrder"] = ["protector"],
                ["feat.magicInitiateCleric.ability"] = ["Wisdom"],
                ["feat.magicInitiateCleric.cantrips"] = ["guidance", "spare-the-dying"],
                ["feat.magicInitiateCleric.spell"] = ["bless"],
                ["class.cleric.cantrips"] = ["sacred-flame", "light", "thaumaturgy"],
                ["class.cleric.prepared"] = ["cure-wounds", "guiding-bolt", "healing-word", "shield-of-faith"],
            },
        };
        new CharacterRepository(_system)
            .Save(CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(mira, catalog, "A", "A"), catalog));
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("mira", Premise: "Une chapelle.")));
        _models.Answers.Enqueue("""{ "narration": "Une chapelle.", "actions": [] }""");
        await Read<GameTurnResponse>(await _client.PostAsync($"{Games}/{created.Id}/start", null));
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync($"{Games}/{created.Id}/choices", new CreationRequest([]))).StatusCode);

        _models.Answers.Enqueue("""{ "narration": "Bravo.", "actions": [ { "type": "award_xp", "amount": 10, "reason": "chapelle" } ] }""");
        var turn = await Read<GameTurnResponse>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("Je prie.")));
        Assert.Equal("Niveau 2 : choix à faire", turn.State.PendingChoices);

        var step = await Read<CreationStepDto>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/choices", new CreationRequest([])));
        Assert.Equal("choice", step.Question!.Kind);
        var refused = await Read<CreationStepDto>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/choices", new CreationRequest([["bless"]])));
        Assert.Equal(0, refused.AnswerIndex);
        Assert.NotNull(refused.Error);

        var applied = await Read<GameTurnResponse>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/choices/apply", new CreationRequest([["sanctuary"]])));
        Assert.Equal("Choix du niveau 2 : Sanctuaire.", Assert.Single(applied.Outputs).Text);
        Assert.Equal("Niveau 2 : remplacement possible", applied.State.PendingChoices);
        var kept = await Read<GameTurnResponse>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/choices/apply", new CreationRequest([["keep"]])));
        Assert.Null(kept.State.PendingChoices);
        Assert.Contains("Sanctuaire", kept.State.Character);
    }

    [Fact]
    public async Task TheSheet_EquipsItems_WithoutTheGm()
    {
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", Premise: "Une forge.")));
        _models.Answers.Enqueue("""{ "narration": "Une forge.", "actions": [] }""");
        await Read<GameTurnResponse>(await _client.PostAsync($"{Games}/{created.Id}/start", null));

        var flail = created.Sheet.Sections.Single(s => s.Title == "Équipement").Entries.Single(e => e.Label == "Fléau d’armes");
        var command = Assert.Single(flail.Commands!);
        Assert.Equal(("En main", "equip flail"), (command.Label, command.Command));

        var turn = await Read<GameTurnResponse>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/command", new PlayerInputRequest(command.Command)));
        Assert.Equal("Fléau d’armes en main (rangé : Épée à deux mains).", Assert.Single(turn.Outputs).Text);
        var entries = turn.State.Sheet.Sections.Single(s => s.Title == "Équipement").Entries;
        Assert.StartsWith("en main", entries.Single(e => e.Label == "Fléau d’armes").Value);
        Assert.Empty(_models.Answers); // no GM call

        var refused = await _client.PostAsJsonAsync($"{Games}/{created.Id}/command", new PlayerInputRequest("equip flail"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task WhatTheGameWrites_CarriesTheGlossaryTermsItNames()
    {
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", Premise: "Une forge.")));
        _models.Answers.Enqueue("""{ "narration": "Le Zombi se relève et prend l’état À terre.", "actions": [] }""");
        var turn = await Read<GameTurnResponse>(await _client.PostAsync($"{Games}/{created.Id}/start", null));

        // The narration names a monster and a condition: both are offered as links to their article.
        var narration = turn.Outputs.Single(o => o.Kind == "narration");
        Assert.Equal([("monsters", "zombie", "Zombi"), ("rules", "prone", "À terre")],
            narration.Links!.Select(l => (l.Category, l.Id, l.Name)));

        // A line of the sheet names its item.
        var flail = turn.State.Sheet.Sections.Single(s => s.Title == "Équipement").Entries.Single(e => e.Label == "Fléau d’armes");
        Assert.Equal(("items", "flail"), (flail.Links![0].Category, flail.Links[0].Id));

        // The player's own words are left alone.
        _models.Answers.Enqueue("""{ "narration": "Le Zombi te fixe.", "actions": [] }""");
        var input = await Read<GameTurnResponse>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("Je regarde le Zombi.")));
        Assert.Null(input.State.History.Last(o => o.Kind == "player").Links);
        Assert.NotNull(input.State.History.Last(o => o.Kind == "narration").Links);
    }

    [Fact]
    public async Task AGame_FollowsAWrittenAdventure()
    {
        var adventures = await _client.GetFromJsonAsync<List<AdventureSummaryDto>>("api/systems/srd-5.2.1/adventures?lang=en");
        var adventure = Assert.Single(adventures!, a => a.Id == "willowford-shrine");
        Assert.Equal(("The Willowford Shrine", 1, 5), (adventure.Title, adventure.Level, adventure.SceneCount));
        // Willowford is played through its campaign; the open-world guild's adventures are played on their own, in its world.
        Assert.True(adventure.InStoryCampaign);
        var guild = Assert.Single(adventures!, a => a.Id == "rats-in-the-granary");
        Assert.Equal((false, "sunreach-lands"), (guild.InStoryCampaign, guild.WorldId));
        // The guild's campaign holds its dungeon, played in order, and offers the independent adventures as quests.
        var campaigns = await _client.GetFromJsonAsync<List<CampaignSummaryDto>>("api/systems/srd-5.2.1/campaigns?lang=en");
        var openWorld = Assert.Single(campaigns!, c => c.OpenWorld);
        Assert.DoesNotContain(guild.Id, openWorld.AdventureIds);
        Assert.Contains(guild.Id, openWorld.QuestIds);

        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", AdventureId: "willowford-shrine")));
        Assert.Equal("Le sanctuaire du Gué-aux-Saules", created.Title);
        Assert.Equal(new AdventureProgressDto("Le sanctuaire du Gué-aux-Saules", 1, 5, false), created.Adventure);

        _models.Answers.Enqueue("""{ "narration": "La pluie tombe sur le Saule Penché.", "actions": [] }""");
        _models.Answers.Enqueue("""{ "narration": "Vous partez vers la colline.", "actions": [], "scene": "Le sentier des Ronces" }""");
        // The inn's planned reward is not earned: the engine asks once, the GM sends its answer back (forgone).
        _models.Answers.Enqueue("""{ "narration": "Vous partez vers la colline.", "actions": [], "scene": "Le sentier des Ronces" }""");
        _models.Answers.Enqueue("Résumé.");
        _models.Answers.Enqueue("""{ "narration": "Des ronces partout.", "actions": [] }""");
        await Read<GameTurnResponse>(await _client.PostAsync($"{Games}/{created.Id}/start", null));
        var turn = await Read<GameTurnResponse>(await _client.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("Je pars.")));

        Assert.Contains(turn.Outputs, o => o.Kind == "note" && o.Text == "Aventure : « Le sentier des Ronces »");
        Assert.Equal(2, turn.State.Adventure!.Scene);
        var game = Assert.Single((await _client.GetFromJsonAsync<List<GameSummaryDto>>(Games))!);
        Assert.Equal("Le sanctuaire du Gué-aux-Saules", game.Adventure);

        var unknown = await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", AdventureId: "nope"));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task AGame_PlaysACampaign_OrAPlayersWorld()
    {
        var campaigns = await _client.GetFromJsonAsync<List<CampaignSummaryDto>>("api/systems/srd-5.2.1/campaigns?lang=en");
        var campaign = Assert.Single(campaigns!, c => c.Id == "willow-vale-chronicles");
        Assert.Equal(("The Sunreach Lands", "sunreach-lands"), (campaign.World, campaign.WorldId));
        Assert.Equal(["The Willowford Shrine", "The Mistmere Relics", "The Rite of the Sleeping Waters", "The Watchtower in the Hills", "The Harvest Requiem"], campaign.Adventures);

        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", CampaignId: "willow-vale-chronicles")));
        Assert.Equal("Chroniques du Val des Saules", created.Title);
        Assert.Equal("Le sanctuaire du Gué-aux-Saules", created.Adventure!.Title);
        var game = Assert.Single((await _client.GetFromJsonAsync<List<GameSummaryDto>>(Games))!);
        Assert.Equal(("Chroniques du Val des Saules", "Auberge du Saule Penché"), (game.Campaign, game.Location));

        // A world written by the player, in French only.
        _system.Write("worlds", "isle", """
            { "id": "isle", "language": "fr", "title": "L'île aux brumes", "summary": "Une île.", "description": "Brumeuse.",
              "locations": [ { "id": "port", "name": "Le port", "description": "Des barques." } ] }
            """);
        var worlds = await _client.GetFromJsonAsync<List<WorldSummaryDto>>("api/systems/srd-5.2.1/worlds?lang=en");
        Assert.Equal(new WorldSummaryDto("isle", "L'île aux brumes", "Une île.", "fr", 1, 0), Assert.Single(worlds!, w => w.Id == "isle"));
        var english = await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", Language: "en", WorldId: "isle"));
        Assert.Equal(HttpStatusCode.BadRequest, english.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", Language: "fr", WorldId: "isle"))).StatusCode);
    }

    [Fact]
    public async Task Library_ShowsWorldsCampaignsAndAdventures_SecretsOnlyOnRequest()
    {
        const string System = "api/systems/srd-5.2.1";
        var world = (await _client.GetFromJsonAsync<WorldDetailDto>($"{System}/worlds/sunreach-lands?lang=en"))!;
        Assert.Equal(("The Sunreach Lands", false, null), (world.Title, world.Own, world.Language));
        var oak = Assert.Single(world.Locations, l => l.Id == "lightning-oak");
        Assert.Equal(("Site", "greywood", "Greywood", null), (oak.Kind, oak.Parent!.Id, oak.Parent.Title, oak.Secret));
        // The land, in the rule system's words; the form editor lists the system's terrains.
        Assert.Equal("forest", oak.Terrain);
        var schema = await _client.GetStringAsync($"{System}/content/schema/world");
        Assert.Contains("\"enum\":[\"road\",", schema);
        var roderic = Assert.Single(world.Npcs, n => n.Id == "captain-roderic");
        Assert.Equal(("Mistmere", "Guard (CR 1/8, 25 XP)", true), (roderic.Location!.Title, roderic.Creature, roderic.Alive));
        Assert.Contains(world.Campaigns, c => c.Id == "willow-vale-chronicles");
        Assert.Contains(world.Adventures, a => a.Id == "willowford-shrine");
        var secrets = (await _client.GetFromJsonAsync<WorldDetailDto>($"{System}/worlds/sunreach-lands?lang=fr&spoilers=true"))!;
        Assert.StartsWith("Un ancien autel de Mélisse", Assert.Single(secrets.Locations, l => l.Id == "greywood").Secret);

        var campaign = (await _client.GetFromJsonAsync<CampaignDetailDto>($"{System}/campaigns/willow-vale-chronicles?lang=en"))!;
        Assert.Equal(("sunreach-lands", "The Sunreach Lands"), (campaign.World.Id, campaign.World.Title));
        Assert.Equal(["willowford-shrine", "mistmere-relics", "marsh-drowned-rite", "tour-du-guet-nord", "harvest-requiem"], campaign.Adventures.Select(a => a.Id));
        Assert.Null(campaign.Background);

        var hidden = (await _client.GetFromJsonAsync<AdventureDetailDto>($"{System}/adventures/willowford-shrine?lang=en"))!;
        Assert.Equal(("sunreach-lands", 0, null), (hidden.World!.Id, hidden.Scenes.Count, hidden.Hook));
        Assert.True(hidden.SceneCount > 0);
        Assert.Contains(hidden.Campaigns, c => c.Id == "willow-vale-chronicles");
        var adventure = (await _client.GetFromJsonAsync<AdventureDetailDto>($"{System}/adventures/willowford-shrine?lang=en&spoilers=true"))!;
        Assert.Equal(adventure.SceneCount, adventure.Scenes.Count);
        Assert.NotNull(adventure.Background);
        var relics = (await _client.GetFromJsonAsync<AdventureDetailDto>($"{System}/adventures/mistmere-relics?lang=en&spoilers=true"))!;
        Assert.Contains(relics.Npcs, n => n.FromWorld && n.Id == "sister-ysolde");
        // Items: carried by an NPC, hidden and found by a planned check.
        var market = Assert.Single(relics.Scenes, s => s.Id == "market");
        Assert.Equal(new ContentRefDto("osric", "Osric Goodpledge"), Assert.Single(market.Items, i => i.Id == "oak-leaf-chalice").Holder);
        var censer = Assert.Single(market.Items, i => i.Id == "silver-censer");
        Assert.Equal((true, "under Osric's counter", "Guessing what Osric is hiding"), (censer.Hidden, censer.Spot, Assert.Single(censer.RevealedBy)));
        // A failed planned check's consequence, in the rule system's words.
        var requiem = (await _client.GetFromJsonAsync<AdventureDetailDto>($"{System}/adventures/harvest-requiem?lang=en&spoilers=true"))!;
        var trap = requiem.Scenes.Single(s => s.Id == "descente").Checks.Single(c => c.Action == "Spot a trap in the side gallery");
        Assert.Equal("Hazard: 2d10 Bludgeoning, DC 13 Dexterity saving throw (success: half damage), the whole party", Assert.Single(trap.OnFailure!));
        Assert.Contains(relics.Scenes.Single(s => s.Id == "return").Items, i => i.Name == "Healer’s Kit" && i.Holder!.Title == "Sister Ysolde");
        Assert.Contains(adventure.Scenes, s => s.PlaceId is not null && s.PlaceName is not null);
        Assert.Contains(adventure.Scenes.SelectMany(s => s.Encounters).SelectMany(e => e.Foes), f => f.Contains(" XP)"));
        Assert.All(adventure.Scenes.SelectMany(s => s.Exits), e => Assert.NotNull(e.Scene.Title));

        // The player's content is marked as theirs; unknown ids are errors.
        _system.Write("worlds", "isle", """
            { "id": "isle", "language": "fr", "title": "L'île aux brumes", "summary": "Une île.", "description": "Brumeuse.",
              "locations": [ { "id": "port", "name": "Le port", "description": "Des barques.", "secret": "Un trésor." } ] }
            """);
        var isle = (await _client.GetFromJsonAsync<WorldDetailDto>($"{System}/worlds/isle?lang=en"))!;
        Assert.Equal((true, "fr", "Le port", "Place"), (isle.Own, isle.Language, Assert.Single(isle.Locations).Name, isle.Locations[0].Kind));
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{System}/worlds/nope")).StatusCode);
    }

    [Fact]
    public async Task CampaignGlossary_StartsWithWhatTheContentListsAsKnown()
    {
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", CampaignId: "willow-vale-chronicles")));

        var glossary = (await _client.GetFromJsonAsync<CampaignGlossaryDto>($"{Games}/{created.Id}/glossary?lang=en"))!;

        Assert.Equal(["Aerindor", "Auberge du Saule Penché", "Brumelac", "Guet-du-Fen", "Le Gué-aux-Saules", "Les Landes d'Ardoise", "Les Marches Noyées", "Les Terres de Sunreach", "Le temple des Moissons", "Le Val des Saules", "Le Voile Rompu", "Port-Ardoise"], glossary.Places.Select(p => p.Name));
        var inn = glossary.Places.Single(p => p.Name == "Auberge du Saule Penché");
        Assert.True(inn is { Here: true, Visited: true, Kind: "Building", Within: "Le Gué-aux-Saules" });
        Assert.False(glossary.Places.Single(p => p.Name == "Brumelac").Visited);
        Assert.Empty(glossary.Npcs);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{Games}/nope/glossary")).StatusCode);
    }

    [Fact]
    public async Task Glossary_ListsTheSystemsContent_ThenOneArticleAtATime()
    {
        const string System = "api/systems/srd-5.2.1";
        var categories = (await _client.GetFromJsonAsync<List<GlossaryCategoryDto>>($"{System}/glossary?lang=fr"))!;
        Assert.Equal(["classes", "spells", "monsters", "items", "feats", "species", "backgrounds", "rules"], categories.Select(c => c.Id));
        Assert.Contains(categories[1].Entries, e => e.Name == "Boule de feu" && e.Group == "Niveau 3");
        Assert.Contains(categories[3].Entries, e => e.Name == "Arme ardente" && e.Group == "Objet rare");
        Assert.Contains(categories[7].Entries, e => e.Name == "À terre" && e.Group == "États");

        var fireball = (await _client.GetFromJsonAsync<GlossaryArticleDto>($"{System}/glossary/spells/fireball?lang=en"))!;
        Assert.Equal(("Fireball", "Level 3 Evocation"), (fireball.Name, fireball.Subtitle));
        Assert.NotNull(fireball.Description);
        var tongue = (await _client.GetFromJsonAsync<GlossaryArticleDto>($"{System}/glossary/items/flame-tongue?lang=en"))!;
        Assert.Equal(("Flame Tongue", "Martial weapon, rare item"), (tongue.Name, tongue.Subtitle));
        Assert.Contains(tongue.Facts, f => f.Label == "Extra damage" && f.Value == "2d6 Fire");
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{System}/glossary/spells/nope")).StatusCode);
    }

    [Fact]
    public async Task Content_WrittenByAChatbot_IsCheckedThenSaved()
    {
        const string Content = "api/systems/srd-5.2.1/content";
        var prompt = await Read<AuthoringPromptDto>(await _client.PostAsJsonAsync($"{Content}/prompt",
            new AuthoringPromptRequest("campaign", "fr", "Une campagne de brigands", "sunreach-lands", Example: false)));
        Assert.Contains("## Le monde de la campagne (\"world\": \"sunreach-lands\")", prompt.Prompt);
        Assert.Contains("Une campagne de brigands", prompt.Prompt);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync($"{Content}/prompt", new AuthoringPromptRequest("campaign", "fr"))).StatusCode);

        const string Answer = """
            Voilà :
            ```json
            { "id": "brigands", "language": "fr", "world": "sunreach-lands", "title": "Les brigands du val", "summary": "Des brigands.",
              "start": "nowhere", "adventures": ["willowford-shrine"] }
            ```
            """;
        var rejected = await Read<ContentImportDto>(await _client.PostAsJsonAsync($"{Content}/import", new ContentImportRequest(Answer, Language: "fr")));
        Assert.Equal(("campaign", false), (rejected.Kind, rejected.Valid));
        Assert.Contains(rejected.Errors, e => e.Contains("unknown starting place \"nowhere\""));
        Assert.StartsWith("Le moteur du jeu a refusé ce fichier.", rejected.Correction);
        var notSaved = await Read<ContentImportDto>(await _client.PostAsJsonAsync(Content, new ContentImportRequest(Answer, Language: "fr")));
        Assert.False(notSaved.Saved);

        var fixedAnswer = Answer.Replace("nowhere", "willowford");
        var saved = await Read<ContentImportDto>(await _client.PostAsJsonAsync(Content, new ContentImportRequest(fixedAnswer, Language: "fr")));
        Assert.True(saved.Saved);
        Assert.Equal("monde « sunreach-lands », niveau 1, 1 aventures, 0 lieux et 0 PNJ propres", saved.Summary);
        var mine = await _client.GetFromJsonAsync<PlayerContentListDto>(Content);
        Assert.Equal(new PlayerContentDto("campaign", "brigands", "Les brigands du val", "fr"), Assert.Single(mine!.Items));

        // The form editor: the schema, the file, then a change checked with its list of changes.
        var schema = await _client.GetFromJsonAsync<System.Text.Json.Nodes.JsonObject>($"{Content}/schema/campaign");
        Assert.Equal("string", schema!["properties"]!["title"]!["type"]!.GetValue<string>());
        var file = await _client.GetFromJsonAsync<ContentFileDto>($"{Content}/campaign/brigands");
        Assert.Equal(("brigands", "fr"), (file!.Id, file.Language));
        Assert.Contains("\"title\": \"Les brigands du val\"", file.Json);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{Content}/world/sunreach-lands")).StatusCode); // not the player's
        var edited = await Read<ContentImportDto>(await _client.PostAsJsonAsync($"{Content}/import",
            new ContentImportRequest(file.Json.Replace("Les brigands du val", "Les brigands du Val"), "campaign", "fr")));
        Assert.Equal(["Champs modifiés : title"], edited.Changes);
        Assert.Contains((await _client.GetFromJsonAsync<List<CampaignSummaryDto>>("api/systems/srd-5.2.1/campaigns"))!, c => c.Id == "brigands");

        // The author model writes it: the first answer is corrected, nothing is saved yet.
        _models.Answers.Enqueue(Answer.Replace("brigands", "contrebandiers"));
        _models.Answers.Enqueue(fixedAnswer.Replace("brigands", "contrebandiers"));
        var generated = await Read<ContentGenerationDto>(await _client.PostAsJsonAsync($"{Content}/generate",
            new AuthoringPromptRequest("campaign", "fr", "Des contrebandiers", "sunreach-lands")));
        Assert.Equal((2, true, "contrebandiers", false), (generated.Attempts, generated.Import.Valid, generated.Import.Id, generated.Import.Saved));
        Assert.Contains("\"contrebandiers\"", generated.Text);
        Assert.Single((await _client.GetFromJsonAsync<PlayerContentListDto>(Content))!.Items);
        _models.Answers.Clear();
        Assert.Equal(HttpStatusCode.BadGateway, (await _client.PostAsJsonAsync($"{Content}/generate", new AuthoringPromptRequest("world", "fr"))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"{Content}/campaign/brigands")).StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<PlayerContentListDto>(Content))!.Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.DeleteAsync($"{Content}/world/sunreach-lands")).StatusCode);
    }

    [Fact]
    public async Task AnExistingAdventure_IsAddedToACampaign()
    {
        const string System = "api/systems/srd-5.2.1";
        var campaigns = (await _client.GetFromJsonAsync<List<CampaignSummaryDto>>($"{System}/campaigns"))!;
        var shipped = campaigns.First(c => c.WorldId == "sunreach-lands");
        Assert.Equal(shipped.Adventures.Count, shipped.AdventureIds.Count);
        var added = (await _client.GetFromJsonAsync<List<AdventureSummaryDto>>($"{System}/adventures"))!
            .First(a => (a.WorldId is null || a.WorldId == shipped.WorldId) && !shipped.AdventureIds.Contains(a.Id));

        var copy = await Read<ContentRefDto>(await _client.PostAsJsonAsync($"{System}/content/campaigns/{shipped.Id}/adventures?lang=fr", new CampaignAdventureRequest(added.Id)));

        Assert.EndsWith("(ma version)", copy.Title);
        var mine = (await _client.GetFromJsonAsync<List<CampaignSummaryDto>>($"{System}/campaigns"))!.Single(c => c.Id == copy.Id);
        Assert.Equal([.. shipped.AdventureIds, added.Id], mine.AdventureIds);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _client.PostAsJsonAsync($"{System}/content/campaigns/{copy.Id}/adventures", new CampaignAdventureRequest(added.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"{System}/content/campaign/{copy.Id}")).StatusCode);
    }

    [Fact]
    public async Task Content_ExportedAsAFile_IsImportedBack()
    {
        const string Content = "api/systems/srd-5.2.1/content";
        const string Campaign = """
            { "id": "brigands", "language": "fr", "version": "1.2", "world": "sunreach-lands", "worldVersion": "0.9", "title": "Les brigands du val",
              "summary": "Des brigands.", "adventures": ["willowford-shrine"] }
            """;
        var saved = await Read<ContentImportDto>(await _client.PostAsJsonAsync(Content, new ContentImportRequest(Campaign, Language: "fr")));
        Assert.True(saved.Saved);
        // Written for version 0.9 of the shipped world (1.0): a warning only.
        Assert.Contains("version 0.9", Assert.Single(saved.Warnings!));
        var listed = Assert.Single((await _client.GetFromJsonAsync<PlayerContentListDto>(Content))!.Items);
        Assert.Equal(("1.2", false), (listed.Version, listed.OwnWorld));
        var view = await _client.GetFromJsonAsync<CampaignDetailDto>("api/systems/srd-5.2.1/campaigns/brigands");
        Assert.Equal(("1.2", "0.9"), (view!.Version, view.WorldVersion));
        Assert.NotNull(view.WorldVersionWarning);

        // Export: a file to download, without the world (the game's, every player has it).
        var export = await _client.GetAsync($"{Content}/export/campaign/brigands?world=true");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        Assert.Equal("brigands-v1.2.json", export.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var file = await export.Content.ReadAsStringAsync();
        var package = System.Text.Json.Nodes.JsonNode.Parse(file)!;
        Assert.Equal("srd-5.2.1", (string?)package["system"]);
        Assert.Empty(package["worlds"]!.AsArray());
        Assert.Empty(package["adventures"]!.AsArray()); // the game's own adventure is not copied
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{Content}/export/world/sunreach-lands")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync($"{Content}/export")).StatusCode);

        // Import: checked first (nothing saved), then saved.
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"{Content}/campaign/brigands")).StatusCode);
        var check = await Read<ContentPackageImportDto>(await _client.PostAsJsonAsync($"{Content}/package/import", new ContentPackageRequest(file)));
        Assert.Equal((true, false), (check.Valid, check.Saved));
        Assert.Equal("brigands", Assert.Single(check.Items).Id);
        Assert.Empty((await _client.GetFromJsonAsync<PlayerContentListDto>(Content))!.Items);
        var imported = await Read<ContentPackageImportDto>(await _client.PostAsJsonAsync($"{Content}/package", new ContentPackageRequest(file)));
        Assert.True(imported.Saved);
        Assert.Single((await _client.GetFromJsonAsync<PlayerContentListDto>(Content))!.Items);

        var otherSystem = await Read<ContentPackageImportDto>(await _client.PostAsJsonAsync($"{Content}/package/import",
            new ContentPackageRequest(file.Replace("srd-5.2.1", "other-system"), "en")));
        Assert.Equal((false, "Ce fichier est pour le système de règles « other-system », pas « srd-5.2.1 »."), (otherSystem.Valid, Assert.Single(otherSystem.Errors)));
    }

    [Fact]
    public async Task ModelErrors_LeaveTheSaveUntouched()
    {
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin")));

        var failed = await _client.PostAsync($"{Games}/{created.Id}/start", null);
        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.StartsWith("Modèle injoignable (test).", (await failed.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);

        var state = await Read<GameStateDto>(await _client.GetAsync($"{Games}/{created.Id}"));
        Assert.False(state.IsStarted);
        Assert.Empty(state.History);
    }

    [Fact]
    public async Task TheHub_StreamsTheNarrationThenReturnsTheTurn()
    {
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin")));
        var cookie = await TestAccounts.SessionCookieAsync(_factory);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(_client.BaseAddress!, "hubs/game"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = cookie;
            })
            .Build();
        var deltas = new List<string>();
        var outputs = new List<GameOutputDto>();
        hub.On<string>("NarrationDelta", deltas.Add);
        hub.On<GameOutputDto>("Output", outputs.Add);
        await hub.StartAsync();

        _models.Answers.Enqueue("""{ "narration": "Un pont de pierre enjambe le fleuve.", "actions": [ { "type": "change_location", "location": "Pont", "description": "Un vieux pont." } ] }""");
        var turn = await hub.InvokeAsync<GameTurnResponse>("Start", "srd-5.2.1", created.Id, "fr");

        Assert.True(deltas.Count > 1);
        Assert.Equal("Un pont de pierre enjambe le fleuve.", string.Concat(deltas));
        Assert.Equal(turn.Outputs, outputs);
        Assert.True(turn.State.IsStarted);

        // Errors come back in the requested language.
        var error = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync<GameTurnResponse>("Input", "srd-5.2.1", created.Id, "Bonjour", "en"));
        Assert.Contains("Model unreachable (test).", error.Message);
        Assert.EndsWith("The game did not change: send your last action again.", error.Message);
    }

    /// <summary>The play page interrupts the GM by closing its hub connection: the turn is cancelled, then the connection serves again.</summary>
    [Fact]
    public async Task ClosingTheHub_InterruptsTheTurn_AndTheConnectionIsReopened()
    {
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin")));
        var cookie = await TestAccounts.SessionCookieAsync(_factory);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(_client.BaseAddress!, "hubs/game"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = cookie;
            })
            .Build();
        await hub.StartAsync();
        var limit = TimeSpan.FromSeconds(30);
        _models.Stuck = new(TaskCreationOptions.RunContinuationsAsynchronously);

        var turn = hub.InvokeAsync<GameTurnResponse>("Start", "srd-5.2.1", created.Id, "fr");
        await _models.Stuck.Task.WaitAsync(limit);
        await hub.StopAsync().WaitAsync(limit);
        await Assert.ThrowsAnyAsync<Exception>(() => turn.WaitAsync(limit));

        // The game's lock is free again: the turn really ended, and changed nothing.
        var state = await Read<GameStateDto>(await _client.GetAsync($"{Games}/{created.Id}").WaitAsync(limit));
        Assert.False(state.IsStarted);

        _models.Stuck = null;
        _models.Answers.Enqueue("""{ "narration": "Un pont.", "actions": [] }""");
        await hub.StartAsync().WaitAsync(limit);
        Assert.True((await hub.InvokeAsync<GameTurnResponse>("Start", "srd-5.2.1", created.Id, "fr").WaitAsync(limit)).State.IsStarted);
    }

    /// <summary>The web interface's turns (<see cref="GameTurnClient"/>), through the hub or, when it cannot be reached, the API.</summary>
    private async Task<(OpenGame Game, List<string> Shown)> OpenInTheInterfaceAsync(Uri hub)
    {
        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin")));
        var cookie = await TestAccounts.SessionCookieAsync(_factory);
        var language = new UiLanguage(_client);
        var api = new ApiClient(_client, language);
        var client = new GameTurnClient(api, language, hub, connection: options =>
        {
            if (hub.IsLoopback && hub.Port == 1)
                return;
            options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
            options.Transports = HttpTransportType.LongPolling;
            options.Headers["Cookie"] = cookie;
        });
        var game = new OpenGames(api, language, client, new RunningTurns()).Open("srd-5.2.1", created.Id);
        var shown = new List<string>();
        game.Turn.Changed += () => shown.Add(game.Turn.Narration);
        return (game, shown);
    }

    [Fact]
    public async Task TheInterface_PlaysThroughTheHub_AndOpensItAgainAfterAnInterruption()
    {
        var limit = TimeSpan.FromSeconds(30);
        var (game, shown) = await OpenInTheInterfaceAsync(new Uri(_client.BaseAddress!, "hubs/game"));
        _models.Answers.Enqueue("""{ "narration": "Un pont de pierre enjambe le fleuve.", "actions": [] }""");
        await game.LoadAsync().WaitAsync(limit);
        Assert.Null(game.Error);
        Assert.Equal(1, game.Revision);
        Assert.Contains(shown, text => text.StartsWith("Un pont de", StringComparison.Ordinal) && !text.EndsWith("fleuve.", StringComparison.Ordinal));

        // The server's message, without what SignalR writes before it.
        await game.SendAsync("Hello").WaitAsync(limit);
        Assert.StartsWith("Model unreachable (test).", game.Error);
        Assert.Equal("Hello", game.Draft);

        _models.Stuck = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var turn = game.SendAsync("Hello");
        await _models.Stuck.Task.WaitAsync(limit);
        game.Interrupt();
        await turn.WaitAsync(limit);
        Assert.StartsWith("GM interrupted", game.Error);
        Assert.Equal(("Hello", 1), (game.Draft, game.Revision));

        // Streamed again: the connection closed by the interruption is open again.
        _models.Stuck = null;
        shown.Clear();
        _models.Answers.Enqueue("""{ "narration": "Le passeur vous salue de loin.", "actions": [] }""");
        await game.SendAsync("Hello").WaitAsync(limit);
        Assert.Equal((null, 3), (game.Error, game.Revision));
        Assert.Contains("Le passeur v", string.Concat(shown), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheInterface_PlaysThroughTheApi_WhenTheHubCannotBeReached()
    {
        var (game, shown) = await OpenInTheInterfaceAsync(new Uri("http://127.0.0.1:1/hubs/game"));
        _models.Answers.Enqueue("""{ "narration": "Un pont de pierre enjambe le fleuve.", "actions": [] }""");
        await game.LoadAsync().WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal((null, 1), (game.Error, game.Revision));
        Assert.Empty(shown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheInterface_SetsOutFromTheMap(bool throughHub)
    {
        var limit = TimeSpan.FromSeconds(30);
        var (game, _) = await OpenInTheInterfaceAsync(throughHub ? new Uri(_client.BaseAddress!, "hubs/game") : new Uri("http://127.0.0.1:1/hubs/game"));
        _models.Answers.Enqueue("""
            { "narration": "Millby.", "actions": [
              { "type": "change_location", "location": "Millby", "description": "A town.", "light": "unchanged" },
              { "type": "create_location", "name": "Fog Tower", "description": "Tall.", "inside": "", "near": "Millby", "travel": "ten minutes" } ] }
            """);
        await game.LoadAsync().WaitAsync(limit);
        Assert.Null(game.Error);
        var map = (await _client.GetFromJsonAsync<WorldMapDto>($"{Games}/{game.Id}/map"))!;
        var tower = map.Places.Single(p => p.Name == "Fog Tower");
        Assert.Equal("10 min", tower.Journeys[0].Duration);

        _models.Answers.Enqueue("""{ "narration": "You walk.", "actions": [ { "type": "travel", "to": "Fog Tower", "pace": "normal pace" } ] }""");
        await game.TravelAsync(tower.Journeys[0].Id, "I travel to Fog Tower.").WaitAsync(limit);

        Assert.Equal((null, "Fog Tower"), (game.Error, game.State!.Location));
        // In the game's language, whatever the interface's.
        Assert.Equal("Je me rends à Fog Tower.", game.State.History.Last(o => o.Kind == "player").Text);
    }

    [Fact]
    public async Task ACharacter_IsCreatedThroughTheApi()
    {
        const string characters = "api/systems/srd-5.2.1/characters";
        var answers = new List<IReadOnlyList<string>>();
        for (int i = 0; i < 60; i++)
        {
            var step = await Read<CreationStepDto>(await _client.PostAsJsonAsync($"{characters}/creation", new CreationRequest(answers)));
            Assert.Null(step.Error);
            if (step.Question is not { } question)
                break;
            if (i == 0)
                Assert.Equal(("Identité", "text"), (question.Section, question.Kind));
            answers.Add(question.Kind switch
            {
                "text" => ["Ysolde"],
                "assign" => question.Options.Take(question.Values.Count).Select(o => o.Id).ToList(),
                // Species, background and class chosen so that the first options never conflict.
                _ => question.Section is "Espèce" ? ["human"] : question.Options.Take(question.Count).Select(o => o.Id).ToList(),
            });
        }

        var created = await Read<CharacterSummaryDto>(await _client.PostAsJsonAsync(characters, new CreationRequest(answers)));
        Assert.Equal("ysolde", created.Id);
        Assert.Contains(await _client.GetFromJsonAsync<List<CharacterSummaryDto>>(characters) ?? [], c => c.Name == "Ysolde");

        var incomplete = await _client.PostAsJsonAsync(characters, new CreationRequest([["Ysolde"]]));
        Assert.Equal(HttpStatusCode.BadRequest, incomplete.StatusCode);

        // The library: its sheet, the choices it was made with, another name.
        var detail = (await _client.GetFromJsonAsync<CharacterDetailDto>($"{characters}/ysolde"))!;
        Assert.True(detail is { Name: "Ysolde", Pregenerated: false, CanRecreate: true });
        Assert.Equal(answers, detail.Answers!);
        var renamed = await Read<CharacterDetailDto>(await _client.PostAsJsonAsync($"{characters}/ysolde/name", new CharacterNameRequest(" Ysolde la Rousse ")));
        Assert.Equal(("ysolde", "Ysolde la Rousse", "Ysolde la Rousse"), (renamed.Id, renamed.Name, renamed.Answers![0][0]));
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync($"{characters}/ysolde/name", new CharacterNameRequest(" "))).StatusCode);

        // A pregenerated character is only looked at; what does not exist is an error.
        Assert.True((await _client.GetFromJsonAsync<CharacterDetailDto>($"{characters}/pregen-korga"))! is { Pregenerated: true, CanRecreate: false, Answers: null });
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.DeleteAsync($"{characters}/pregen-korga")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{characters}/nobody")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"{characters}/ysolde")).StatusCode);
        Assert.DoesNotContain(await _client.GetFromJsonAsync<List<CharacterSummaryDto>>(characters) ?? [], c => c.Id == "ysolde");
        Assert.Empty(_system.List("character-answers"));
    }

    [Theory]
    [InlineData("..%2F..%2Fsecret")]
    [InlineData("Thorin")]
    [InlineData("a.b")]
    public async Task InvalidGameIds_AreRejected(string id)
    {
        var response = await _client.GetAsync($"{Games}/{id}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UnknownSystemsAndCharacters_GiveAnError()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync("api/systems/nope/games")).StatusCode);
        var response = await _client.PostAsJsonAsync(Games, new NewGameRequest("gandalf"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("gandalf", (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    /// <summary>Makes every request come from <paramref name="address"/> (the test server sets no client address).</summary>
    private sealed class ClientAddress(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private HttpClient ClientFrom(IPAddress address)
    {
        var client = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new ClientAddress(address)))).CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
        TestAccounts.SignInAsync(client).GetAwaiter().GetResult();
        return client;
    }

    [Fact]
    public async Task Administration_DoesNotExistForRemoteClients_EvenSignedOut()
    {
        using var anonymous = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter>(new ClientAddress(IPAddress.Parse("203.0.113.5"))))).CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("api/admin/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await anonymous.GetAsync("api/llm/settings")).StatusCode);
        // On the server's machine, an account is still required.
        using var local = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await local.GetAsync("api/admin/settings")).StatusCode);
    }

    [Fact]
    public async Task Administration_DoesNotExistForRemoteClients()
    {
        using var remote = ClientFrom(IPAddress.Parse("203.0.113.5"));
        Assert.Equal(HttpStatusCode.NotFound, (await remote.GetAsync("api/admin/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await remote.PostAsJsonAsync("api/admin/settings", new AdminSettingsDto(true))).StatusCode);

        // A local reverse proxy forwarding a remote client does not make it local.
        using var local = ClientFrom(IPAddress.Loopback);
        var forwarded = new HttpRequestMessage(HttpMethod.Get, "api/admin/settings");
        forwarded.Headers.Add("X-Forwarded-For", "203.0.113.5");
        Assert.Equal(HttpStatusCode.NotFound, (await local.SendAsync(forwarded)).StatusCode);
        Assert.False((await Read<AdminSettingsDto>(await local.GetAsync("api/admin/settings"))).ShowLlmTrace);
    }

    [Fact]
    public async Task LlmTrace_ShowsPromptsRawAnswersAndCorrections_OnceTurnedOn()
    {
        using var local = ClientFrom(IPAddress.Loopback);
        var created = await Read<GameStateDto>(await local.PostAsJsonAsync(Games, new NewGameRequest("thorin", Premise: "Un pont.")));
        string trace = $"api/admin/systems/srd-5.2.1/games/{created.Id}/llm-trace";

        // Off: nothing recorded.
        _models.Answers.Enqueue("""{ "narration": "Un pont de pierre.", "actions": [] }""");
        await Read<GameTurnResponse>(await local.PostAsync($"{Games}/{created.Id}/start", null));
        Assert.Empty(await Read<List<LlmTraceTurnDto>>(await local.GetAsync(trace)));

        Assert.True((await Read<AdminSettingsDto>(await local.PostAsJsonAsync("api/admin/settings", new AdminSettingsDto(true)))).ShowLlmTrace);
        _models.Answers.Enqueue("pas du JSON");
        _models.Answers.Enqueue("""{ "narration": "Vous avancez.", "actions": [] }""");
        await Read<GameTurnResponse>(await local.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("J’avance.")));

        var turn = Assert.Single(await Read<List<LlmTraceTurnDto>>(await local.GetAsync(trace)));
        Assert.Equal(("input", "J’avance."), (turn.Kind, turn.Input));
        // The answer, its correction, then what the player attempts, sorted for the checks of the valid answer (Game:ReadIntents).
        Assert.Equal(["gm_response", "gm_response", "player_intents"], turn.Calls.Select(c => c.Schema));
        var (call, correction) = (turn.Calls[0], turn.Calls[1]);
        Assert.False(turn.Calls[2].Correction);
        Assert.False(call.Correction);
        Assert.Equal("system", call.Messages[0].Role);
        Assert.Contains(call.Messages, m => m.Role == "user" && m.Content.Contains("J’avance."));
        Assert.Equal("pas du JSON", call.Response);
        // The correction only shows what the engine added: its errors.
        Assert.True(correction.Correction);
        Assert.Equal("user", Assert.Single(correction.Messages).Role);
        Assert.Equal("""{ "narration": "Vous avancez.", "actions": [] }""", correction.Response);

        // A failed model call is recorded with its error.
        await local.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("Je saute."));
        var failed = (await Read<List<LlmTraceTurnDto>>(await local.GetAsync(trace)))[^1];
        Assert.Equal("Je saute.", failed.Input);
        Assert.Equal("Modèle injoignable (test).", failed.Calls[0].Error);
        Assert.NotNull(failed.Error);

        // Remote clients cannot read it.
        using var remote = ClientFrom(IPAddress.Parse("203.0.113.5"));
        Assert.Equal(HttpStatusCode.NotFound, (await remote.GetAsync(trace)).StatusCode);
    }
}
