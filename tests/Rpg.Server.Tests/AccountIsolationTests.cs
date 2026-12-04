using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Rpg.Contracts;
using Rpg.Server.Data;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Abilities;
using Rpg.Systems.Srd521.Characters;
using Rpg.Game.Storage;
using Rpg.Storage;

namespace Rpg.Server.Tests;

/// <summary>Two accounts neither see nor change each other's games, characters and content (REST and hub).</summary>
public sealed class AccountIsolationTests : IDisposable
{
    private const string System = "srd-5.2.1";
    private const string Games = $"api/systems/{System}/games";
    private const string Other = "autre@example.com";
    private readonly string _saves = Path.Combine(Path.GetTempPath(), "rpg-isolation-tests-" + Guid.NewGuid().ToString("N"));
    private readonly AccountService _accounts;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly int _ownerId;

    public AccountIsolationTests()
    {
        var database = Path.Combine(_saves, "soroto.db");
        _accounts = TestAccounts.Prepare(database);
        TestAccounts.Create(_accounts, Other);
        _ownerId = _accounts.FindByEmail(TestAccounts.Email)!.Id;
        SaveThorin(AccountSaves.Store(_saves, System, _ownerId));
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Saves", _saves);
            builder.UseSetting("Database", database);
            builder.UseSetting("LlmSettingsFile", Path.Combine(_saves, "llm-settings.json"));
            builder.UseSetting("AdminSettingsFile", Path.Combine(_saves, "admin-settings.json"));
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        TestAccounts.Release();
        if (Directory.Exists(_saves))
            Directory.Delete(_saves, recursive: true);
    }

    internal static void SaveThorin(Rpg.Game.Storage.IDocumentStore store)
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
        new CharacterRepository(store)
            .Save(CharacterCreation.WithFullHitPoints(CharacterCreation.ApplyStartingEquipment(sheet, catalog, "A", "A"), catalog));
    }

    private async Task<HttpClient> ClientAsync(string email)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("fr");
        await TestAccounts.SignInAsync(client, email);
        return client;
    }

    [Fact]
    public async Task AnAccount_DoesNotSeeNorChangeAnotherAccountsGames()
    {
        using var owner = await ClientAsync(TestAccounts.Email);
        using var other = await ClientAsync(Other);

        var created = await (await owner.PostAsJsonAsync(Games, new NewGameRequest("thorin", Premise: "Un pont."))).Content.ReadFromJsonAsync<GameStateDto>();
        Assert.True(AccountSaves.Store(_saves, System, _ownerId).Exists("games", created!.Id));

        // The other account has neither the character (only the system's pregenerated ones) nor the game.
        Assert.All((await other.GetFromJsonAsync<List<CharacterSummaryDto>>($"api/systems/{System}/characters"))!, c => Assert.True(c.Pregenerated));
        Assert.Empty((await other.GetFromJsonAsync<List<GameSummaryDto>>(Games))!);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync(Games, new NewGameRequest("borin"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.GetAsync($"{Games}/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync($"{Games}/{created.Id}/input", new PlayerInputRequest("Je vole tout."))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync($"{Games}/{created.Id}/command", new PlayerInputRequest("equip shield"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.DeleteAsync($"{Games}/{created.Id}")).StatusCode);

        // Nor through the hub.
        var cookie = await TestAccounts.SessionCookieAsync(_factory, Other);
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(_factory.Server.BaseAddress, "hubs/game"), options =>
            {
                options.HttpMessageHandlerFactory = _ => _factory.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = cookie;
            })
            .Build();
        await hub.StartAsync();
        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync<GameTurnResponse>("Start", System, created.Id, "fr"));

        // The owner's game is intact.
        var games = (await owner.GetFromJsonAsync<List<GameSummaryDto>>(Games))!;
        Assert.Equal(created.Id, Assert.Single(games).Id);
    }

    [Fact]
    public async Task PlayerContent_BelongsToItsAccount()
    {
        AccountSaves.Store(_saves, System, _ownerId).Write("worlds", "broken", "{ pas du json");

        using var owner = await ClientAsync(TestAccounts.Email);
        using var other = await ClientAsync(Other);
        Assert.NotEmpty((await owner.GetFromJsonAsync<PlayerContentListDto>($"api/systems/{System}/content"))!.Rejected);
        Assert.Empty((await other.GetFromJsonAsync<PlayerContentListDto>($"api/systems/{System}/content"))!.Rejected);
    }

    [Fact]
    public void SavesFromBeforeAccounts_AreAttachedToAnAccount()
    {
        // The CLI's space of the system: the saves from before accounts.
        var legacy = new SavesDatabase(_saves).Space(System);
        SaveThorin(legacy);
        legacy.Write("games", "thorin-1", "{}", null, 0, ["{}", "{}"]);
        // Already in the account: kept there, the old one stays in place.
        legacy.Write("characters", "thorin-copy", "{}");
        var otherId = _accounts.FindByEmail(Other)!.Id;
        var target = AccountSaves.Store(_saves, System, otherId);
        target.Write("characters", "thorin-copy", """{ "mine": true }""");

        Assert.Equal(3, AccountSaves.Legacy(_saves).Count);
        var attached = AccountSaves.AttachLegacy(_saves, otherId);

        Assert.Equal(2, attached.Moved.Count);
        Assert.Equal($"{System}/characters/thorin-copy", Assert.Single(attached.Skipped));
        Assert.True(target.Exists("games", "thorin-1"));
        Assert.Equal(2, target.CountEntries("games", "thorin-1"));
        Assert.Contains("mine", target.Read("characters", "thorin-copy"));
        Assert.False(legacy.Exists("games", "thorin-1"));
        Assert.Single(AccountSaves.Legacy(_saves));

        AccountSaves.DeleteAccount(_saves, otherId);
        Assert.Empty(target.List("characters"));
        Assert.Empty(target.List("games"));
        Assert.Single(AccountSaves.Legacy(_saves));
    }
}
