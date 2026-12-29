using System.Net.Http.Json;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Hosting;
using Rpg.Systems.Lih99.Game;

namespace Rpg.Systems.Lih99.Tests;

/// <summary>The calls of the web interface for this system, answered in process (<see cref="DemoBackend"/>), without a model.</summary>
public class WebInterfaceTests
{
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public async Task ACharacterIsCreated_ThenAGameStarts(string language)
    {
        var backend = new DemoBackend([Lih99GameRules.Instance], new RuleSystemRegistry().Register(Lih99System.Instance));
        using var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://demo.example/") };
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        const string api = "api/systems/lih99";
        async Task<TResult> Post<TResult>(string path, object body)
        {
            var response = await client.PostAsJsonAsync($"{api}/{path}", body);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<TResult>())!;
        }

        IReadOnlyList<IReadOnlyList<string>> answers = [["Anna"], ["native"], ["catkin"], ["1", "1", "1", "0", "0", "0"], ["explorer"], ["commerce"]];
        Assert.Null((await Post<CreationStepDto>("characters/creation", new CreationRequest(answers))).Question);
        var hero = await Post<CharacterSummaryDto>("characters", new CreationRequest(answers));

        var game = await Post<GameStateDto>("games", new NewGameRequest(hero.Id, Language: language, AdventureId: "the-well-of-threewells"));
        Assert.NotNull(game.Sheet);
        var everything = System.Text.Json.JsonSerializer.Serialize(game);
        // A text shown in both languages at once means a language was not chosen.
        Assert.DoesNotContain("Attributs | Attributes", everything);
        Assert.Contains(language == "fr" ? "Attributs" : "Attributes", everything);
        Assert.NotEmpty(await client.GetFromJsonAsync<List<AdventureSummaryDto>>($"{api}/adventures") ?? []);
    }

    [Theory]
    [InlineData("fr", "esclavage")]
    [InlineData("en", "slavery")]
    public async Task TheSystem_WarnsOfItsThemes(string language, string theme)
    {
        var backend = new DemoBackend([Lih99GameRules.Instance], new RuleSystemRegistry().Register(Lih99System.Instance));
        using var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://demo.example/") };
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        var system = Assert.Single((await client.GetFromJsonAsync<List<RuleSystemDto>>("api/systems"))!);
        Assert.Contains(theme, system.ContentWarning);
        Assert.DoesNotContain(" | ", system.ContentWarning);
    }

    [Fact]
    public async Task ACharacter_IsCreatedAgainFromOtherChoices_UnderItsId()
    {
        var backend = new DemoBackend([Lih99GameRules.Instance], new RuleSystemRegistry().Register(Lih99System.Instance));
        using var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://demo.example/") };
        const string characters = "api/systems/lih99/characters";
        IReadOnlyList<IReadOnlyList<string>> answers = [["Anna"], ["native"], ["catkin"], ["1", "1", "1", "0", "0", "0"], ["explorer"], ["commerce"]];
        await client.PostAsJsonAsync(characters, new CreationRequest(answers));

        // The choices made, in words.
        var step = (await (await client.PostAsJsonAsync($"{characters}/creation", new CreationRequest(answers))).Content.ReadFromJsonAsync<CreationStepDto>())!;
        Assert.Equal(answers.Count, step.Answered!.Count);
        Assert.Equal("Anna", step.Answered[0].Answer);
        Assert.StartsWith("Explorer", step.Answered[4].Answer);
        Assert.Contains(" 1, ", step.Answered[3].Answer);

        IReadOnlyList<IReadOnlyList<string>> changed = [["Anne"], .. answers.Skip(1).Take(3), ["villager"], ["commerce"]];
        var response = await client.PostAsJsonAsync($"{characters}/anna/choices", new CreationRequest(changed));
        var character = (await response.Content.ReadFromJsonAsync<CharacterDetailDto>())!;
        Assert.Equal(("anna", "Anne"), (character.Id, character.Name));
        Assert.Equal(changed, character.Answers!);
        Assert.Single((await client.GetFromJsonAsync<List<CharacterSummaryDto>>(characters))!, c => !c.Pregenerated);

        // Unfinished choices, or someone else's character: nothing changes.
        Assert.False((await client.PostAsJsonAsync($"{characters}/anna/choices", new CreationRequest([["Zoe"]]))).IsSuccessStatusCode);
        Assert.False((await client.PostAsJsonAsync($"{characters}/pregen-maren/choices", new CreationRequest(changed))).IsSuccessStatusCode);
        Assert.Equal("Anne", (await client.GetFromJsonAsync<CharacterDetailDto>($"{characters}/anna"))!.Name);
    }

    [Fact]
    public async Task AGame_StartsWithAPregeneratedHero_ButWithoutCompanions()
    {
        var backend = new DemoBackend([Lih99GameRules.Instance], new RuleSystemRegistry().Register(Lih99System.Instance));
        using var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://demo.example/") };
        const string api = "api/systems/lih99";

        Assert.False(Assert.Single((await client.GetFromJsonAsync<List<RuleSystemDto>>("api/systems"))!).StartsWithCompanions);
        var characters = (await client.GetFromJsonAsync<List<CharacterSummaryDto>>($"{api}/characters"))!;
        Assert.All(characters, c => Assert.Empty(c.SuggestedCompanions ?? []));
        Assert.Contains(characters, c => c is { Id: "pregen-maren", Pregenerated: true });

        var refused = await client.PostAsJsonAsync($"{api}/games", new NewGameRequest("pregen-maren", Companions: [new NewCompanionDto("pregen-sive")]));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<List<GameSummaryDto>>($"{api}/games"))!);
        Assert.True((await client.PostAsJsonAsync($"{api}/games", new NewGameRequest("pregen-maren"))).IsSuccessStatusCode);
    }

    /// <summary>The JRPG fight tried from the page: rows, menus, and every member commanded.</summary>
    [Fact]
    public async Task APracticeFight_IsPlayedInFormation()
    {
        var backend = new DemoBackend([Lih99GameRules.Instance], new RuleSystemRegistry().Register(Lih99System.Instance));
        using var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://demo.example/") };
        const string api = "api/systems/lih99/practice-fight";
        var setup = (await client.GetFromJsonAsync<PracticeSetupDto>($"{api}/setup"))!;
        Assert.Equal(["formation-fights", ""], setup.Modes.Select(m => m.Id));

        var response = await client.PostAsJsonAsync(api, new PracticeFightRequest([new("pregen-maren"), new("pregen-sive")], [new("kobold-digger-2", 2)], "formation-fights", Seed: 1));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var fight = (await response.Content.ReadFromJsonAsync<PracticeFightDto>())!;
        Assert.True(fight.Encounter!.Menus);
        Assert.Equal(4, fight.Encounter.Participants.Count);
        Assert.All(fight.Encounter.Participants, p => Assert.NotNull(p.Row));
        Assert.All(fight.Encounter.Participants, p => Assert.Equal(p.IsPlayer, p.Power is not null));
        Assert.All(fight.Encounter.Commands.Single(g => g.Title == "Attack").Commands, c => Assert.Contains(fight.Encounter.Participants, p => p.Id == c.Target && !p.IsPlayer));
        Assert.Contains("Weapon: Copper short sword", fight.Encounter.Commands.Single(g => g.Title == "Equipment").Note, StringComparison.Ordinal);

        // More monsters than the floor allows: said, not cut down in silence.
        Assert.Equal(System.Net.HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync(api, new PracticeFightRequest([new("pregen-maren")], [new("kobold-digger-2", 9)]))).StatusCode);
    }
}
