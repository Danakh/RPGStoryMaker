using System.Net.Http.Json;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Hosting;
using Rpg.Systems.Hitloaw.Game;

namespace Rpg.Systems.Hitloaw.Tests;

/// <summary>The calls of the web interface for this system, answered in process (<see cref="DemoBackend"/>), without a model.</summary>
public class WebInterfaceTests
{
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public async Task ACharacterIsCreated_ThenAGameStarts(string language)
    {
        var backend = new DemoBackend([HitloawGameRules.Instance], new RuleSystemRegistry().Register(HitloawSystem.Instance));
        using var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://demo.example/") };
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        const string api = "api/systems/hitloaw";
        async Task<TResult> Post<TResult>(string path, object body)
        {
            var response = await client.PostAsJsonAsync($"{api}/{path}", body);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<TResult>())!;
        }

        IReadOnlyList<IReadOnlyList<string>> answers = [["Anna"], ["catkin"], ["1", "1", "1", "0", "0", "0"], ["explorer"], ["commerce"], ["Corvelle"]];
        Assert.Null((await Post<CreationStepDto>("characters/creation", new CreationRequest(answers))).Question);
        var hero = await Post<CharacterSummaryDto>("characters", new CreationRequest(answers));

        var game = await Post<GameStateDto>("games", new NewGameRequest(hero.Id, Language: language, AdventureId: "the-well-of-threewells",
            Companions: [new NewCompanionDto("pregen-maren")]));
        Assert.NotNull(game.Sheet);
        var everything = System.Text.Json.JsonSerializer.Serialize(game);
        // A text shown in both languages at once means a language was not chosen.
        Assert.DoesNotContain("Attributs | Attributes", everything);
        Assert.Contains(language == "fr" ? "Attributs" : "Attributes", everything);
        Assert.NotEmpty(await client.GetFromJsonAsync<List<AdventureSummaryDto>>($"{api}/adventures") ?? []);
    }
}
