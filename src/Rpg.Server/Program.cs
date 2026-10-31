using Rpg.Server;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpClient();
builder.Services.AddSingleton<LlmSettingsStore>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
    app.UseWebAssemblyDebugging();

// Serves the Blazor WebAssembly client (Rpg.Web, including _framework/) from the same origin as the API.
app.MapStaticAssets();

app.MapApi();
app.MapFallbackToFile("index.html");

app.Run();
