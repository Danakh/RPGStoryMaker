using Microsoft.AspNetCore.SignalR;
using Rpg.AI;
using Rpg.Contracts;
using Rpg.Localization;
using Rpg.Server.Data;

namespace Rpg.Server;

/// <summary>
/// The player's models on the web page Tools: the state of their bridge, its modules, Server Test Model, the choice per role
/// (<c>/api/models</c>); the bridge's builds to download (<c>/api/bridge/downloads</c>, <c>/downloads/bridge/{platform}</c>);
/// "ModelsChanged" sent to the account's open pages (game hub) when its bridge connects, disconnects or changes its modules.
/// </summary>
public static class PlayerModels
{
    private static readonly TimeSpan ServerTestProbeTimeout = TimeSpan.FromSeconds(3);

    /// <summary>Configuration "BridgeDownloads", else publish\bridge next to the published server (publishBridge.bat).</summary>
    public static string DownloadsFolder(IConfiguration configuration, IHostEnvironment environment) =>
        configuration["BridgeDownloads"] is { Length: > 0 } folder ? folder : Path.GetFullPath(Path.Combine(environment.ContentRootPath, "..", "bridge"));

    private static readonly string[] Platforms = ["win-x64", "linux-x64", "osx-arm64", "osx-x64"];

    public static void MapPlayerModels(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        api.MapGet("/models", (HttpContext context, AccountModels models, AccountService accounts,
                ServerSettingsService serverSettings, IHttpClientFactory httpClients, IConfiguration configuration, CancellationToken ct) =>
            DescribeAsync(Accounts.AccountIdOf(context.User)!.Value, models, accounts, serverSettings, httpClients, configuration, ct, ImagesOf(context)));

        api.MapPost("/models/choice", async (ModelChoiceRequest request, HttpContext context, AccountModels models, AccountService accounts,
            ServerSettingsService serverSettings, IHttpClientFactory httpClients, IConfiguration configuration, CancellationToken ct) =>
        {
            var language = Endpoints.LanguageOf(context);
            if (!AccountModels.Roles.Contains(request.Role))
                return Results.BadRequest(new ErrorResponse(language.Pick($"Rôle inconnu : {request.Role}.", $"Unknown role: {request.Role}.")));
            if (request.Module is { Length: > 100 })
                return Results.BadRequest(new ErrorResponse(language.Pick("Identifiant de modèle trop long.", "Model id too long.")));
            var accountId = Accounts.AccountIdOf(context.User)!.Value;
            accounts.SetModelChoice(accountId, request.Role, request.Module);
            return Results.Ok(await DescribeAsync(accountId, models, accounts, serverSettings, httpClients, configuration, ct, ImagesOf(context)));
        });

        api.MapGet("/bridge/downloads", (IConfiguration configuration, IHostEnvironment environment) => Downloads(DownloadsFolder(configuration, environment)));

        // Account required (fallback policy): the bridge is only useful with an account of this server.
        app.MapGet("/downloads/bridge/{platform}", (string platform, IConfiguration configuration, IHostEnvironment environment) =>
            Downloads(DownloadsFolder(configuration, environment)).FirstOrDefault(d => d.Platform == platform) is { } download
                ? Results.File(Path.Combine(DownloadsFolder(configuration, environment), platform, download.FileName), "application/octet-stream", download.FileName)
                : Results.NotFound());
    }

    /// <summary>The builds found in the folder: &lt;folder&gt;/&lt;platform&gt;/soroto-bridge(.exe).</summary>
    public static IReadOnlyList<BridgeDownloadDto> Downloads(string folder) =>
        [.. Platforms
            .Select(platform => (platform, file: new FileInfo(Path.Combine(folder, platform, platform.StartsWith("win", StringComparison.Ordinal) ? "soroto-bridge.exe" : "soroto-bridge"))))
            .Where(p => p.file.Exists)
            .Select(p => new BridgeDownloadDto(p.platform, p.file.Name, p.file.Length))];

    internal static async Task<ModelsDto> DescribeAsync(int accountId, AccountModels models, AccountService accounts,
        ServerSettingsService serverSettings, IHttpClientFactory httpClients, IConfiguration configuration, CancellationToken ct, ImageModelDto? images = null)
    {
        var host = models.Modules.Find(accountId);
        var options = (host?.Modules ?? []).Select(m => new ModelOptionDto(m.Id, m.Name, m.Kind, m.Model, m.Ready, m.Problem)).ToList();
                if (models.OffersServerTestModel && await LoadedServerTestModelAsync(httpClients, Endpoints.ServerTestUrl(configuration, serverSettings), ct) is { } loaded)
            options.Add(new ModelOptionDto(ModelChoice.ServerTestModule, "Server Test Model", "server-test", loaded, true, null, ServerTest: true));
        var choices = accounts.ModelChoices(accountId);
        // Server Test Model counts only while a model is loaded in LM Studio (else the banner tells the player to use the bridge).
        bool testUsable = options.Any(o => o.ServerTest);
        var effective = models.Effective(accountId).ToDictionary(e => e.Key, e => e.Value == ModelChoice.ServerTestModule && !testUsable ? null : e.Value);
        return new ModelsDto(host is not null, host?.MachineName, options,
            AccountModels.Roles.ToDictionary(r => r, r => choices.GetValueOrDefault(r)), effective, models.Modules.Local,
            models.Modules is LocalModules { SwitchLmStudio: true }, images);
    }

    /// <summary>Local mode: the machine's image model (none on the public server).</summary>
    private static ImageModelDto? ImagesOf(HttpContext context) =>
        context.RequestServices.GetService<LocalImages>()?.Images.View(Endpoints.LanguageOf(context));

    private static async Task<string?> LoadedServerTestModelAsync(IHttpClientFactory httpClients, string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ServerTestProbeTimeout);
        try
        {
            using var http = httpClients.CreateClient();
            return (await ServerTestModelProvider.LoadedModelsAsync(http, url, timeout.Token)).FirstOrDefault();
        }
        catch (Exception ex) when (ex is LocalizedException or OperationCanceledException or HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>Tells the account's open pages that its models changed (bridge connected, gone, modules updated).</summary>
    public static void NotifyModelChanges(this WebApplication app)
    {
        var hub = app.Services.GetRequiredService<IHubContext<GameHub>>();
        app.Services.GetRequiredService<IModelModules>().Changed += accountId =>
            _ = hub.Clients.User(accountId.ToString(System.Globalization.CultureInfo.InvariantCulture)).SendAsync("ModelsChanged");
    }
}

/// <summary>SignalR users are accounts (claim <see cref="Accounts.AccountIdClaim"/>).</summary>
public sealed class AccountUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User.FindFirst(Accounts.AccountIdClaim)?.Value;
}
