using Rpg.Contracts;
using Rpg.Core.Systems;
using Rpg.Game.Rules;
using Rpg.Server;
using Rpg.Server.Data;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Game;

var builder = WebApplication.CreateBuilder(args);

// Administration commands (database, invitations) instead of running the server.
if (ServerCommands.IsCommand(args))
    return ServerCommands.Run(args, builder.Configuration, builder.Environment);

builder.Services.AddHttpClient();
// Hub messages: a player's message is small; a bridge returns whole model answers (generated content can be long).
builder.Services.AddSignalR()
    .AddHubOptions<GameHub>(options => options.MaximumReceiveMessageSize = 64 * 1024)
    .AddHubOptions<BridgeHub>(options => options.MaximumReceiveMessageSize = 4 * 1024 * 1024);
// Rate and size limits, HTTPS, known proxy, security headers (Security.cs).
builder.AddSecurity();
// Player accounts (SQLite database): cookie for the web client, token for the ORACLE bridge; every route requires an account
// unless it allows anonymous access.
builder.Services.AddAccounts();
// Administration (only from the server's machine): settings, and the record of the model calls when it is on.
builder.Services.AddSingleton<AdminSettingsStore>();
builder.Services.AddSingleton<LlmTraceStore>();
builder.Services.AddSingleton<RecentErrors>();

// Rule systems available in this build. Adding a system = referencing its project and registering it here.
var systems = new RuleSystemRegistry().Register(Srd521System.Instance);
foreach (var system in systems.All)
    system.Initialize();
builder.Services.AddSingleton(systems);
// Game master loop support of the playable systems.
builder.Services.AddSingleton<IGameRules>(Srd521GameRules.Instance);
// Models of each account: its ORACLE bridge (connected to /hubs/bridge), else Server Test Model.
builder.Services.AddSingleton<BridgeRegistry>();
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

// The server does not start on a missing or outdated database: ORACLE Server (or "db migrate") creates and updates it.
app.Services.GetRequiredService<OracleDatabase>().EnsureReady(Accounts.HowToFixDatabase);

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
app.MapApi();
app.NotifyModelChanges();
app.MapHub<GameHub>(GameHub.Path);
app.MapHub<BridgeHub>(BridgeProtocol.HubPath).RequireAuthorization(Accounts.BridgePolicy);
app.MapFallbackToFile("index.html").AllowAnonymous();
// The default fallback skips paths that look like files: system ids contain dots ("srd-5.2.1").
app.MapFallbackToFile("play/{**path}", "index.html").AllowAnonymous();
app.MapFallbackToFile("characters/{**path}", "index.html").AllowAnonymous();
app.MapFallbackToFile("library/{**path}", "index.html").AllowAnonymous();

app.Run();
return 0;

/// <summary>Entry point, visible to the integration tests (WebApplicationFactory).</summary>
public partial class Program;
