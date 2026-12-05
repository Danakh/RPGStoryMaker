using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.JSInterop;
using Rpg.Core.Systems;
using Rpg.Hosting;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Game;
using Rpg.Web;
using Rpg.Web.Demo;

// Soroto in the browser alone: the API is answered in the page by the engine (DemoBackend), the visitor's games, characters and
// model settings are kept in the browser's storage (IndexedDB); the models are called from the page (an OpenAI-compatible
// server, or the Soroto bridge of the visitor's computer).
var builder = WebAssemblyHostBuilder.CreateDefault(args);

var systems = new RuleSystemRegistry().Register(Srd521System.Instance);
foreach (var system in systems.All)
    system.Initialize();
var storage = new BrowserStorage();
var backend = new DemoBackend([Srd521GameRules.Instance], systems, storage.Open,
    (walkthrough, noAuthor) => new PageModels(walkthrough, noAuthor, storage.Models, storage.SaveModels));
builder.AddSorotoInterface(backend.Api, ClientFeatures.BrowserDemo with
{
    SuggestedAdventure = "wisp-lantern",
    Downloads = builder.Configuration["Downloads"],
});

var host = builder.Build();
await storage.LoadAsync(host.Services.GetRequiredService<IJSRuntime>(), systems.All.Select(s => s.Id));
// The models are tested while the interface starts (the Tools page shows the result; "Test again" asks once more).
_ = backend.Models.CheckAsync();
await host.RunAsync();
