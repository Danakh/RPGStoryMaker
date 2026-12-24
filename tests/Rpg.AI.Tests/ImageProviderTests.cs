using System.Net;
using System.Text;
using System.Text.Json;
using Rpg.AI;

namespace Rpg.AI.Tests;

/// <summary>The image servers (Stable Diffusion web UI, OpenAI images API) and the graphics card shared with LM Studio, over a fake network.</summary>
public class ImageProviderTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private sealed class FakeNetwork(Func<HttpRequestMessage, string, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<(string Method, string Url, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Requests)
                Requests.Add((request.Method.Method, request.RequestUri!.ToString(), body));
            return answer(request, body);
        }
    }

    private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json"),
    };

    [Fact]
    public async Task TheWebUi_DrawsFromTxt2Img_WithTheModelAsked()
    {
        var network = new FakeNetwork((request, _) => request.RequestUri!.AbsolutePath switch
        {
            "/sdapi/v1/txt2img" => Json(new { images = new[] { Convert.ToBase64String(Png) } }),
            "/sdapi/v1/sd-models" => Json(new[] { new { title = "dreamshaper.safetensors [abc]", model_name = "dreamshaper" } }),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var provider = ImageProviders.Create(new ImageProviderOptions(ImageProviderKind.StableDiffusionWebUi, "http://localhost:7860/", "dreamshaper", Steps: 12), new HttpClient(network));

        var image = await provider.GenerateAsync(new ImageRequest("an old dwarf", "text", 512, 640, Seed: 7));

        Assert.Equal(Png, image.Bytes);
        Assert.Equal("image/png", image.MediaType);
        var call = Assert.Single(network.Requests);
        Assert.Equal("http://localhost:7860/sdapi/v1/txt2img", call.Url);
        using var body = JsonDocument.Parse(call.Body);
        Assert.Equal("an old dwarf", body.RootElement.GetProperty("prompt").GetString());
        Assert.Equal("text", body.RootElement.GetProperty("negative_prompt").GetString());
        Assert.Equal(12, body.RootElement.GetProperty("steps").GetInt32());
        Assert.Equal(7, body.RootElement.GetProperty("seed").GetInt64());
        Assert.Equal("dreamshaper", body.RootElement.GetProperty("override_settings").GetProperty("sd_model_checkpoint").GetString());
        Assert.Equal(["dreamshaper.safetensors [abc]"], await provider.ListModelsAsync());
    }

    [Fact]
    public async Task TheImagesApi_TakesBase64_OrDownloadsTheUrl()
    {
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1 };
        var network = new FakeNetwork((request, body) => request.RequestUri!.AbsolutePath switch
        {
            "/v1/images/generations" when body.Contains("gpt-image", StringComparison.Ordinal) =>
                Json(new { data = new[] { new { b64_json = Convert.ToBase64String(Png) } } }),
            "/v1/images/generations" => Json(new { data = new[] { new { url = "http://files.test/x.jpg" } } }),
            "/x.jpg" => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(jpeg) },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var gpt = ImageProviders.Create(new ImageProviderOptions(ImageProviderKind.OpenAiImages, "https://api.test/v1", "gpt-image-1", "sk"), new HttpClient(network));
        Assert.Equal(Png, (await gpt.GenerateAsync(new ImageRequest("an elf", "blurry"))).Bytes);
        using (var sent = JsonDocument.Parse(network.Requests[0].Body))
        {
            // GPT Image: one of its own sizes, no response_format, the negative prompt in the prompt.
            Assert.Equal("1024x1536", sent.RootElement.GetProperty("size").GetString());
            Assert.False(sent.RootElement.TryGetProperty("response_format", out _));
            Assert.Equal("an elf. Avoid: blurry", sent.RootElement.GetProperty("prompt").GetString());
        }

        var local = ImageProviders.Create(new ImageProviderOptions(ImageProviderKind.OpenAiImages, "http://local.test/v1"), new HttpClient(network));
        var image = await local.GenerateAsync(new ImageRequest("an elf"));
        Assert.Equal(jpeg, image.Bytes);
        Assert.Contains("\"response_format\":\"b64_json\"", network.Requests[1].Body);
        Assert.Contains("\"size\":\"512x640\"", network.Requests[1].Body);
    }

    [Fact]
    public async Task AFailure_IsALocalizedModelError()
    {
        var network = new FakeNetwork((_, _) => Json(new { detail = "Model not loaded" }, HttpStatusCode.InternalServerError));
        var provider = ImageProviders.Create(new ImageProviderOptions(ImageProviderKind.StableDiffusionWebUi, "http://127.0.0.1:7860"), new HttpClient(network));
        var error = await Assert.ThrowsAsync<LlmException>(() => provider.GenerateAsync(new ImageRequest("x")));
        Assert.Contains("Model not loaded", error.Text[Localization.Language.English]);

        var unreachable = ImageProviders.Create(new ImageProviderOptions(ImageProviderKind.StableDiffusionWebUi, "http://127.0.0.1:1"), new HttpClient());
        Assert.Equal(LlmFailure.Unreachable, (await Assert.ThrowsAsync<LlmException>(() => unreachable.GenerateAsync(new ImageRequest("x")))).Failure);
    }

    [Fact]
    public async Task ThePicture_FreesTheGraphicsCard_ThenLoadsTheChatModelAgain()
    {
        var drawing = new TaskCompletionSource();
        var draw = new TaskCompletionSource<HttpResponseMessage>();
        var loaded = true;
        var network = new FakeNetwork((request, body) =>
        {
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/api/v1/models":
                    return Json(new
                    {
                        models = new object[]
                        {
                            new { type = "llm", key = "qwen4-35b-a3b", loaded_instances = loaded ? new[] { new { id = "qwen4-35b-a3b", config = new { context_length = 24576 } } } : [] },
                        },
                    });
                case "/api/v1/models/unload":
                    loaded = false;
                    return Json(new { instance_id = "qwen4-35b-a3b" });
                case "/api/v1/models/load":
                    loaded = true;
                    return Json(new { status = "loaded" });
                case "/sdapi/v1/txt2img":
                    Assert.False(loaded);
                    drawing.TrySetResult();
                    return draw.Task.Result;
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        });
        var http = new HttpClient(network);
        var gate = new GpuGate();
        var inner = ImageProviders.Create(new ImageProviderOptions(ImageProviderKind.StableDiffusionWebUi, "http://127.0.0.1:7860"), http);
        var shared = new SharedGpuImageProvider(inner, gate, [new LocalChatRuntime(LocalRuntimeKind.LmStudio, "http://localhost:1234/v1")], http);

        // A chat call under way: the picture waits for its end.
        var chat = await gate.ChatAsync();
        var picture = Task.Run(() => shared.GenerateAsync(new ImageRequest("a dwarf")));
        await Task.Delay(100);
        Assert.DoesNotContain(network.Requests, r => r.Url.EndsWith("/unload", StringComparison.Ordinal));
        chat.Dispose();

        await drawing.Task.WaitAsync(TimeSpan.FromSeconds(5));
        // While the picture holds the card, a chat call waits.
        var waiting = gate.ChatAsync();
        await Task.Delay(50);
        Assert.False(waiting.IsCompleted);
        draw.SetResult(Json(new { images = new[] { Convert.ToBase64String(Png) } }));

        Assert.Equal(Png, (await picture).Bytes);
        await shared.Reloaded.WaitAsync(TimeSpan.FromSeconds(5));
        (await waiting.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
        Assert.True(loaded);
        var reload = network.Requests.Single(r => r.Url.EndsWith("/api/v1/models/load", StringComparison.Ordinal));
        Assert.Contains("\"context_length\":24576", reload.Body);
        Assert.Contains("\"model\":\"qwen4-35b-a3b\"", reload.Body);
    }

    /// <summary>A story's illustrations: the chat model unloaded and loaded again once for the whole series, even left halfway.</summary>
    [Fact]
    public async Task ASeriesOfPictures_UnloadsAndReloadsTheChatModelOnce()
    {
        var network = new FakeNetwork((request, _) => (request.RequestUri!.Port, request.RequestUri.AbsolutePath) switch
        {
            (7860, _) => Json(new { images = new[] { Convert.ToBase64String(Png) } }),
            (1234, "/api/v1/models") => Json(new { models = new[] { new { type = "llm", key = "qwen4", loaded_instances = new[] { new { id = "qwen4", config = new { context_length = 16384 } } } } } }),
            _ => Json(new { status = "ok" }),
        });
        var http = new HttpClient(network);
        var gate = new GpuGate();
        var shared = new SharedGpuImageProvider(
            ImageProviders.Create(new ImageProviderOptions(ImageProviderKind.StableDiffusionWebUi, "http://127.0.0.1:7860"), http), gate,
            [new LocalChatRuntime(LocalRuntimeKind.LmStudio, "http://localhost:1234/v1")], http);
        IImageProvider images = shared;
        int Calls(string path) => network.Requests.Count(r => r.Url.EndsWith(path, StringComparison.Ordinal));

        int drawn = 0;
        await foreach (var image in images.GenerateAllAsync([new ImageRequest("a"), new ImageRequest("b"), new ImageRequest("c")]))
        {
            Assert.True(gate.Drawing);
            Assert.Equal(++drawn, Calls("/txt2img"));
        }
        await shared.Reloaded.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((3, 1, 1), (Calls("/txt2img"), Calls("/models/unload"), Calls("/models/load")));

        await foreach (var _ in images.GenerateAllAsync([new ImageRequest("a"), new ImageRequest("b")]))
            break;
        await shared.Reloaded.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(gate.Drawing);
        Assert.Equal((4, 2, 2), (Calls("/txt2img"), Calls("/models/unload"), Calls("/models/load")));
    }

    [Fact]
    public async Task ARuntimeThatDoesNotAnswer_IsLeftAlone()
    {
        var network = new FakeNetwork((request, _) => request.RequestUri!.Port == 7860
            ? Json(new { images = new[] { Convert.ToBase64String(Png) } })
            : throw new HttpRequestException("refused"));
        var http = new HttpClient(network);
        var gate = new GpuGate();
        var shared = new SharedGpuImageProvider(
            ImageProviders.Create(new ImageProviderOptions(ImageProviderKind.StableDiffusionWebUi, "http://127.0.0.1:7860"), http), gate,
            [new LocalChatRuntime(LocalRuntimeKind.LmStudio, "http://127.0.0.1:1234/v1"), new LocalChatRuntime(LocalRuntimeKind.Ollama, "http://127.0.0.1:11434/v1")], http);
        Assert.Equal(Png, (await shared.GenerateAsync(new ImageRequest("x"))).Bytes);
        await shared.Reloaded;
        Assert.False(gate.Drawing);
    }
}
