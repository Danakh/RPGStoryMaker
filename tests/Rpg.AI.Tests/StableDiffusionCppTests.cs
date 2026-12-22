using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Rpg.AI;

namespace Rpg.AI.Tests;

/// <summary>stable-diffusion.cpp's own API: its ready recipes are the models, a drawing is a job, over a fake sd-server.</summary>
public class StableDiffusionCppTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private sealed class FakeServer : HttpMessageHandler
    {
        public List<(string Method, string Path, string Body)> Requests { get; } = [];
        public string? Loaded { get; set; }
        public bool Native { get; init; } = true;
        public int PollsBeforeDone { get; init; } = 2;
        public string Outcome { get; init; } = "completed";
        private int _polls;

        /// <summary>A built-in recipe (no files named), one missing its text encoder, and Soroto's recommended ones.</summary>
        public static JsonArray Recipes()
        {
            var recipes = new JsonArray
            {
                JsonNode.Parse("""{"id":"flux1-schnell","name":"FLUX.1 schnell","source":"builtin","slots":[{"id":"diffusion_model","required":true},{"id":"vae","required":false}]}"""),
                JsonNode.Parse("""{"id":"half","name":"Half","slots":[{"id":"diffusion_model","required":true},{"id":"llm","required":true}],"models":{"diffusion_model":"diffusion_models/x.gguf"}}"""),
            };
            foreach (var model in StableDiffusionCppModels.All)
                recipes.Add(JsonNode.Parse(model.Recipe()));
            return recipes;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var path = request.RequestUri!.AbsolutePath;
            lock (Requests)
                Requests.Add((request.Method.Method, path, body));
            if (!Native && path.StartsWith("/sdcpp/", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            return (request.Method.Method, path) switch
            {
                ("GET", "/sdcpp/v1/recipes") => Json(new JsonObject { ["recipes"] = Recipes(), ["errors"] = new JsonArray() }),
                ("GET", "/sdcpp/v1/models/status") => Json(new JsonObject { ["state"] = Loaded is null ? "empty" : "configured", ["recipe"] = Loaded }),
                ("POST", "/sdcpp/v1/img_gen") => Json(new JsonObject { ["id"] = "job_1", ["status"] = "queued" }, HttpStatusCode.Accepted),
                ("GET", "/sdcpp/v1/jobs/job_1") => Json(++_polls < PollsBeforeDone ? new JsonObject { ["id"] = "job_1", ["status"] = "generating" }
                    : Outcome == "completed"
                        ? new JsonObject { ["id"] = "job_1", ["status"] = "completed", ["result"] = new JsonObject { ["images"] = new JsonArray(new JsonObject { ["b64_json"] = Convert.ToBase64String(Png) }) } }
                        : new JsonObject { ["id"] = "job_1", ["status"] = "failed", ["error"] = new JsonObject { ["code"] = "generation_failed", ["message"] = "out of memory" } }),
                ("POST", "/sdapi/v1/txt2img") => Json(new JsonObject { ["images"] = new JsonArray(Convert.ToBase64String(Png)) }),
                ("GET", "/sdapi/v1/sd-models") => Json(new JsonArray()),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            };
        }

        private static HttpResponseMessage Json(JsonNode value, HttpStatusCode status = HttpStatusCode.OK) => new(status)
        {
            Content = new StringContent(value.ToJsonString(), Encoding.UTF8, "application/json"),
        };
    }

    private static StableDiffusionCppProvider Provider(FakeServer server, string? model = null, int? steps = null) =>
        new(new HttpClient(server), new ImageProviderOptions(ImageProviderKind.StableDiffusionCpp, "http://localhost:1235/", model, Steps: steps))
        {
            PollInterval = TimeSpan.Zero,
        };

    [Fact]
    public async Task TheModels_AreTheRecipesWhoseFilesAreNamed()
    {
        var server = new FakeServer { Loaded = "soroto-flux1-schnell" };

        var info = await Provider(server).DescribeAsync();

        Assert.Equal(StableDiffusionCppModels.All.Select(m => m.Id), info.Models.Select(m => m.Id));
        Assert.Equal("soroto-flux1-schnell", info.Current);
        var zImage = info.Models.Single(m => m.Id == "soroto-z-image-turbo");
        Assert.Equal(("Z-Image Turbo", 768, 960, 8), (zImage.Name, zImage.Width, zImage.Height, zImage.Steps));
        Assert.Equal(info.Models.Select(m => m.Id), await Provider(server).ListModelsAsync());
    }

    [Fact]
    public async Task ADrawing_IsAJob_NamingItsRecipe_WithoutTheSettingsOfTheRecipe()
    {
        var server = new FakeServer();

        var image = await Provider(server, "soroto-z-image-turbo").GenerateAsync(new ImageRequest("an old dwarf", "text", 768, 960, Seed: 3));

        Assert.Equal(Png, image.Bytes);
        var submit = server.Requests.Single(r => r.Path == "/sdcpp/v1/img_gen");
        using var body = JsonDocument.Parse(submit.Body);
        Assert.Equal("an old dwarf", body.RootElement.GetProperty("prompt").GetString());
        Assert.Equal("soroto-z-image-turbo", body.RootElement.GetProperty("model").GetProperty("recipe").GetString());
        Assert.Equal(3, body.RootElement.GetProperty("seed").GetInt64());
        // Steps, CFG and sampler come from the recipe.
        Assert.False(body.RootElement.TryGetProperty("sample_params", out _));
        Assert.Equal(2, server.Requests.Count(r => r.Path == "/sdcpp/v1/jobs/job_1"));
    }

    [Fact]
    public async Task WithoutAModelChosen_TheLoadedOne_ElseTheFirstReady_AndTheStepsAskedFor()
    {
        var server = new FakeServer { Loaded = "soroto-flux1-schnell" };
        await Provider(server, steps: 5).GenerateAsync(new ImageRequest("an elf"));
        using (var body = JsonDocument.Parse(server.Requests.Last(r => r.Path == "/sdcpp/v1/img_gen").Body))
        {
            Assert.Equal("soroto-flux1-schnell", body.RootElement.GetProperty("model").GetProperty("recipe").GetString());
            Assert.Equal(5, body.RootElement.GetProperty("sample_params").GetProperty("sample_steps").GetInt32());
        }

        var empty = new FakeServer();
        await Provider(empty).GenerateAsync(new ImageRequest("an elf"));
        using var first = JsonDocument.Parse(empty.Requests.Last(r => r.Path == "/sdcpp/v1/img_gen").Body);
        Assert.Equal(StableDiffusionCppModels.All[0].Id, first.RootElement.GetProperty("model").GetProperty("recipe").GetString());
    }

    [Fact]
    public async Task AFailedJob_SaysWhy()
    {
        var server = new FakeServer { Outcome = "failed" };

        var error = await Assert.ThrowsAsync<LlmException>(() => Provider(server, "soroto-flux1-schnell").GenerateAsync(new ImageRequest("an orc")));

        Assert.Contains("out of memory", error.Text[Rpg.Localization.Language.English]);
        Assert.Contains("soroto-flux1-schnell", error.Text[Rpg.Localization.Language.English]);
    }

    [Fact]
    public async Task AnOlderServer_IsCalledThroughTheWebUiApi()
    {
        var server = new FakeServer { Native = false };

        var image = await Provider(server).GenerateAsync(new ImageRequest("an orc"));

        Assert.Equal(Png, image.Bytes);
        Assert.Contains(server.Requests, r => r.Path == "/sdapi/v1/txt2img");
        Assert.Empty((await Provider(server).DescribeAsync()).Models);
    }

    [Fact]
    public void TheRecommendedRecipes_NameEveryFile_WithTheirSettings()
    {
        foreach (var model in StableDiffusionCppModels.All)
        {
            var recipe = JsonNode.Parse(model.Recipe())!;
            Assert.Equal(model.Id, (string?)recipe["id"]);
            Assert.Equal(1, (int?)recipe["schema_version"]);
            foreach (var file in model.Files)
                Assert.Equal(file.Path, (string?)recipe["models"]![file.Slot]);
            Assert.Equal(model.Steps, (int?)recipe["defaults"]!["steps"]);
            Assert.All(model.Files, f => Assert.StartsWith("https://huggingface.co/", f.Url));
        }
    }
}
