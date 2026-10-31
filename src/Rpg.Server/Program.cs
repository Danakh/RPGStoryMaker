using Rpg.Core.Systems;
using Rpg.Server;
using Rpg.Systems.Srd521;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient();
builder.Services.AddSingleton<LlmSettingsStore>();

// Rule systems available in this build. Adding a system = referencing its project and registering it here.
var systems = new RuleSystemRegistry().Register(Srd521System.Instance);
foreach (var system in systems.All)
    system.Initialize();
builder.Services.AddSingleton(systems);

var app = builder.Build();

if (app.Environment.IsDevelopment())
    app.UseWebAssemblyDebugging();

// Serves the Blazor WebAssembly client (Rpg.Web, including _framework/) from the same origin as the API.
app.MapStaticAssets();

app.MapApi();
app.MapFallbackToFile("index.html");

app.Run();
