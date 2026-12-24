using Rpg.AI;
using Rpg.AI.Configuration;
using Rpg.Contracts;
using Rpg.Hosting;
using Rpg.Localization;

namespace Rpg.Server;

/// <summary>The image model as kept in local Soroto's <c>images.json</c>: the API key protected (<see cref="SecretProtector"/>).</summary>
public sealed class LocalImageFile
{
    public ImageModelSettings? Model { get; set; }

    /// <summary>The folder of the stable-diffusion.cpp Soroto starts itself; null: never set (looked for at start); empty: turned off by the player.</summary>
    public string? ServerFolder { get; set; }
}

/// <summary>
/// Local mode: the machine's image model (portraits), set from the Tools page's image assistant (routes <c>/api/images/*</c>, the
/// same as the browser page's). While it draws, LM Studio and Ollama unload their chat models and the chat calls of
/// <see cref="LocalModules"/> wait (<see cref="GpuGate"/>). With the folder of stable-diffusion.cpp (Soroto's window, or found on
/// the machine), Soroto starts its server itself (<see cref="LocalImageServer"/>).
/// </summary>
public sealed class LocalImages : IDisposable
{
    private readonly JsonFile<LocalImageFile> _file;
    private readonly SecretProtector _secrets;
    private readonly LocalImageServer _server;
    private readonly string _serverAddress;
    private ImageModelSettings? _settings;
    private string? _folder;

    public LocalImages(JsonFile<LocalImageFile> file, SecretProtector secrets, GpuGate gpu, IReadOnlyList<LocalChatRuntime> runtimes,
        LocalImageServer server, string serverAddress)
    {
        _server = server;
        _serverAddress = serverAddress;
        _file = file;
        _secrets = secrets;
        var kept = file.Load();
        _folder = kept.ServerFolder;
        if (kept.Model is { } saved)
        {
            saved.ApiKey = secrets.Unprotect(saved.ApiKey);
            _settings = saved;
        }
        Images = new ImageModelSetup(() => _settings, Save, new HttpClient { Timeout = TimeSpan.FromMinutes(10) }, () => runtimes, gpu, EnsureServerAsync);
    }

    public ImageModelSetup Images { get; }

    /// <summary>The folder of the stable-diffusion.cpp Soroto starts; null: none.</summary>
    public string? ServerFolder => string.IsNullOrEmpty(_folder) ? null : _folder;

    /// <summary>True while an sd-server started by Soroto runs.</summary>
    public bool ServerRunning => _server.IsRunning;

    /// <summary>The server or the image model changed (Soroto's window).</summary>
    public event Action? Changed;

    /// <summary>
    /// Soroto starts: stable-diffusion.cpp is looked for once when <paramref name="detect"/> (no folder kept, no other image model
    /// set), its server is started, the image model tested.
    /// </summary>
    public async Task StartAsync(bool detect, CancellationToken cancellationToken = default)
    {
        if (_folder is null && detect && _settings is null or { Preset: "sd-cpp" } && ImageServerInstall.Detect() is { } found)
        {
            await SetServerFolderAsync(found, cancellationToken);
            return;
        }
        await Images.CheckAsync(cancellationToken);
        Changed?.Invoke();
    }

    /// <summary>
    /// Sets the folder of stable-diffusion.cpp (null: Soroto no longer starts it) and starts its server. With no image model set
    /// yet, the best recommended model that is ready there becomes the one drawing.
    /// </summary>
    public async Task SetServerFolderAsync(string? folder, CancellationToken cancellationToken = default)
    {
        if (folder is not null && ImageServerInstall.Locate(folder) is null)
            throw new LocalizedException("Ce dossier ne contient pas stable-diffusion.cpp : il y faut sd-server (ou bin/sd-server) et un dossier models.",
                "This folder does not hold stable-diffusion.cpp: it needs sd-server (or bin/sd-server) and a models folder.");
        await _server.StopAsync();
        _folder = folder ?? "";
        Save(_settings);
        if (folder is not null && _settings is null)
        {
            var scan = await Images.ScanAsync(new ImageModelScanRequest(ImagePresets.StableDiffusionCpp.Id, _serverAddress), LocalMode.MachineLanguage, cancellationToken);
            var model = StableDiffusionCppModels.All.Select(m => scan.Models.FirstOrDefault(o => o.Id == m.Id)).FirstOrDefault(m => m is not null)
                ?? scan.Models.FirstOrDefault();
            await Images.SaveAsync(new ImageModelRequest(ImagePresets.StableDiffusionCpp.Id, _serverAddress, model?.Id, Width: model?.Width, Height: model?.Height),
                LocalMode.MachineLanguage, cancellationToken);
        }
        else
            await Images.CheckAsync(cancellationToken);
        Changed?.Invoke();
    }

    /// <summary>Before each call to the image model: the server Soroto manages is started when it does not answer.</summary>
    private async Task EnsureServerAsync(ImageModelSettings settings, CancellationToken cancellationToken)
    {
        if (settings.Preset == ImagePresets.StableDiffusionCpp.Id && ServerFolder is { } folder
            && Uri.TryCreate(settings.BaseUrl, UriKind.Absolute, out var address) && address.IsLoopback
            && ImageServerInstall.Locate(folder) is { } install)
            await _server.EnsureAsync(install, address.Port, settings.FreeGpu, cancellationToken);
    }

    private ImageSetupDto Managed(ImageSetupDto setup) => setup with { ServerManaged = ServerFolder is not null };

    public void Dispose() => _server.Dispose();

    private void Save(ImageModelSettings? settings)
    {
        _settings = settings;
        _file.Save(new LocalImageFile
        {
            ServerFolder = _folder,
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
        api.MapGet("/model", (HttpContext context, LocalImages images) => images.Managed(images.Images.Setup(Endpoints.LanguageOf(context))));
        api.MapPost("/model", async (ImageModelRequest request, HttpContext context, LocalImages images, CancellationToken ct) =>
            images.Managed(await images.Images.SaveAsync(request, Endpoints.LanguageOf(context), ct)));
        api.MapDelete("/model", (HttpContext context, LocalImages images) => images.Managed(images.Images.Delete(Endpoints.LanguageOf(context))));
        api.MapPost("/model/check", async (HttpContext context, LocalImages images, CancellationToken ct) =>
        {
            await images.Images.CheckAsync(ct);
            return images.Managed(images.Images.Setup(Endpoints.LanguageOf(context)));
        });
        api.MapPost("/scan", async (ImageModelScanRequest request, HttpContext context, LocalImages images, CancellationToken ct) =>
            await images.Images.ScanAsync(request, Endpoints.LanguageOf(context), ct));
    }
}
