using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Rpg.AI.Configuration;

namespace Rpg.Desktop.Tests;

/// <summary>The daily look for a newer release (bridge, local Soroto) and its notice.</summary>
public sealed class UpdateCheckTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rpg-update-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private sealed class FakeGitHub(string tag) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var json = $$"""{ "tag_name": "{{tag}}", "html_url": "https://github.com/owner/repo/releases/tag/{{tag}}" }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private UpdateCheck Check(FakeGitHub github, string version = "1.0.0") =>
        new(new JsonFile<UpdateState>(Path.Combine(_folder, "update.json")), "owner/repo", version, () => new HttpClient(github));

    [Theory]
    [InlineData("1.1.0", "1.0.0", true)]
    [InlineData("v1.0.1", "1.0.0", true)]
    [InlineData("1.0.0", "1.0.0", false)]
    [InlineData("1.0.0", "1.2.0", false)]
    [InlineData("1.0.0", "1.0.0-beta", true)]
    [InlineData("1.0.0-beta", "1.0.0", false)]
    [InlineData("2.0", "1.9.9", true)]
    [InlineData("not a version", "1.0.0", false)]
    public void IsNewer_ComparesVersions(string latest, string current, bool newer) => Assert.Equal(newer, UpdateCheck.IsNewer(latest, current));

    [Fact]
    public async Task Check_AsksGitHubOnceADay_AndCanBeTurnedOff()
    {
        var github = new FakeGitHub("v1.2.0");
        var now = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        var check = Check(github);

        var update = await check.CheckAsync(now);
        Assert.Equal("1.2.0", update?.Version);
        Assert.Equal("https://github.com/owner/repo/releases/tag/v1.2.0", update?.Url);
        var request = Assert.Single(github.Requests);
        Assert.Equal("https://api.github.com/repos/owner/repo/releases/latest", request.RequestUri!.ToString());
        Assert.NotEmpty(request.Headers.UserAgent);

        // Within a day: the saved answer, no new call (another start reads the file).
        Assert.Equal("1.2.0", (await Check(github).CheckAsync(now.AddHours(5)))?.Version);
        Assert.Single(github.Requests);
        await Check(github).CheckAsync(now.AddDays(1.5));
        Assert.Equal(2, github.Requests.Count);

        check = Check(github);
        check.Enabled = false;
        Assert.Null(check.Available);
        Assert.Null(await Check(github).CheckAsync(now.AddDays(5)));
        Assert.Equal(2, github.Requests.Count);
    }

    [Fact]
    public async Task ADevelopmentBuild_NeverAsks()
    {
        var github = new FakeGitHub("v9.0.0");
        Assert.Null(await Check(github, "0.0.0-dev").CheckAsync(DateTimeOffset.Now));
        Assert.Empty(github.Requests);
    }

    [AvaloniaFact]
    public async Task TheNotice_OffersTheDownload()
    {
        var check = Check(new FakeGitHub("v1.2.0"));
        Assert.DoesNotContain(UpdateNotice.Build(check, new DesktopLanguage("en")).GetLogicalDescendants().OfType<Button>(), b => b is not CheckBox);
        await check.CheckAsync(DateTimeOffset.Now);
        var notice = UpdateNotice.Build(check, new DesktopLanguage("en"));
        Assert.Contains(notice.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text!.Contains("1.2.0"));
        Assert.Single(notice.GetLogicalDescendants().OfType<Button>(), b => b is not CheckBox);
        Assert.True(Assert.Single(notice.GetLogicalDescendants().OfType<CheckBox>()).IsChecked);
    }
}
