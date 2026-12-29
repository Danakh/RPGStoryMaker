using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Game.Images;
using Rpg.Hosting;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Systems.Srd521.Tests.Game;

/// <summary>
/// Portraits in Soroto in the browser: an image model set up in the page (a fake Stable Diffusion web UI), the author (a fake LM
/// Studio) writing the prompt, the chat model unloaded while drawing then loaded again; the hero's portrait drawn during the
/// creation, kept with the character, copied into its games; the pictures kept apart from the saves.
/// </summary>
public class PortraitTests
{
    private const string System = "srd-5.2.1";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9];

    private sealed class FakeNetwork : HttpMessageHandler
    {
        public List<(string Url, string Body)> Requests { get; } = [];
        public bool Loaded { get; private set; } = true;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Requests)
                Requests.Add((url.ToString(), body));
            object? answer = (url.Port, url.AbsolutePath) switch
            {
                (1234, "/v1/models") => new { data = new[] { new { id = "qwen4" } } },
                (1234, "/v1/chat/completions") => new { choices = new[] { new { message = new { role = "assistant", content = "dwarf adventurer, braided beard, travel cloak" }, finish_reason = "stop" } } },
                (1234, "/api/v1/models") => new { models = new[] { new { type = "llm", key = "qwen4", loaded_instances = Loaded ? new[] { new { id = "qwen4", config = new { context_length = 16384 } } } : [] } } },
                (1234, "/api/v1/models/unload") => Set(false),
                (1234, "/api/v1/models/load") => Set(true),
                (7860, "/sdapi/v1/sd-models") => new[] { new { title = "portraits-xl", model_name = "portraits-xl" } },
                (7860, "/sdapi/v1/txt2img") => new { images = new[] { Convert.ToBase64String(Png) } },
                _ => null,
            };
            return answer is null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(answer), Encoding.UTF8, "application/json") };
        }

        private object Set(bool loaded)
        {
            Loaded = loaded;
            return new { status = "ok" };
        }
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    /// <summary>Answers every question of the creation with its first possibilities until the character is complete.</summary>
    private static async Task<List<IReadOnlyList<string>>> CreateAsync(HttpClient client)
    {
        var answers = new List<IReadOnlyList<string>>();
        for (int i = 0; i < 80; i++)
        {
            var step = await Read<CreationStepDto>(await client.PostAsJsonAsync($"api/systems/{System}/characters/creation", new CreationRequest(answers)));
            Assert.Null(step.Error);
            if (step.Question is not { } question)
                return answers;
            var options = question.Options.Select(o => o.Id).ToList();
            answers.Add(question.Kind switch
            {
                "text" => ["Ayla"],
                "choice" => [options.FirstOrDefault(o => o.StartsWith("roll:", StringComparison.Ordinal)) ?? options[0]],
                "multichoice" => [.. options.Take(question.Count)],
                "assign" => [.. options.Take(question.Values.Count)],
                _ => [.. options.Select(_ => question.Minimum.ToString(global::System.Globalization.CultureInfo.InvariantCulture))],
            });
        }
        throw new InvalidOperationException("The creation never ended.");
    }

    [Fact]
    public async Task TheHerosPortrait_IsDrawnDuringTheCreation_AndFollowsItIntoItsGames()
    {
        var network = new FakeNetwork();
        string? browser = null;
        var backend = new DemoBackend([Srd521GameRules.Instance], new RuleSystemRegistry().Register(Srd521System.Instance),
            models: new PageModels(() => browser, json => browser = json, new HttpClient(network)));
        var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://example.github.io/soroto/") };
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        await Read<PageModelsDto>(await client.PostAsJsonAsync("api/page/models", new PageModelRequest(null, "", "lmstudio", "", "qwen4")));

        // Without an image model, nothing is drawn and the player is sent to the LLM page.
        Assert.Null((await client.GetFromJsonAsync<ModelsDto>("api/models"))!.Images);
        var refused = await client.PostAsJsonAsync($"api/systems/{System}/characters/creation/portrait", new CreationPortraitRequest([["Ayla"]]));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("LLM", (await refused.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);

        var setup = await Read<ImageSetupDto>(await client.PostAsJsonAsync("api/images/model", new ImageModelRequest("sd-webui", null, "portraits-xl", Steps: 15)));
        Assert.True(setup.Model!.Ready, setup.Model.Problem);
        Assert.Equal((512, 640, 15), (setup.Model.Width, setup.Model.Height, setup.Model.Steps));
        Assert.Equal("portraits-xl", (await client.GetFromJsonAsync<ModelsDto>("api/models"))!.Images?.ModelName);
        Assert.NotEmpty(setup.Recommended);

        // Drawn from the sheet so far and what the player asked; the chat model gave the card up, then came back.
        var answers = await CreateAsync(client);
        var portrait = await Read<PortraitDto>(await client.PostAsJsonAsync($"api/systems/{System}/characters/creation/portrait",
            new CreationPortraitRequest(answers, "a scar across the left eye")));
        Assert.Equal(Png, Convert.FromBase64String(portrait.Data));
        Assert.Equal("dwarf adventurer, braided beard, travel cloak", portrait.Prompt);
        var author = network.Requests.Single(r => r.Url.EndsWith("/chat/completions", StringComparison.Ordinal));
        Assert.Contains("a scar across the left eye", author.Body);
        Assert.Contains("Ayla", author.Body);
        var drawn = network.Requests.Single(r => r.Url.EndsWith("/txt2img", StringComparison.Ordinal));
        Assert.Contains("portraits-xl", drawn.Body);
        Assert.Contains(Portraits.DefaultStyle, drawn.Body);
        var order = network.Requests.Select(r => r.Url).ToList();
        Assert.True(order.FindIndex(u => u.EndsWith("/unload", StringComparison.Ordinal)) < order.FindIndex(u => u.EndsWith("/txt2img", StringComparison.Ordinal)));
        var reloaded = DateTime.UtcNow.AddSeconds(5);
        while (!network.Loaded && DateTime.UtcNow < reloaded)
            await Task.Delay(20);
        Assert.True(network.Loaded);
        Assert.Contains(network.Requests, r => r.Url.EndsWith("/api/v1/models/load", StringComparison.Ordinal) && r.Body.Contains("16384", StringComparison.Ordinal));

        // Kept with the character, apart from the saves; copied into its games, deleted with them.
        var created = await Read<CharacterSummaryDto>(await client.PostAsJsonAsync($"api/systems/{System}/characters", new CreationRequest(answers, portrait)));
        Assert.Equal(portrait.Data, (await Read<PortraitDto>(await client.GetAsync($"api/systems/{System}/characters/{created.Id}/portrait"))).Data);
        Assert.Empty(backend.Store(System).List(PortraitStore.Collection));
        Assert.Single(backend.Images(System).List(PortraitStore.Collection));

        var games = $"api/systems/{System}/games";
        var game = await Read<GameStateDto>(await client.PostAsJsonAsync(games, new NewGameRequest(created.Id, Premise: "A stone bridge.")));
        var portraits = await Read<GamePortraitsDto>(await client.GetAsync($"{games}/{game.Id}/portraits"));
        Assert.True(portraits.Hero);
        Assert.True(portraits.CanDraw);
        Assert.Empty(portraits.Npcs);
        Assert.Equal([new PortraitOwnerDto(created.Name, null)], portraits.Owners);
        Assert.Equal(portrait.Data, (await Read<PortraitDto>(await client.GetAsync($"{games}/{game.Id}/portrait"))).Data);
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync($"{games}/{game.Id}/portrait?npc=nobody")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{games}/{game.Id}/portrait", new PortraitRequest("nobody"))).StatusCode);

        // Drawn again in the game: the game's, not the character's.
        await Read<PortraitDto>(await client.PostAsJsonAsync($"{games}/{game.Id}/portrait", new PortraitRequest(Appearance: "older")));
        Assert.Equal(2, network.Requests.Count(r => r.Url.EndsWith("/txt2img", StringComparison.Ordinal)));
        Assert.Equal(2, backend.Images(System).List(PortraitStore.Collection).Count);

        await client.DeleteAsync($"{games}/{game.Id}");
        Assert.Equal([PortraitStore.Character(created.Id)], backend.Images(System).List(PortraitStore.Collection).Select(d => d.Id));

        // The browser keeps the image model; removing it stops the portraits.
        Assert.Contains("portraits-xl", browser);
        await client.DeleteAsync("api/images/model");
        Assert.Null((await client.GetFromJsonAsync<ModelsDto>("api/models"))!.Images);
    }

    [Fact]
    public async Task EachPregeneratedCharacter_HasItsPortrait_CopiedIntoItsGames_WithoutAnyImageModel()
    {
        var backend = new DemoBackend([Srd521GameRules.Instance], new RuleSystemRegistry().Register(Srd521System.Instance));
        var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://example.github.io/soroto/") };
        foreach (var sheet in Rpg.Systems.Srd521.Characters.Pregenerated.All)
        {
            var portrait = await Read<PortraitDto>(await client.GetAsync($"api/systems/{System}/characters/{sheet.Id}/portrait"));
            Assert.Equal("image/jpeg", portrait.MediaType);
        }

        var games = $"api/systems/{System}/games";
        var game = await Read<GameStateDto>(await client.PostAsJsonAsync(games, new NewGameRequest("pregen-thorin", Premise: "A stone bridge.")));
        Assert.True((await Read<GamePortraitsDto>(await client.GetAsync($"{games}/{game.Id}/portraits"))).Hero);
        Assert.Equal(Convert.ToBase64String(Rpg.Systems.Srd521.Characters.Pregenerated.Portrait("pregen-thorin")!.Bytes),
            (await Read<PortraitDto>(await client.GetAsync($"{games}/{game.Id}/portrait"))).Data);
    }
}
