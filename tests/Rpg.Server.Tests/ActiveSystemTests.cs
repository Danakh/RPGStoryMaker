using System.Net.Http.Json;
using Microsoft.JSInterop;
using Rpg.Contracts;
using Rpg.Web;

namespace Rpg.Server.Tests;

/// <summary>The rule system chosen in the header, kept from one visit to the next, and the page Soroto opens on.</summary>
public class ActiveSystemTests
{
    [Fact]
    public async Task TheDefaultSystem_UntilOneIsChosen_ThenTheChoiceIsKept()
    {
        var browser = new Browser();
        var systems = browser.Visit();
        var changes = 0;
        systems.Changed += () => changes++;

        Assert.Equal("a", await systems.UseAsync(null));
        Assert.Equal("a", await systems.UseAsync("unknown"));
        Assert.Null(browser.Kept);
        Assert.Equal("b", await systems.UseAsync("b"));
        await systems.UseAsync("b");

        Assert.Equal(1, changes);
        Assert.Equal("b", await browser.Visit().UseAsync(null));
    }

    [Fact]
    public async Task AKeptSystemNoLongerOffered_GivesWayToTheDefault() =>
        Assert.Equal("a", await new Browser { Kept = "gone" }.Visit().UseAsync(null));

    [Fact]
    public async Task Soroto_OpensOnTheGameLastPlayed_WithTheSystemChosen()
    {
        var browser = new Browser();
        Assert.Equal("about", await browser.Visit().StartPageAsync());

        browser.Games["a"] = [Game("old", 1), Game("recent", 3)];
        Assert.Equal("play/a/recent", await browser.Visit().StartPageAsync());

        // Nothing chosen yet: the last one of all, whatever its system.
        browser.Games["b"] = [Game("last", 5)];
        Assert.Equal("play/b/last", await browser.Visit().StartPageAsync());

        browser.Kept = "a";
        Assert.Equal("play/a/recent", await browser.Visit().StartPageAsync());

        browser.Games["a"] = [];
        Assert.Equal("games", await browser.Visit().StartPageAsync());
    }

    [Theory]
    [InlineData("play/hitloaw/walk", "hitloaw", "games")]
    [InlineData("games?system=hitloaw&character=pip", "hitloaw", "games")]
    [InlineData("library", null, "library")]
    [InlineData("library/hitloaw/world/vale?spoilers=true", "hitloaw", "library")]
    [InlineData("library/create/world?system=hitloaw", "hitloaw", "library")]
    [InlineData("characters/new/hitloaw?from=library", "hitloaw", "library")]
    [InlineData("content/edit/world/vale?system=hitloaw", "hitloaw", "library")]
    [InlineData("glossary?system=hitloaw&entry=x#main", "hitloaw", "glossary")]
    [InlineData("tools/fight", null, null)]
    [InlineData("", null, null)]
    public void AnAddress_NamesItsSystem_AndGivesWayWhenItChanges(string address, string? system, string? page) =>
        Assert.Equal((system, page), (ActiveSystem.InAddress(address), ActiveSystem.PageAfterChange(address)));

    private static GameSummaryDto Game(string id, int day) => new(id, id, "en", 1, 1, null, new DateTimeOffset(2026, 12, day, 0, 0, 0, TimeSpan.Zero));

    /// <summary>What stays between two visits: the games of the API and the browser's storage.</summary>
    private sealed class Browser : HttpMessageHandler, IJSRuntime
    {
        public string? Kept { get; set; }

        public Dictionary<string, List<GameSummaryDto>> Games { get; } = new() { ["a"] = [], ["b"] = [] };

        public ActiveSystem Visit()
        {
            var http = new HttpClient(this, disposeHandler: false) { BaseAddress = new Uri("http://localhost/") };
            return new ActiveSystem(new ApiClient(http, new UiLanguage(http)), this);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var parts = request.RequestUri!.AbsolutePath.Trim('/').Split('/');
            return Task.FromResult(new HttpResponseMessage
            {
                Content = parts is ["api", "systems", var system, "games"]
                    ? JsonContent.Create(Games[system])
                    : JsonContent.Create(Games.Keys.Select(id => new RuleSystemDto(id, id, "", "", id == "a", []))),
            });
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            Assert.Equal(ActiveSystem.StorageKey, args![0]);
            if (identifier == "localStorage.setItem")
                Kept = (string)args[1]!;
            return ValueTask.FromResult(identifier == "localStorage.getItem" ? (TValue)(object?)Kept! : default!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
    }
}
