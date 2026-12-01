using Rpg.AI.Configuration;
using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Rpg.AI;

namespace Rpg.Desktop.Tests;

/// <summary>The model form: type first, name filled from the type and the model, LM Studio's models listed as soon as shown.</summary>
public sealed class ModelConfigViewTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "rpg-modelform-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private sealed class FakeLmStudio(string json) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    [AvaloniaFact]
    public async Task LmStudio_ListsItsModels_AndTheNameFollowsTheChosenOne()
    {
        var lmStudio = new FakeLmStudio("""
            { "data": [
              { "id": "text-embedding-nomic", "type": "embeddings", "state": "not-loaded" },
              { "id": "gemma-3-12b", "type": "llm", "state": "not-loaded" },
              { "id": "qwen3-14b", "type": "llm", "state": "loaded" } ] }
            """);
        var form = new ModelConfigView(new DesktopLanguage("fr"), new SecretProtector(_folder), () => new HttpClient(lmStudio, disposeHandler: false), ModelSettings.PlayerPresets);
        var window = new Window { Content = form };
        window.Show();
        form.Load(new ModelSettings());
        await form.LastProbe;

        var read = form.Read();
        Assert.Equal("qwen3-14b", read.Model);
        Assert.Equal($"{LlmPresets.LmStudio.DisplayName} — qwen3-14b", read.Name);
        Assert.Contains(lmStudio.Urls, url => url.EndsWith("/api/v0/models", StringComparison.Ordinal));
        window.Close();
    }

    [AvaloniaFact]
    public async Task ASavedName_IsKept()
    {
        var lmStudio = new FakeLmStudio("""{ "data": [ { "id": "qwen3-14b", "type": "llm", "state": "loaded" } ] }""");
        var form = new ModelConfigView(new DesktopLanguage("en"), new SecretProtector(_folder), () => new HttpClient(lmStudio, disposeHandler: false), ModelSettings.PlayerPresets);
        form.Load(new ModelSettings { Name = "My GM", Model = "gemma-3-12b" });
        await form.LastProbe;

        var read = form.Read();
        Assert.Equal("My GM", read.Name);
        Assert.Equal("gemma-3-12b", read.Model);
    }

    [AvaloniaFact]
    public async Task ChangingTheType_ClearsTheModel_AndTheNameFollows()
    {
        var lmStudio = new FakeLmStudio("""{ "data": [ { "id": "qwen3-14b", "type": "llm", "state": "loaded" } ] }""");
        var form = new ModelConfigView(new DesktopLanguage("fr"), new SecretProtector(_folder), () => new HttpClient(lmStudio, disposeHandler: false), ModelSettings.PlayerPresets);
        var window = new Window { Content = form };
        window.Show();
        form.Load(new ModelSettings());
        await form.LastProbe;
        Assert.Equal("qwen3-14b", form.Read().Model);

        var preset = form.GetLogicalDescendants().OfType<ComboBox>().First();
        preset.SelectedIndex = ModelSettings.PlayerPresets.ToList().FindIndex(p => p.Id == LlmPresets.ClaudeCode.Id);

        var read = form.Read();
        Assert.Equal(LlmPresets.ClaudeCode.Id, read.Preset);
        Assert.Equal("", read.Model);
        Assert.Equal(LlmPresets.ClaudeCode.DisplayName, read.Name);
        window.Close();
    }
}
