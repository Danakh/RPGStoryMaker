using System.Net.Http.Json;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Hosting;
using Rpg.Systems.Lih99;
using Rpg.Systems.Lih99.Game;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Server.Tests;

/// <summary>The rule systems of the page (Rpg.Web.Demo registers the same ones), side by side in one <see cref="DemoBackend"/>.</summary>
public class PageSystemsTests
{
    [Fact]
    public async Task ThePagesSystems_KeepTheirGamesApart()
    {
        var systems = new RuleSystemRegistry().Register(Srd521System.Instance).Register(Lih99System.Instance);
        var backend = new DemoBackend([Srd521GameRules.Instance, Lih99GameRules.Instance], systems);
        using var client = new HttpClient(backend.Api) { BaseAddress = new Uri("https://demo.example/soroto/") };

        var offered = (await client.GetFromJsonAsync<List<RuleSystemDto>>("api/systems"))!;
        Assert.Equal(["srd-5.2.1", "lih99"], offered.Select(s => s.Id));
        Assert.True(offered[0].IsDefault);
        Assert.Empty(offered[0].ContentWarning);
        Assert.NotEmpty(offered[1].ContentWarning);

        foreach (var (system, hero) in new[] { ("srd-5.2.1", "pregen-pip"), ("lih99", "pregen-maren") })
            Assert.True((await client.PostAsJsonAsync($"api/systems/{system}/games", new NewGameRequest(hero))).IsSuccessStatusCode);
        foreach (var system in offered)
            Assert.Single((await client.GetFromJsonAsync<List<GameSummaryDto>>($"api/systems/{system.Id}/games"))!);
    }
}
