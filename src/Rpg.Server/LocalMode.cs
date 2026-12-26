using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Rpg.AI;
using Rpg.AI.Configuration;
using Rpg.Contracts;
using Rpg.Localization;
using Rpg.Server.Data;

namespace Rpg.Server;

/// <summary>
/// Soroto on the player's own machine (configuration <c>Mode: local</c>): the server listens on the loopback address only, every
/// request is the single local account (no invitation, no password), the database is created and migrated at start-up, and
/// the models are run by the server itself (<see cref="LocalModules"/>) instead of a bridge. The public server never registers
/// any of this (<see cref="IsOn"/> is false by default).
/// </summary>
public static class LocalMode
{
    public const string Scheme = "LocalAccount";

    /// <summary>The e-mail of the local account (never used to sign in: it has no password).</summary>
    public const string AccountEmail = "player@soroto.local";

    /// <summary>Default port of the local mode (configuration "Port").</summary>
    public const int DefaultPort = 5055;

    /// <summary>The language of the machine's interface (English unless it is French).</summary>
    public static Language MachineLanguage =>
        Languages.TryParse(System.Globalization.CultureInfo.CurrentUICulture.Name, out var language) ? language : Languages.Default;

    /// <summary>Configuration "Mode" is "local".</summary>
    public static bool IsOn(IConfiguration configuration) =>
        string.Equals(configuration["Mode"], "local", StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder of the local mode's own data: configuration "DataFolder", else %APPDATA%\Soroto\local.</summary>
    public static string DataFolder(IConfiguration configuration) =>
        configuration["DataFolder"] is { Length: > 0 } folder ? folder : JsonFile<LocalModelSettings>.ApplicationFolder("local");

    /// <summary>
    /// Local defaults: loopback address only (whatever the configuration says), database and saves in the data folder unless
    /// set, the local account, the machine's models.
    /// </summary>
    public static void AddLocalMode(this WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        var folder = DataFolder(configuration);
        var defaults = new Dictionary<string, string?>();
        if (string.IsNullOrEmpty(configuration["Database"]))
            defaults["Database"] = Path.Combine(folder, SorotoDatabase.FileName);
        if (string.IsNullOrEmpty(configuration["Saves"]))
            defaults["Saves"] = Path.Combine(folder, "saves");
        if (string.IsNullOrEmpty(configuration["AdminSettingsFile"]))
            defaults["AdminSettingsFile"] = Path.Combine(folder, "admin-settings.json");
        configuration.AddInMemoryCollection(defaults);

        // Nobody else on the network can reach it: the local account opens everything.
        builder.WebHost.UseUrls($"http://127.0.0.1:{configuration.GetValue("Port", DefaultPort)}");

        builder.Services.AddSingleton<LocalAccount>();
        builder.Services.AddSingleton(_ => new LocalModules(
            new JsonFile<LocalModelSettings>(configuration["LocalModels"] is { Length: > 0 } file ? file : Path.Combine(folder, "models.json")),
            new SecretProtector(folder, SystemKeychain.ForThisSystem())));
        builder.Services.AddSingleton<IModelModules>(provider => provider.GetRequiredService<LocalModules>());
        // The machine's image model (portraits), in images.json; it unloads LM Studio and Ollama while drawing.
        builder.Services.AddSingleton(provider => new LocalImages(new JsonFile<LocalImageFile>(Path.Combine(folder, "images.json")),
            new SecretProtector(folder, SystemKeychain.ForThisSystem()), provider.GetRequiredService<LocalModules>().Gpu,
            [new(LocalRuntimeKind.LmStudio, RuntimeAddress(configuration, "LmStudio", LlmPresets.LmStudio.BaseUrl)),
             new(LocalRuntimeKind.Ollama, RuntimeAddress(configuration, "Ollama", LlmPresets.Ollama.BaseUrl))],
            new LocalImageServer(PageOrigins(configuration)), RuntimeAddress(configuration, "ImageServer", ImagePresets.StableDiffusionCpp.BaseUrl)));
        builder.Services.AddSingleton<Rpg.Hosting.IImageModels>(provider => provider.GetRequiredService<LocalImages>().Images);
        // The assistant's downloads and loads: LM Studio and Ollama at their usual addresses (configuration "LocalRuntimes:*" for tests).
        builder.Services.AddSingleton(provider => new LocalInstalls(LocalModules.RuntimeControl,
            RuntimeAddress(configuration, "LmStudio", LlmPresets.LmStudio.BaseUrl),
            RuntimeAddress(configuration, "Ollama", LlmPresets.Ollama.BaseUrl),
            provider.GetRequiredService<LocalModules>()));
        // The daily look for a newer GitHub Release (configuration "Repository", set by soroto; none: no check).
        if (configuration["Repository"] is { Length: > 0 } repository)
            builder.Services.AddSingleton(_ => new UpdateCheck(new JsonFile<UpdateState>(Path.Combine(folder, "update.json")), repository,
                SorotoVersion.Current, () => new HttpClient()));
        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, LocalAccountHandler>(Scheme, null);
        builder.Services.Configure<AuthenticationOptions>(options =>
        {
            options.DefaultScheme = Scheme;
            options.DefaultAuthenticateScheme = Scheme;
            options.DefaultChallengeScheme = Scheme;
        });
    }

    /// <summary>Soroto's pages in the browser (its site, GitHub Pages): they may call the image server Soroto starts, as one started by hand.</summary>
    private static IReadOnlyList<string> PageOrigins(IConfiguration configuration)
    {
        var origins = new List<string>();
        if (Uri.TryCreate(configuration["Site"], UriKind.Absolute, out var site))
            origins.Add(site.GetLeftPart(UriPartial.Authority));
        if (configuration["Repository"] is { Length: > 0 } repository)
            origins.Add($"https://{repository.Split('/')[0].ToLowerInvariant()}.github.io");
        return origins;
    }

    /// <summary>Configuration "LocalRuntimes:LmStudio|Ollama|ImageServer" (tests), else the usual address.</summary>
    private static string RuntimeAddress(IConfiguration configuration, string runtime, string fallback) =>
        configuration[$"LocalRuntimes:{runtime}"] is { Length: > 0 } address ? address : fallback;

    /// <summary>Creates or updates the database, then the local account; looks for the machine's models on a first start.</summary>
    public static void PrepareLocalMode(this WebApplication app)
    {
        app.Services.GetRequiredService<SorotoDatabase>().Migrate();
        var account = app.Services.GetRequiredService<LocalAccount>();
        account.Ensure();
        var modules = app.Services.GetRequiredService<LocalModules>();
        modules.AccountId = account.Id;
        _ = modules.StartAsync(app.Services.GetRequiredService<IHttpClientFactory>());
        _ = StartImagesAsync(app.Services.GetRequiredService<LocalImages>(), app.Configuration.GetValue("DetectImageServer", false), app.Logger);
        if (app.Services.GetService<UpdateCheck>() is { } updates)
            _ = updates.CheckAsync(DateTimeOffset.Now);
    }

    private static async Task StartImagesAsync(LocalImages images, bool detect, ILogger logger)
    {
        try
        {
            await images.StartAsync(detect);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Portraits are optional: Soroto starts without them.
            logger.LogWarning(ex, "The image server could not be started.");
        }
    }

    /// <summary>The single account of the local mode, created on the first start.</summary>
    public sealed class LocalAccount(AccountService accounts)
    {
        private Account? _account;

        public int Id => (_account ?? Ensure()).Id;

        public Account Ensure() => _account ??= accounts.EnsureAccount(AccountEmail, LocalMode.MachineLanguage);

        /// <summary>The account as it is now (security stamp, language).</summary>
        public Account Current => accounts.Find(Id) ?? throw new InvalidOperationException("The local account is gone.");
    }

    /// <summary>
    /// Every request from this machine is the local account. A request from elsewhere (impossible on the loopback address,
    /// checked anyway) gets nothing.
    /// </summary>
    private sealed class LocalAccountHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
        LocalAccount account) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!AdminAccess.IsLocal(Context))
                return Task.FromResult(AuthenticateResult.NoResult());
            var current = account.Current;
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(Accounts.AccountIdClaim, current.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                new Claim(ClaimTypes.Email, current.Email),
                new Claim(Accounts.StampClaim, current.SecurityStamp),
            ], LocalMode.Scheme));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, LocalMode.Scheme)));
        }

        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }
    }
}

/// <summary>The models set up on this machine for the local mode (file models.json of the data folder).</summary>
public sealed class LocalModelSettings
{
    public List<ModelSettings> Modules { get; set; } = [];

    /// <summary>The machine was searched for models once (first start): an emptied list stays empty.</summary>
    public bool Detected { get; set; }

    /// <summary>
    /// Roles using different LM Studio models: before each call Soroto has LM Studio load the one it needs (and unload the others)
    /// (<see cref="LmStudioSwitchingProvider"/>).
    /// </summary>
    public bool SwitchLmStudio { get; set; }
}

/// <summary>
/// The models of the local mode: set up in the Soroto window (or found on the machine at the first start), tested in the
/// background (ready or not, and why), called by the server itself.
/// </summary>
public sealed class LocalModules(JsonFile<LocalModelSettings> file, SecretProtector secrets) : IModelModules
{
    private readonly ConcurrentDictionary<string, (bool Ready, string? Problem)> _readiness = new();

    /// <summary>Asks LM Studio or Ollama to load or download a model: that takes a while, past the default 100 s limit.</summary>
    internal static readonly HttpClient RuntimeControl = new() { Timeout = TimeSpan.FromMinutes(15) };
    private LocalModelSettings _settings = file.Load();
    private IHttpClientFactory? _http;

    public bool Local => true;

    /// <summary>The graphics card shared by the machine's chat models and its image model (<see cref="LocalImages"/>).</summary>
    public GpuGate Gpu { get; } = new();

    /// <summary>The local account (the only one to which these models belong).</summary>
    public int AccountId { get; set; }

    /// <summary>The secrets of the models (API keys), for the Soroto window's form.</summary>
    public SecretProtector Secrets => secrets;

    public IReadOnlyList<ModelSettings> Settings => _settings.Modules;

    public event Action<int>? Changed;

    /// <summary>First start: the models found on the machine; then every model is tested.</summary>
    public async Task StartAsync(IHttpClientFactory http, CancellationToken cancellationToken = default)
    {
        _http = http;
        if (!_settings.Detected)
        {
            var found = await ModelDetection.DetectAsync(() => new HttpClient(), cancellationToken);
            _settings = new LocalModelSettings { Modules = [.. _settings.Modules, .. found.Where(f => _settings.Modules.All(m => m.Name != f.Name))], Detected = true, SwitchLmStudio = _settings.SwitchLmStudio };
            file.Save(_settings);
        }
        await CheckAsync(cancellationToken);
    }

    /// <summary>Saves the models (from the Soroto window) and tests them again.</summary>
    public Task SaveAsync(IReadOnlyList<ModelSettings> modules)
    {
        _settings = new LocalModelSettings { Modules = [.. modules], Detected = true, SwitchLmStudio = _settings.SwitchLmStudio };
        file.Save(_settings);
        foreach (var id in _readiness.Keys.Where(id => modules.All(m => m.Id != id)))
            _readiness.TryRemove(id, out _);
        Changed?.Invoke(AccountId);
        return CheckAsync();
    }

    /// <summary>Whether Soroto switches the model loaded in LM Studio for roles using different ones.</summary>
    public bool SwitchLmStudio => _settings.SwitchLmStudio;

    public void SetSwitchLmStudio(bool enabled)
    {
        _settings = new LocalModelSettings { Modules = _settings.Modules, Detected = _settings.Detected, SwitchLmStudio = enabled };
        file.Save(_settings);
        Changed?.Invoke(AccountId);
    }

    /// <summary>Adds a model (first-run assistant) and tests every model.</summary>
    public Task AddAsync(ModelSettings module) => SaveAsync([.. Settings, module]);

    /// <summary>Searches the machine again (<see cref="ModelDetection"/>) and adds the models not set up yet (same name, or same type and model).</summary>
    public async Task<(int Found, int Added)> DetectAsync(CancellationToken cancellationToken = default)
    {
        var found = await ModelDetection.DetectAsync(() => new HttpClient(), cancellationToken);
        var added = found.Where(f => Settings.All(m => m.Name != f.Name && !(m.Preset == f.Preset && m.Model == f.Model))).ToList();
        if (added.Count > 0)
            await SaveAsync([.. Settings, .. added]);
        return (found.Count, added.Count);
    }

    /// <summary>Tests every model (server running, model loaded, Claude Code logged in…).</summary>
    public async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        var checks = Settings.Select(async m =>
        {
            var diagnosis = await LlmDiagnostics.CheckAsync(m.ToOptions(secrets), () => new HttpClient(), cancellationToken);
            return (m.Id, diagnosis.Ok, Problem: diagnosis.Error);
        }).ToList();
        foreach (var (id, ok, problem) in await Task.WhenAll(checks))
            _readiness[id] = (ok, problem is null ? null : problem[LocalMode.MachineLanguage]);
        Changed?.Invoke(AccountId);
    }

    /// <summary>The state found by the last test of a model (null: not tested yet).</summary>
    public (bool Ready, string? Problem)? Readiness(string moduleId) => _readiness.TryGetValue(moduleId, out var r) ? r : null;

    public ModuleHost? Find(int accountId) => new(Environment.MachineName, [.. Settings.Select(m =>
    {
        var (ready, problem) = _readiness.GetValueOrDefault(m.Id, (true, null));
        return new BridgeModuleDto(m.Id, m.DisplayName, m.Preset, m.Model, Ready: ready, Problem: problem, ContextTokens: m.ContextTokens, AdultContent: m.AdultContent);
    })]);

    public ILlmProvider Provider(int accountId, string module)
    {
        var settings = Settings.FirstOrDefault(m => m.Id == module) ?? throw new LlmException(
            $"Le modèle « {module} » n’existe plus : choisissez-en un autre dans la page LLM.",
            $"The model \"{module}\" no longer exists: choose another one on the LLM page.", failure: LlmFailure.NotFound);
        var provider = LlmProviderFactory.Create(settings.ToOptions(secrets), _http?.CreateClient() ?? new HttpClient());
        if (SwitchLmStudio && settings.Preset == LlmPresets.LmStudio.Id)
            provider = new LmStudioSwitchingProvider(provider, RuntimeControl, settings.BaseUrl, settings.Model, settings.ContextTokens);
        // A portrait being drawn holds the graphics card: the chat calls wait for it (LocalImages).
        return new GpuGatedProvider(provider, Gpu);
    }
}
