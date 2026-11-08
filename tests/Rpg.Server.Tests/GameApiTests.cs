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

namespace Rpg.Server.Tests;

/// <summary>The game API end to end, with a scripted GM and a temporary saves directory.</summary>
public sealed class GameApiTests : IDisposable
{
    private const string Games = "api/systems/srd-5.2.1/games";
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-server-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ScriptedModels _models = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly AccountService _accounts;
    private readonly string _system;
    private readonly HttpClient _client;

    public GameApiTests()
    {
        _accounts = TestAccounts.Prepare(Path.Combine(_saves, "oracle.db"));
        // The default account's saves (the server keeps each account's games, characters and content apart).
        _system = AccountSaves.Directory(_saves, "srd-5.2.1", _accounts.FindByEmail(TestAccounts.Email)!.Id);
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
            builder.UseSetting("Database", Path.Combine(_saves, "oracle.db"));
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
    private sealed class ScriptedModels : IAccountModels, IGameMasterModels, ILlmProvider
    {
        public Queue<string> Answers { get; } = new();

        public IGameMasterModels For(int accountId) => this;

        public ILlmProvider GameMaster() => this;

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            Answers.TryDequeue(out var answer)
                ? Task.FromResult(new LlmResponse(answer, "stop", null))
                : throw new LlmException("Modèle injoignable (test).", "Model unreachable (test).");

        /// <summary>Streams the answer in chunks of 7 characters.</summary>
        public async IAsyncEnumerable<string> StreamAsync(LlmRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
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

    [Fact]
    public async Task AGame_IsCreatedStartedAndPlayed()
    {
        var characters = await _client.GetFromJsonAsync<List<CharacterSummaryDto>>("api/systems/srd-5.2.1/characters");
        Assert.Equal("Nain, Guerrier niveau 1", Assert.Single(characters!).Summary);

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
        Assert.Null(applied.State.PendingChoices);
        Assert.Contains("Sanctuaire", applied.State.Character);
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
    public async Task AGame_FollowsAWrittenAdventure()
    {
        var adventures = await _client.GetFromJsonAsync<List<AdventureSummaryDto>>("api/systems/srd-5.2.1/adventures?lang=en");
        var adventure = Assert.Single(adventures!, a => a.Id == "willowford-shrine");
        Assert.Equal(("The Willowford Shrine", 1, 5), (adventure.Title, adventure.Level, adventure.SceneCount));

        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", AdventureId: "willowford-shrine")));
        Assert.Equal("Le sanctuaire du Gué-aux-Saules", created.Title);
        Assert.Equal(new AdventureProgressDto("Le sanctuaire du Gué-aux-Saules", 1, 5, false), created.Adventure);

        _models.Answers.Enqueue("""{ "narration": "La pluie tombe sur le Saule Penché.", "actions": [] }""");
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
        Assert.Equal(("Willow Vale", "willow-vale"), (campaign.World, campaign.WorldId));
        Assert.Equal(["The Willowford Shrine", "The Mistmere Relics", "The Rite of the Sleeping Waters", "The Watchtower in the Hills", "The Harvest Requiem"], campaign.Adventures);

        var created = await Read<GameStateDto>(await _client.PostAsJsonAsync(Games, new NewGameRequest("thorin", CampaignId: "willow-vale-chronicles")));
        Assert.Equal("Chroniques du Val des Saules", created.Title);
        Assert.Equal("Le sanctuaire du Gué-aux-Saules", created.Adventure!.Title);
        var game = Assert.Single((await _client.GetFromJsonAsync<List<GameSummaryDto>>(Games))!);
        Assert.Equal(("Chroniques du Val des Saules", "Auberge du Saule Penché"), (game.Campaign, game.Location));

        // A world written by the player, in French only.
        Directory.CreateDirectory(Path.Combine(_system, "worlds"));
        File.WriteAllText(Path.Combine(_system, "worlds", "isle.json"), """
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
        var world = (await _client.GetFromJsonAsync<WorldDetailDto>($"{System}/worlds/willow-vale?lang=en"))!;
        Assert.Equal(("Willow Vale", false, null), (world.Title, world.Own, world.Language));
        var oak = Assert.Single(world.Locations, l => l.Id == "lightning-oak");
        Assert.Equal(("Site", "greywood", "Greywood", null), (oak.Kind, oak.Parent!.Id, oak.Parent.Title, oak.Secret));
        var roderic = Assert.Single(world.Npcs, n => n.Id == "captain-roderic");
        Assert.Equal(("Mistmere", "Guard (CR 1/8, 25 XP)", true), (roderic.Location!.Title, roderic.Creature, roderic.Alive));
        Assert.Contains(world.Campaigns, c => c.Id == "willow-vale-chronicles");
        Assert.Contains(world.Adventures, a => a.Id == "willowford-shrine");
        var secrets = (await _client.GetFromJsonAsync<WorldDetailDto>($"{System}/worlds/willow-vale?lang=fr&spoilers=true"))!;
        Assert.StartsWith("Un ancien autel de Mélisse", Assert.Single(secrets.Locations, l => l.Id == "greywood").Secret);

        var campaign = (await _client.GetFromJsonAsync<CampaignDetailDto>($"{System}/campaigns/willow-vale-chronicles?lang=en"))!;
        Assert.Equal(("willow-vale", "Willow Vale"), (campaign.World.Id, campaign.World.Title));
        Assert.Equal(["willowford-shrine", "mistmere-relics", "marsh-drowned-rite", "tour-du-guet-nord", "harvest-requiem"], campaign.Adventures.Select(a => a.Id));
        Assert.Null(campaign.Background);

        var hidden = (await _client.GetFromJsonAsync<AdventureDetailDto>($"{System}/adventures/willowford-shrine?lang=en"))!;
        Assert.Equal(("willow-vale", 0, null), (hidden.World!.Id, hidden.Scenes.Count, hidden.Hook));
        Assert.True(hidden.SceneCount > 0);
        Assert.Contains(hidden.Campaigns, c => c.Id == "willow-vale-chronicles");
        var adventure = (await _client.GetFromJsonAsync<AdventureDetailDto>($"{System}/adventures/willowford-shrine?lang=en&spoilers=true"))!;
        Assert.Equal(adventure.SceneCount, adventure.Scenes.Count);
        Assert.NotNull(adventure.Background);
        var relics = (await _client.GetFromJsonAsync<AdventureDetailDto>($"{System}/adventures/mistmere-relics?lang=en&spoilers=true"))!;
        Assert.Contains(relics.Npcs, n => n.FromWorld && n.Id == "sister-ysolde");
        Assert.Contains(adventure.Scenes, s => s.PlaceId is not null && s.PlaceName is not null);
        Assert.Contains(adventure.Scenes.SelectMany(s => s.Encounters).SelectMany(e => e.Foes), f => f.Contains(" XP)"));
        Assert.All(adventure.Scenes.SelectMany(s => s.Exits), e => Assert.NotNull(e.Scene.Title));

        // The player's content is marked as theirs; unknown ids are errors.
        Directory.CreateDirectory(Path.Combine(_system, "worlds"));
        File.WriteAllText(Path.Combine(_system, "worlds", "isle.json"), """
            { "id": "isle", "language": "fr", "title": "L'île aux brumes", "summary": "Une île.", "description": "Brumeuse.",
              "locations": [ { "id": "port", "name": "Le port", "description": "Des barques.", "secret": "Un trésor." } ] }
            """);
        var isle = (await _client.GetFromJsonAsync<WorldDetailDto>($"{System}/worlds/isle?lang=en"))!;
        Assert.Equal((true, "fr", "Le port", "Place"), (isle.Own, isle.Language, Assert.Single(isle.Locations).Name, isle.Locations[0].Kind));
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{System}/worlds/nope")).StatusCode);
    }

    [Fact]
    public async Task Content_WrittenByAChatbot_IsCheckedThenSaved()
    {
        const string Content = "api/systems/srd-5.2.1/content";
        var prompt = await Read<AuthoringPromptDto>(await _client.PostAsJsonAsync($"{Content}/prompt",
            new AuthoringPromptRequest("campaign", "fr", "Une campagne de brigands", "willow-vale", Example: false)));
        Assert.Contains("## Le monde de la campagne (\"world\": \"willow-vale\")", prompt.Prompt);
        Assert.Contains("Une campagne de brigands", prompt.Prompt);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync($"{Content}/prompt", new AuthoringPromptRequest("campaign", "fr"))).StatusCode);

        const string Answer = """
            Voilà :
            ```json
            { "id": "brigands", "language": "fr", "world": "willow-vale", "title": "Les brigands du val", "summary": "Des brigands.",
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
        Assert.Equal("monde « willow-vale », niveau 1, 1 aventures, 0 lieux et 0 PNJ propres", saved.Summary);
        var mine = await _client.GetFromJsonAsync<PlayerContentListDto>(Content);
        Assert.Equal(new PlayerContentDto("campaign", "brigands", "Les brigands du val", "fr"), Assert.Single(mine!.Items));

        // The form editor: the schema, the file, then a change checked with its list of changes.
        var schema = await _client.GetFromJsonAsync<System.Text.Json.Nodes.JsonObject>($"{Content}/schema/campaign");
        Assert.Equal("string", schema!["properties"]!["title"]!["type"]!.GetValue<string>());
        var file = await _client.GetFromJsonAsync<ContentFileDto>($"{Content}/campaign/brigands");
        Assert.Equal(("brigands", "fr"), (file!.Id, file.Language));
        Assert.Contains("\"title\": \"Les brigands du val\"", file.Json);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{Content}/world/willow-vale")).StatusCode); // not the player's
        var edited = await Read<ContentImportDto>(await _client.PostAsJsonAsync($"{Content}/import",
            new ContentImportRequest(file.Json.Replace("Les brigands du val", "Les brigands du Val"), "campaign", "fr")));
        Assert.Equal(["Champs modifiés : title"], edited.Changes);
        Assert.Contains((await _client.GetFromJsonAsync<List<CampaignSummaryDto>>("api/systems/srd-5.2.1/campaigns"))!, c => c.Id == "brigands");

        // The author model writes it: the first answer is corrected, nothing is saved yet.
        _models.Answers.Enqueue(Answer.Replace("brigands", "contrebandiers"));
        _models.Answers.Enqueue(fixedAnswer.Replace("brigands", "contrebandiers"));
        var generated = await Read<ContentGenerationDto>(await _client.PostAsJsonAsync($"{Content}/generate",
            new AuthoringPromptRequest("campaign", "fr", "Des contrebandiers", "willow-vale")));
        Assert.Equal((2, true, "contrebandiers", false), (generated.Attempts, generated.Import.Valid, generated.Import.Id, generated.Import.Saved));
        Assert.Contains("\"contrebandiers\"", generated.Text);
        Assert.Single((await _client.GetFromJsonAsync<PlayerContentListDto>(Content))!.Items);
        _models.Answers.Clear();
        Assert.Equal(HttpStatusCode.BadGateway, (await _client.PostAsJsonAsync($"{Content}/generate", new AuthoringPromptRequest("world", "fr"))).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"{Content}/campaign/brigands")).StatusCode);
        Assert.Empty((await _client.GetFromJsonAsync<PlayerContentListDto>(Content))!.Items);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.DeleteAsync($"{Content}/world/willow-vale")).StatusCode);
    }

    [Fact]
    public async Task Content_ExportedAsAFile_IsImportedBack()
    {
        const string Content = "api/systems/srd-5.2.1/content";
        const string Campaign = """
            { "id": "brigands", "language": "fr", "version": "1.2", "world": "willow-vale", "worldVersion": "0.9", "title": "Les brigands du val",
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
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{Content}/export/world/willow-vale")).StatusCode);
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
        Assert.Equal("Modèle injoignable (test).", (await failed.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);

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
        Assert.EndsWith("Model unreachable (test).", error.Message);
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
    }

    [Fact]
    public async Task TheSummarizer_UsesTheGameMastersModel_UnlessItHasItsOwn()
    {
        const string settings = "api/llm/settings";
        await Read<LlmSettingsView>(await _client.PostAsJsonAsync(settings, new LlmSettingsUpdate("http://localhost:1234/v1", "qwen3-14b", null, 300)));

        var summarizer = await _client.GetFromJsonAsync<LlmSettingsView>($"{settings}?role=summarizer");
        Assert.Equal(("qwen3-14b", true), (summarizer!.Model, summarizer.SameAsGameMaster));

        var own = await Read<LlmSettingsView>(await _client.PostAsJsonAsync($"{settings}?role=summarizer", new LlmSettingsUpdate("http://localhost:1234/v1", "qwen3-4b", null, 120)));
        Assert.Equal(("qwen3-4b", false, 120), (own.Model, own.SameAsGameMaster, own.TimeoutSeconds));
        Assert.Equal("qwen3-14b", (await _client.GetFromJsonAsync<LlmSettingsView>(settings))!.Model);
        Assert.Contains("\"Summarizer\"", File.ReadAllText(Path.Combine(_saves, "llm-settings.json")));

        var back = await Read<LlmSettingsView>(await _client.PostAsJsonAsync($"{settings}?role=summarizer", new LlmSettingsUpdate("", "", null, 0, SameAsGameMaster: true)));
        Assert.Equal(("qwen3-14b", true), (back.Model, back.SameAsGameMaster));

        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync($"{settings}?role=narrator")).StatusCode);
    }

    [Fact]
    public async Task ClaudeCodeSettings_TakeACommandInsteadOfAnUrl()
    {
        const string settings = "api/llm/settings";
        var presets = await _client.GetFromJsonAsync<List<LlmPresetDto>>("api/llm/presets");
        Assert.Contains(presets!, p => p is { Id: "claude-code", Kind: "ClaudeCode", BaseUrl: "claude" });

        var saved = await Read<LlmSettingsView>(await _client.PostAsJsonAsync(settings, new LlmSettingsUpdate("claude", "sonnet", null, 600, Kind: "ClaudeCode")));
        Assert.Equal(("claude", "sonnet", "ClaudeCode"), (saved.BaseUrl, saved.Model, saved.Kind));

        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(settings, new LlmSettingsUpdate("", "sonnet", null, 600, Kind: "ClaudeCode"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(settings, new LlmSettingsUpdate("claude", "sonnet", null, 600, Kind: "Telepathy"))).StatusCode);
        // An OpenAI-compatible server still needs an http(s) URL.
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync(settings, new LlmSettingsUpdate("claude", "qwen", null, 600))).StatusCode);
    }

    [Fact]
    public async Task ServerTestModel_OfferedOnlyWithLmStudioAndAlwaysOnTheServersMachine()
    {
        // No LM Studio with a loaded model: the preset is left out.
        var presets = await _client.GetFromJsonAsync<List<LlmPresetDto>>("api/llm/presets");
        Assert.DoesNotContain(presets!, p => p.Kind == "ServerTestModel");

        // Saved anyway (an earlier choice): the URL is the server's LM Studio whatever the form sends, no model, no key.
        var saved = await Read<LlmSettingsView>(await _client.PostAsJsonAsync("api/llm/settings",
            new LlmSettingsUpdate("http://elsewhere.example/v1", "some-model", "key", 300, Kind: "ServerTestModel")));
        Assert.Equal(("http://127.0.0.1:1/v1", "", false, "ServerTestModel"), (saved.BaseUrl, saved.Model, saved.HasApiKey, saved.Kind));

        var gm = (await _client.GetFromJsonAsync<List<LlmRoleStatusDto>>("api/llm/status"))![0];
        Assert.Equal((true, false), (gm.Configured, gm.Reachable));
        Assert.Contains(gm.Steps, s => s.Contains("LM Studio"));
    }

    [Fact]
    public async Task LlmStatus_ReportsMissingSettingsAndUnreachableServers()
    {
        const string settings = "api/llm/settings";
        await Read<LlmSettingsView>(await _client.PostAsJsonAsync(settings, new LlmSettingsUpdate("http://127.0.0.1:1/v1", "", null, 300)));
        // Nothing listens on port 1: the connection is refused at once.
        await Read<LlmSettingsView>(await _client.PostAsJsonAsync($"{settings}?role=author", new LlmSettingsUpdate("http://127.0.0.1:1/v1", "qwen3-14b", null, 300)));

        var status = await _client.GetFromJsonAsync<List<LlmRoleStatusDto>>("api/llm/status");

        Assert.NotNull(status);
        Assert.Equal(["gm", "summarizer", "author"], status.Select(s => s.Role));
        var (gm, summarizer, author) = (status[0], status[1], status[2]);
        Assert.Equal((false, false), (gm.Configured, gm.Reachable));
        Assert.NotNull(gm.Error);
        Assert.Equal((true, false, gm.Error), (summarizer.SameAsGameMaster, summarizer.Configured, summarizer.Error));
        Assert.Equal((false, true, false), (author.SameAsGameMaster, author.Configured, author.Reachable));
        Assert.NotNull(author.Error);
        // Each problem comes with the steps to fix it, for the server in use, the last one being "Retry".
        Assert.Contains(gm.Steps, s => s.Contains("Tester la connexion"));
        Assert.Contains(author.Steps, s => s.Contains("Démarrez votre serveur LLM"));
        Assert.All(status.Where(s => s.Error is not null), s => Assert.Contains("Tester la connexion", s.Steps[^1]));

        // Settings typed in the Tools page are checked without being saved.
        var draft = await Read<LlmRoleStatusDto>(await _client.PostAsJsonAsync("api/llm/status?role=gm", new LlmSettingsUpdate("http://127.0.0.1:1/v1", "qwen3-14b", null, 300)));
        Assert.Equal(("gm", true, false), (draft.Role, draft.Configured, draft.Reachable));
        Assert.Contains(draft.Steps, s => s.Contains("Démarrez votre serveur LLM"));
        Assert.Equal("", (await _client.GetFromJsonAsync<LlmSettingsView>(settings))!.Model);
        var invalid = await Read<LlmRoleStatusDto>(await _client.PostAsJsonAsync("api/llm/status?role=gm", new LlmSettingsUpdate("pas une url", "qwen3-14b", null, 300)));
        Assert.Equal((false, false), (invalid.Configured, invalid.Reachable));
        Assert.Contains("http(s)", invalid.Error);
    }

    [Fact]
    public void SettingsSavedBeforeRoles_AreReadAsTheGameMasters()
    {
        var file = Path.Combine(_saves, "legacy-llm-settings.json");
        File.WriteAllText(file, """{ "Kind": "OpenAiCompatible", "BaseUrl": "http://localhost:1234/v1", "Model": "ancien", "Timeout": "00:05:00" }""");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("LlmSettingsFile", file);
            builder.UseSetting("Database", Path.Combine(_saves, "oracle.db"));
        });
        var store = factory.Services.GetRequiredService<LlmSettingsStore>();

        Assert.Equal("ancien", store.Get(ModelRole.GameMaster).Model);
        Assert.Equal("http://127.0.0.1:1234/v1", store.Get(ModelRole.GameMaster).BaseUrl); // LM Studio in IPv4
        Assert.Equal("ancien", store.Get(ModelRole.Summarizer).Model);
        Assert.True(store.UsesGameMaster(ModelRole.Summarizer));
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
    public async Task ModelSettings_DoNotExistForRemoteClients()
    {
        using var remote = ClientFrom(IPAddress.Parse("203.0.113.5"));
        var update = new LlmSettingsUpdate("C:/Windows/System32/calc.exe", "sonnet", null, 300, Kind: "ClaudeCode");
        Assert.Equal(HttpStatusCode.NotFound, (await remote.GetAsync("api/llm/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await remote.PostAsJsonAsync("api/llm/settings?role=gm", update)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await remote.PostAsJsonAsync("api/llm/status?role=gm", update)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await remote.PostAsync("api/llm/ping", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await remote.PostAsJsonAsync("api/llm/chat", new LlmChatRequest("Bonjour"))).StatusCode);
        Assert.NotEqual("ClaudeCode", (await Read<LlmSettingsView>(await _client.GetAsync("api/llm/settings"))).Kind);

        // What the warning banner and the presets list need stays available.
        Assert.Equal(HttpStatusCode.OK, (await remote.GetAsync("api/llm/status")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await remote.GetAsync("api/llm/presets")).StatusCode);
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
        Assert.Equal(2, turn.Calls.Count);
        var (call, correction) = (turn.Calls[0], turn.Calls[1]);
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
