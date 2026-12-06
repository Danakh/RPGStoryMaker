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

    private sealed class FakeSite(string version, string? url = null) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var json = url is null ? $$"""{ "version": "{{version}}" }""" : $$"""{ "version": "{{version}}", "url": "{{url}}" }""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private UpdateCheck Check(FakeSite site, string version = "1.0.0") =>
        new(new JsonFile<UpdateState>(Path.Combine(_folder, "update.json")), "https://soroto.example/", version, () => new HttpClient(site));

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
    public async Task Check_AsksTheSiteOnceADay_AndCanBeTurnedOff()
    {
        var site = new FakeSite("1.2.0");
        var now = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        var check = Check(site);

        var update = await check.CheckAsync(now);
        Assert.Equal("1.2.0", update?.Version);
        Assert.Equal("https://soroto.example/downloads/", update?.Url);
        var request = Assert.Single(site.Requests);
        Assert.Equal("https://soroto.example/downloads/latest.json", request.RequestUri!.ToString());
        Assert.NotEmpty(request.Headers.UserAgent);

        // Within a day: the saved answer, no new call (another start reads the file).
        Assert.Equal("1.2.0", (await Check(site).CheckAsync(now.AddHours(5)))?.Version);
        Assert.Single(site.Requests);
        await Check(site).CheckAsync(now.AddDays(1.5));
        Assert.Equal(2, site.Requests.Count);

        check = Check(site);
        check.Enabled = false;
        Assert.Null(check.Available);
        Assert.Null(await Check(site).CheckAsync(now.AddDays(5)));
        Assert.Equal(2, site.Requests.Count);
    }

    [Fact]
    public async Task ADevelopmentBuild_NeverAsks()
    {
        var site = new FakeSite("9.0.0");
        Assert.Null(await Check(site, "0.0.0-dev").CheckAsync(DateTimeOffset.Now));
        Assert.Empty(site.Requests);
    }

    [AvaloniaFact]
    public async Task TheNotice_OffersTheDownload()
    {
        var check = Check(new FakeSite("v1.2.0", "https://soroto.example/downloads/#v1.2.0"));
        Assert.DoesNotContain(UpdateNotice.Build(check, new DesktopLanguage("en")).GetLogicalDescendants().OfType<Button>(), b => b is not CheckBox);
        await check.CheckAsync(DateTimeOffset.Now);
        var notice = UpdateNotice.Build(check, new DesktopLanguage("en"));
        Assert.Contains(notice.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text!.Contains("1.2.0"));
        Assert.Single(notice.GetLogicalDescendants().OfType<Button>(), b => b is not CheckBox);
        Assert.True(Assert.Single(notice.GetLogicalDescendants().OfType<CheckBox>()).IsChecked);
    }
}
