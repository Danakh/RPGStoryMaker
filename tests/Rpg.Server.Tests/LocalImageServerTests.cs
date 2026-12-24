using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Rpg.AI;
using Rpg.AI.Configuration;
using Rpg.Localization;

namespace Rpg.Server.Tests;

/// <summary>The image server local Soroto starts itself: its folder, its command line, the first model chosen (no real sd-server).</summary>
public sealed class LocalImageServerTests : IDisposable
{
    private static readonly string Executable = OperatingSystem.IsWindows() ? "sd-server.exe" : "sd-server";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rpg-sd-tests-" + Guid.NewGuid().ToString("N"));

    public LocalImageServerTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "sd", "bin"));
        Directory.CreateDirectory(Path.Combine(_folder, "sd", "models"));
        // Not a program: starting it fails.
        File.WriteAllText(Path.Combine(_folder, "sd", "bin", Executable), "not a program");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Install => Path.Combine(_folder, "sd");

    private JsonFile<LocalImageFile> Settings => new(Path.Combine(_folder, "images.json"));

    private LocalImages Images(string address) => new(Settings, new SecretProtector(_folder), new GpuGate(), [], new LocalImageServer([]), address);

    [Fact]
    public void TheFolder_OrItsBin_IsFound_WithItsModels()
    {
        var expected = new ImageServerInstall(Path.Combine(Install, "bin", Executable), Path.Combine(Install, "models"));
        Assert.Equal(expected, ImageServerInstall.Locate(Install));
        Assert.Equal(expected, ImageServerInstall.Locate(Path.Combine(Install, "bin")));
        Assert.Null(ImageServerInstall.Locate(_folder));
        Assert.Null(ImageServerInstall.Locate("sd"));
    }

    [Fact]
    public void TheCommandLine_FreesASharedCardSoon_AndSetsNoDrawingSetting()
    {
        var install = new ImageServerInstall("sd-server", "models");
        Assert.Equal(["--model-dir", "models", "--listen-port", "1235", "--weight-residency-ttl", "3", "--cors-origins", "https://a,https://b"],
            LocalImageServer.Arguments(install, 1235, sharedGpu: true, ["https://a", "https://b"]));
        Assert.Equal(["--model-dir", "models", "--listen-port", "1235", "--weight-residency-ttl", "600"],
            LocalImageServer.Arguments(install, 1235, sharedGpu: false, []));
    }

    [Fact]
    public async Task AServerAlreadyAnswering_IsUsed_AndTheRecommendedModelIsChosen()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var server = builder.Build();
        static object Recipe(string id) => new { id, name = id, models = new Dictionary<string, string> { ["model"] = "m" }, defaults = new { width = 512, height = 640, steps = 8 } };
        server.MapGet("/sdcpp/v1/recipes", () => new { recipes = new[] { Recipe("a-model"), Recipe("soroto-flux1-schnell"), Recipe("soroto-z-image-turbo") } });
        server.MapGet("/sdcpp/v1/models/status", () => new { state = "empty" });
        await server.StartAsync();

        using (var images = Images(server.Urls.First()))
        {
            await images.SetServerFolderAsync(Install);
            var model = images.Images.View(Language.English)!;
            Assert.True(model.Ready);
            Assert.Equal("soroto-z-image-turbo", model.Model);
            Assert.False(images.ServerRunning);
        }
        // Kept for the next start; turned off, the image model stays.
        using var again = Images(server.Urls.First());
        Assert.Equal(Install, again.ServerFolder);
        await again.SetServerFolderAsync(null);
        Assert.Null(again.ServerFolder);
        Assert.Equal("", Settings.Load().ServerFolder);
        Assert.Equal("soroto-z-image-turbo", Settings.Load().Model?.Model);
    }

    [Fact]
    public async Task AServerThatCannotStart_SaysWhy()
    {
        using var images = Images("http://127.0.0.1:1");
        await images.SetServerFolderAsync(Install);
        var model = images.Images.View(Language.English)!;
        Assert.False(model.Ready);
        Assert.Contains("could not start", model.Problem);
        await Assert.ThrowsAsync<LocalizedException>(() => images.SetServerFolderAsync(_folder));
    }
}
