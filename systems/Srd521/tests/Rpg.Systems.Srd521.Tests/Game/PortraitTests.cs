using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Game.Images;
using Rpg.Game.Storage;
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

    [Fact]
    public void EveryMonster_HasItsPicture_AndNoPictureIsWithoutItsMonster()
    {
        var pictures = Srd521GameRules.Instance.Pictures;
        var shown = Rpg.Systems.Srd521.Content.ContentLoader.LoadSrd().Monsters.Keys.Select(id => (Id: id, Picture: pictures.Creature(id))).ToList();
        Assert.All(shown, m => Assert.True(m.Picture is not null, m.Id));
        Assert.Equal(pictures.Files.Where(f => f.StartsWith("monsters/", StringComparison.Ordinal)).Order(StringComparer.Ordinal),
            shown.Select(m => m.Picture!["_content/Rpg.Systems.Srd521/portraits/".Length..]).Distinct().Order(StringComparer.Ordinal));
        // What a spell summons at each level is of one kind.
        Assert.Equal(pictures.Creature("draconic-spirit-5"), pictures.Creature("draconic-spirit-9"));
    }

    [Fact]
    public async Task ACharacterOfTheContent_HasTheirShippedPortraitInTheirGames_OnceThePlayerKnowsThem()
    {
        var backend = new DemoBackend([Srd521GameRules.Instance], new RuleSystemRegistry().Register(Srd521System.Instance));
        var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://example.github.io/soroto/") };
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        var content = await Read<ContentPortraitsDto>(await client.GetAsync($"api/systems/{System}/content/adventure/willowford-shrine/portraits"));
        Assert.False(content.Own);
        Assert.Contains(content.People, p => p is { Id: "bertha", Name: "Bertha Miller", Drawn: true });
        Assert.All(content.People, p => Assert.True(p.Drawn, p.Id));
        const string Address = "_content/Rpg.Systems.Srd521/portraits/npcs/willowford-shrine/bertha.webp";
        var adventure = await Read<AdventureDetailDto>(await client.GetAsync($"api/systems/{System}/adventures/willowford-shrine?spoilers=true"));
        Assert.Equal(new PortraitRefDto(Address), adventure.Npcs.Single(n => n.Id == "bertha").Portrait);

        var games = $"api/systems/{System}/games";
        var game = await Read<GameStateDto>(await client.PostAsJsonAsync(games, new NewGameRequest("pregen-thorin", AdventureId: "willowford-shrine")));
        // Nobody met yet: their portraits would tell who is to come.
        Assert.Empty((await Read<GamePortraitsDto>(await client.GetAsync($"{games}/{game.Id}/portraits"))).Npcs);
        var store = backend.Store(System);
        var save = global::System.Text.Json.Nodes.JsonNode.Parse(store.Read(Collections.Games, game.Id)!)!;
        var npcs = save["world"]!["npcs"]!.AsArray();
        var teodor = npcs.Single(n => n!["sourceId"]?.GetValue<string>() == "teodor-brack")!;
        var npc = teodor["id"]!.GetValue<string>();
        Assert.Equal(HttpStatusCode.NoContent, (await client.GetAsync($"{games}/{game.Id}/portrait?npc={npc}")).StatusCode);

        // One the world writes, met; one of the adventure, entered by name (create_npc).
        teodor["met"] = true;
        var bertha = teodor.DeepClone();
        (bertha["id"], bertha["name"]) = ("npc-bertha", "Bertha Miller");
        bertha.AsObject().Remove("sourceId");
        npcs.Add(bertha);
        store.Write(Collections.Games, game.Id, save.ToJsonString());
        client = new HttpClient(new DemoBackend([Srd521GameRules.Instance], new RuleSystemRegistry().Register(Srd521System.Instance), _ => store).Api) { BaseAddress = client.BaseAddress };
        var portraits = await Read<GamePortraitsDto>(await client.GetAsync($"{games}/{game.Id}/portraits"));
        Assert.Equal(new[] { npc, "npc-bertha" }.Order(StringComparer.Ordinal), portraits.Npcs);
        Assert.Equal("_content/Rpg.Systems.Srd521/portraits/npcs/sunreach-lands/teodor-brack.webp",
            (await Read<PortraitDto>(await client.GetAsync($"{games}/{game.Id}/portrait?npc={npc}"))).Address);
        var owner = portraits.Owners.Single(o => o.Name == "Bertha Miller");
        var portrait = await Read<PortraitDto>(await client.GetAsync($"{games}/{game.Id}/portrait?npc={owner.Npc}"));
        Assert.Equal((Address, "", Address), (portrait.Address, portrait.Data, portrait.Source));
        Assert.Contains("miller", portrait.Prompt);
        // Content shipped with the system is not the player's to change.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"api/systems/{System}/content/adventure/willowford-shrine/portraits/bertha/picture",
            new PortraitDto("image/png", Convert.ToBase64String(Png)))).StatusCode);
    }

    [Fact]
    public async Task ThePlayersContent_HasItsPortraitsDrawnTogether_OrChosen_OrAddedLater()
    {
        var network = new FakeNetwork();
        string? browser = null;
        var backend = new DemoBackend([Srd521GameRules.Instance], new RuleSystemRegistry().Register(Srd521System.Instance),
            models: new PageModels(() => browser, json => browser = json, new HttpClient(network)));
        var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://example.github.io/soroto/") };
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("en");
        await Read<PageModelsDto>(await client.PostAsJsonAsync("api/page/models", new PageModelRequest(null, "", "lmstudio", "", "qwen4")));
        const string World = """
            { "id": "fen", "language": "en", "title": "The Fen", "summary": "A wet land.", "description": "Reeds and fog.",
              "locations": [{ "id": "stilts", "name": "Stilts", "kind": "settlement", "description": "Houses on stilts." }],
              "npcs": [{ "id": "ada", "name": "Ada Reed", "description": "An eel fisher with grey braids.", "location": "stilts" },
                       { "id": "bo", "name": "Bo", "description": "A ferryman.", "location": "stilts" }] }
            """;
        var saved = await Read<ContentImportDto>(await client.PostAsJsonAsync($"api/systems/{System}/content", new ContentImportRequest(World, "world", "en")));
        Assert.True(saved.Saved, string.Join(" ", saved.Errors));

        // Without an image model, the player's own pictures.
        var url = $"api/systems/{System}/content/world/fen/portraits";
        var people = await Read<ContentPortraitsDto>(await client.GetAsync(url));
        Assert.Equal((true, false), (people.Own, people.CanDraw));
        Assert.Equal([("ada", false), ("bo", false)], people.People.Select(p => (p.Id, p.Drawn)));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{url}/stream", new { })).StatusCode);
        var mine = Convert.ToBase64String([.. Png, 7]);
        await Read<PortraitDto>(await client.PostAsJsonAsync($"{url}/ada/picture", new PortraitDto("image/png", mine)));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{url}/ada/picture", new PortraitDto("image/png", Convert.ToBase64String("<svg/>"u8)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{url}/nobody/picture", new PortraitDto("image/png", mine))).StatusCode);
        Assert.Equal(mine, (await Read<PortraitDto>(await client.GetAsync($"{url}/ada"))).Data);

        // With one, the missing portraits only, each as a line.
        await Read<ImageSetupDto>(await client.PostAsJsonAsync("api/images/model", new ImageModelRequest("sd-webui", null, "portraits-xl", Steps: 15)));
        var lines = (await (await client.PostAsJsonAsync($"{url}/stream", new { })).Content.ReadAsStringAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<ContentPortraitLineDto>(line, JsonSerializerOptions.Web)!).ToList();
        Assert.Equal(("bo", null, Convert.ToBase64String(Png)), (lines.Single().Npc, lines[0].Error, lines[0].Portrait!.Data));
        Assert.Contains("A ferryman.", network.Requests.Single(r => r.Url.EndsWith("/chat/completions", StringComparison.Ordinal)).Body);
        Assert.Equal(new PortraitRefDto(null, "world", "fen"), (await Read<WorldDetailDto>(await client.GetAsync($"api/systems/{System}/worlds/fen"))).Npcs[0].Portrait);

        // One of them drawn again, or removed.
        await Read<PortraitDto>(await client.PostAsJsonAsync($"{url}/ada", new PortraitRequest(Appearance: "a red scarf")));
        Assert.Equal(Convert.ToBase64String(Png), (await Read<PortraitDto>(await client.GetAsync($"{url}/ada"))).Data);
        await client.DeleteAsync($"{url}/bo");
        Assert.Equal([("ada", true), ("bo", false)], (await Read<ContentPortraitsDto>(await client.GetAsync(url))).People.Select(p => (p.Id, p.Drawn)));

        // They go with the content.
        await client.DeleteAsync($"api/systems/{System}/content/world/fen");
        Assert.Empty(backend.Images(System).List(PortraitStore.Collection));
    }
}
