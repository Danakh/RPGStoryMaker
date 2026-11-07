using Rpg.Core.Systems;
using Rpg.Game.Rules;
using Rpg.Server;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Game;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient();
builder.Services.AddSignalR();
builder.Services.AddSingleton<LlmSettingsStore>();
// Administration (only from the server's machine): settings, and the record of the model calls when it is on.
builder.Services.AddSingleton<AdminSettingsStore>();
builder.Services.AddSingleton<LlmTraceStore>();

// Rule systems available in this build. Adding a system = referencing its project and registering it here.
var systems = new RuleSystemRegistry().Register(Srd521System.Instance);
foreach (var system in systems.All)
    system.Initialize();
builder.Services.AddSingleton(systems);
// Game master loop support of the playable systems.
builder.Services.AddSingleton<IGameRules>(Srd521GameRules.Instance);
builder.Services.AddSingleton<IGameMasterModels, SettingsGameMasterModels>();
builder.Services.AddSingleton<GameHost>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
    app.UseWebAssemblyDebugging();

// Serves the Blazor WebAssembly client (Rpg.Web, including _framework/) from the same origin as the API.
app.MapStaticAssets();

app.MapApi();
app.MapHub<GameHub>(GameHub.Path);
app.MapFallbackToFile("index.html");
// The default fallback skips paths that look like files: system ids contain dots ("srd-5.2.1").
app.MapFallbackToFile("play/{**path}", "index.html");
app.MapFallbackToFile("characters/{**path}", "index.html");
app.MapFallbackToFile("library/{**path}", "index.html");

app.Run();

/// <summary>Entry point, visible to the integration tests (WebApplicationFactory).</summary>
public partial class Program;
