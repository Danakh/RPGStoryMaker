using Rpg.Hosting;
using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Game.Rules;
using Rpg.Server.Data;
using Rpg.Systems.Hitloaw;
using Rpg.Systems.Hitloaw.Game;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Game;

namespace Rpg.Server;

/// <summary>
/// Builds the Soroto server: shared by its own <c>Program</c> (public server, development) and by the local Soroto launcher,
/// which hosts it in its own process. Configuration <c>Mode: local</c> = <see cref="LocalMode"/>.
/// </summary>
public static class ServerApplication
{
    public static WebApplication Build(WebApplicationBuilder builder)
    {
        bool local = LocalMode.IsOn(builder.Configuration);
        builder.Services.AddHttpClient();
        // Hub messages: a player's message is small; a bridge returns whole model answers (generated content can be long).
        builder.Services.AddSignalR()
            .AddHubOptions<GameHub>(options => options.MaximumReceiveMessageSize = 64 * 1024)
            .AddHubOptions<BridgeHub>(options => options.MaximumReceiveMessageSize = 4 * 1024 * 1024);
        // Rate and size limits, HTTPS, known proxy, security headers (Security.cs).
        builder.AddSecurity();
        // Player accounts (SQLite database): cookie for the web client, token for the Soroto bridge; every route requires an account
        // unless it allows anonymous access. Local mode: every request is the machine's account.
        builder.Services.AddAccounts(local);
        // Administration (only from the server's machine): settings, and the record of the model calls when it is on.
        builder.Services.AddSingleton<AdminSettingsStore>();
        builder.Services.AddSingleton<LlmTraceStore>();
        builder.Services.AddSingleton<RecentErrors>();

        // Rule systems available in this build. Adding a system = referencing its project and registering it here.
        var systems = new RuleSystemRegistry().Register(Srd521System.Instance).Register(HitloawSystem.Instance);
        foreach (var system in systems.All)
            system.Initialize();
        builder.Services.AddSingleton(systems);
        // Game master loop support of the playable systems.
        builder.Services.AddSingleton<IGameRules>(Srd521GameRules.Instance);
        builder.Services.AddSingleton<IGameRules>(HitloawGameRules.Instance);
        // Models of each account: its Soroto bridge (connected to /hubs/bridge), else Server Test Model; in local mode the machine's.
        builder.Services.AddSingleton<BridgeRegistry>();
        if (local)
            builder.AddLocalMode();
        else
            builder.Services.AddSingleton<IModelModules, BridgeModules>();
        builder.Services.AddSingleton<PlayerConnections>();
        builder.Services.AddSingleton<AccountModels>();
        builder.Services.AddSingleton<IAccountModels>(provider => provider.GetRequiredService<AccountModels>());
        builder.Services.AddSingleton<Microsoft.AspNetCore.SignalR.IUserIdProvider, AccountUserIdProvider>();
        // Games of the signed-in account: each request gets the GameHost of its account (the hub asks the factory itself).
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<GameHostFactory>();
        builder.Services.AddScoped(provider => provider.GetRequiredService<GameHostFactory>().For(
            Accounts.AccountIdOf(provider.GetRequiredService<IHttpContextAccessor>().HttpContext?.User)
            ?? throw new InvalidOperationException("Games are only reachable by a signed-in account.")));

        var app = builder.Build();

        // The public server does not start on a missing or outdated database: Soroto Server (or "db migrate") creates and updates it.
        // The local mode does it itself.
        if (local)
            app.PrepareLocalMode();
        else
            app.Services.GetRequiredService<SorotoDatabase>().EnsureReady(Accounts.HowToFixDatabase);

        app.UseSecurity();
        if (app.Environment.IsDevelopment())
            app.UseWebAssemblyDebugging();

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();

        // Serves the Blazor WebAssembly client (Rpg.Web, including _framework/) from the same origin as the API: anyone may load it,
        // it shows the sign-in page.
        app.MapStaticAssets().AllowAnonymous();

        app.MapPlayerModels();
        app.MapLocalSetup();
        app.MapApi();
        app.NotifyModelChanges();
        app.MapHub<GameHub>(GameHub.Path);
        app.MapHub<BridgeHub>(BridgeProtocol.HubPath).RequireAuthorization(Accounts.BridgePolicy);
        app.MapFallbackToFile("index.html").AllowAnonymous();
        // The default fallback skips paths that look like files: system ids contain dots ("srd-5.2.1").
        app.MapFallbackToFile("play/{**path}", "index.html").AllowAnonymous();
        app.MapFallbackToFile("characters/{**path}", "index.html").AllowAnonymous();
        app.MapFallbackToFile("library/{**path}", "index.html").AllowAnonymous();
        return app;
    }
}
