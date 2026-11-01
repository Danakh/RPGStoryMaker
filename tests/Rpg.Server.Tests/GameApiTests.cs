using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;

namespace Rpg.Server.Tests;

/// <summary>The game API end to end, with a scripted GM and a temporary saves directory.</summary>
public sealed class GameApiTests : IDisposable
{
    private const string Games = "api/systems/srd-5.2.1/games";
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-server-tests-" + Guid.NewGuid().ToString("N"));
    private readonly ScriptedModels _models = new();
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public GameApiTests()
    {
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
        new CharacterRepository(Path.Combine(_saves, "srd-5.2.1"))
            .Save(CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, catalog, "A", "A"), catalog));

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Saves", _saves);
            builder.ConfigureServices(services => services.Replace(ServiceDescriptor.Singleton<IGameMasterModels>(_models)));
        });
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    /// <summary>A GM answering from a shared queue of recorded answers; an empty queue fails like a server that is down.</summary>
    private sealed class ScriptedModels : IGameMasterModels, ILlmProvider
    {
        public Queue<string> Answers { get; } = new();

        public ILlmProvider GameMaster() => this;

        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default) =>
            Answers.TryDequeue(out var answer)
                ? Task.FromResult(new LlmResponse(answer, "stop", null))
                : throw new LlmException("Modèle injoignable (test).", "Model unreachable (test).");

        public IAsyncEnumerable<string> StreamAsync(LlmRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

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

        _models.Answers.Enqueue("""{ "narration": "Vous traversez.", "actions": [] }""");
        var roll = await Read<GameTurnResponse>(await _client.PostAsync($"{Games}/{created.Id}/roll", null));
        Assert.Contains(roll.Outputs, o => o.Kind == "roll" && o.Text.StartsWith("Test de Force (Athlétisme)"));
        Assert.Empty(roll.State.PendingRolls);

        // Reloading the game shows the whole story; texts in the request's language.
        var english = new HttpRequestMessage(HttpMethod.Get, $"{Games}/{created.Id}");
        english.Headers.AcceptLanguage.ParseAdd("en");
        var state = await Read<GameStateDto>(await _client.SendAsync(english));
        Assert.Equal(["narration", "note", "player", "narration", "roll", "narration"], state.History.Select(o => o.Kind));
        Assert.StartsWith("Strength (Athletics) check", state.History[4].Text);
        Assert.Contains("Thorin — Dwarf, level 1 Fighter", state.Character);

        var game = Assert.Single((await _client.GetFromJsonAsync<List<GameSummaryDto>>(Games))!);
        Assert.Equal((created.Id, 1, "Pont"), (game.Id, game.Turn, game.Location));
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
}
