using Rpg.AI;
using Rpg.AI.Configuration;
using Rpg.Contracts;
using Rpg.Hosting;

namespace Rpg.Server;

/// <summary>The image model as kept in local Soroto's <c>images.json</c>: the API key protected (<see cref="SecretProtector"/>).</summary>
public sealed class LocalImageFile
{
    public ImageModelSettings? Model { get; set; }
}

/// <summary>
/// Local mode: the machine's image model (portraits), set from the Tools page's image assistant (routes <c>/api/images/*</c>, the
/// same as the browser page's). While it draws, LM Studio and Ollama unload their chat models (<paramref name="runtimes"/>) and the
/// chat calls of <see cref="LocalModules"/> wait (<paramref name="gpu"/>).
/// </summary>
public sealed class LocalImages
{
    private readonly JsonFile<LocalImageFile> _file;
    private readonly SecretProtector _secrets;
    private ImageModelSettings? _settings;

    public LocalImages(JsonFile<LocalImageFile> file, SecretProtector secrets, GpuGate gpu, IReadOnlyList<LocalChatRuntime> runtimes)
    {
        _file = file;
        _secrets = secrets;
        if (file.Load().Model is { } saved)
        {
            saved.ApiKey = secrets.Unprotect(saved.ApiKey);
            _settings = saved;
        }
        Images = new ImageModelSetup(() => _settings, Save, new HttpClient { Timeout = TimeSpan.FromMinutes(10) }, () => runtimes, gpu);
    }

    public ImageModelSetup Images { get; }

    private void Save(ImageModelSettings? settings)
    {
        _settings = settings;
        _file.Save(new LocalImageFile
        {
            Model = settings is null ? null : new ImageModelSettings
            {
                Preset = settings.Preset, BaseUrl = settings.BaseUrl, Model = settings.Model,
                ApiKey = settings.ApiKey is { } key ? _secrets.Protect(key) : null,
                Width = settings.Width, Height = settings.Height, Steps = settings.Steps, Style = settings.Style, FreeGpu = settings.FreeGpu,
            },
        });
    }

    /// <summary>The routes of the image assistant (local mode only; the browser page answers them itself).</summary>
    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/images");
        api.MapGet("/model", (HttpContext context, LocalImages images) => images.Images.Setup(Endpoints.LanguageOf(context)));
        api.MapPost("/model", async (ImageModelRequest request, HttpContext context, LocalImages images, CancellationToken ct) =>
            await images.Images.SaveAsync(request, Endpoints.LanguageOf(context), ct));
        api.MapDelete("/model", (HttpContext context, LocalImages images) => images.Images.Delete(Endpoints.LanguageOf(context)));
        api.MapPost("/model/check", async (HttpContext context, LocalImages images, CancellationToken ct) =>
        {
            await images.Images.CheckAsync(ct);
            return images.Images.Setup(Endpoints.LanguageOf(context));
        });
        api.MapPost("/scan", async (ImageModelScanRequest request, HttpContext context, LocalImages images, CancellationToken ct) =>
            await images.Images.ScanAsync(request, Endpoints.LanguageOf(context), ct));
    }
}
