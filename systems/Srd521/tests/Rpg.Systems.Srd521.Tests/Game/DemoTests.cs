using System.Net;
using System.Net.Http.Json;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Game.Storage;
using Rpg.Hosting;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// The browser demo, played outside the browser: its back end (<see cref="DemoBackend"/>: the API answered in process, the
/// walkthrough game master, documents in memory) through the same HTTP calls as the web interface, on the demo adventure
/// whose narrations are written for it. Nothing here touches a file, a process or the network.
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

    /// <summary>Plays the demo adventure with the interface's calls: the player follows the suggestions, rolls, fights automatically.</summary>
    private static async Task<(GameStateDto State, List<GameOutputDto> Outputs)> PlayAsync(HttpClient client, string character)
    {
        var games = $"api/systems/{System}/games";
        var state = await Read<GameStateDto>(await client.PostAsJsonAsync(games, new NewGameRequest(character, AdventureId: "wisp-lantern", Seed: 3)));
        var game = $"{games}/{state.Id}";
        var outputs = new List<GameOutputDto>();
        var turn = await Read<GameTurnResponse>(await client.PostAsync($"{game}/start", null));
        for (int i = 0; i < 60 && !turn.State.IsOver && turn.State.Adventure is { Completed: false }; i++)
        {
            outputs.AddRange(turn.Outputs);
            turn = turn.State switch
            {
                { PendingRolls.Count: > 0 } => await Read<GameTurnResponse>(await client.PostAsync($"{game}/roll", null)),
                { Encounter: not null } => await Read<GameTurnResponse>(await client.PostAsJsonAsync($"{game}/input", new PlayerInputRequest("auto"))),
                { Suggestions: [var next, ..] } => await Read<GameTurnResponse>(await client.PostAsJsonAsync($"{game}/input", new PlayerInputRequest(next))),
                _ => throw new InvalidOperationException("Nothing to do: " + string.Join(" / ", turn.Outputs.Select(o => o.Text))),
            };
        }
        outputs.AddRange(turn.Outputs);
        return (turn.State, outputs);
    }

    [Theory]
    [InlineData("fr", "pregen-thorin", "Fin de la démo : merci d'avoir joué")]
    [InlineData("en", "pregen-elora", "End of the demo: thank you for playing")]
    public async Task TheDemoAdventure_IsPlayedToItsEnd_WithItsWrittenNarrations(string language, string character, string ending)
    {
        var (backend, client) = Demo(language);
        var (state, outputs) = await PlayAsync(client, character);

        Assert.True(state.Adventure!.Completed, string.Join("\n", outputs.Select(o => $"[{o.Kind}] {o.Text}")));
        Assert.False(state.IsOver);
        var narrations = outputs.Where(o => o.Kind == "narration").Select(o => o.Text).ToList();
        Assert.Contains(narrations, n => n.Contains(ending, StringComparison.Ordinal));
        // Every narration is written for the demo: none of the walkthrough's placeholders.
        Assert.DoesNotContain(narrations, n => n.StartsWith("Vous tentez", StringComparison.Ordinal) || n.StartsWith("You attempt", StringComparison.Ordinal)
            || n.Contains("Le combat éclate", StringComparison.Ordinal) || n.Contains("The fight breaks out", StringComparison.Ordinal)
            || n.Contains("L'instant est décisif", StringComparison.Ordinal) || n.Contains("A decisive moment", StringComparison.Ordinal));
        // The game is kept in the demo's documents (copied to the browser's storage by the page).
        Assert.Single(backend.Store(System).List(Collections.Games));
    }

    [Fact]
    public async Task TheDemo_AnswersTheInterfacesOtherCalls()
    {
        var (backend, client) = Demo("fr");
        Assert.True((await client.GetFromJsonAsync<SessionDto>("api/auth/session"))!.SignedIn);
        Assert.True((await client.GetFromJsonAsync<ModelsDto>("api/models"))!.Available);
        Assert.Contains(await client.GetFromJsonAsync<List<RuleSystemDto>>("api/systems") ?? [], s => s.Id == System);
        Assert.Contains(await client.GetFromJsonAsync<List<AdventureSummaryDto>>($"api/systems/{System}/adventures") ?? [], a => a.Id == "wisp-lantern");
        Assert.NotEmpty(await client.GetFromJsonAsync<List<GlossaryCategoryDto>>($"api/systems/{System}/glossary") ?? []);
        var roll = await Read<DiceRollResponse>(await client.PostAsJsonAsync("api/dice/roll", new DiceRollRequest("1d20+5", Seed: 1)));
        Assert.InRange(roll.Total, 6, 25);

        // Character creation is the server's.
        var step = await Read<CreationStepDto>(await client.PostAsJsonAsync($"api/systems/{System}/characters/creation", new CreationRequest([])));
        Assert.NotNull(step.Question);

        // No model writes content, no administration, unknown routes are 404 with a message.
        var generate = await client.PostAsJsonAsync($"api/systems/{System}/content/generate", new AuthoringPromptRequest("world", "fr", "Un archipel"));
        Assert.Equal(HttpStatusCode.BadGateway, generate.StatusCode);
        Assert.Contains("chatbot", (await generate.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("api/admin/settings")).StatusCode);

        // A game deleted is gone from the documents.
        var created = await Read<GameStateDto>(await client.PostAsJsonAsync($"api/systems/{System}/games", new NewGameRequest("pregen-pip", AdventureId: "wisp-lantern")));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"api/systems/{System}/games/{created.Id}")).StatusCode);
        Assert.Empty(backend.Store(System).List(Collections.Games));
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
        var state = await Read<GameStateDto>(await client.PostAsJsonAsync(games, new NewGameRequest("pregen-thorin", AdventureId: "wisp-lantern", Seed: 3)));
        await Read<GameTurnResponse>(await client.PostAsync($"{games}/{state.Id}/start", null));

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
