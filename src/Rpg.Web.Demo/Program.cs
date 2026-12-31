using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Rpg.Core.Systems;
using Rpg.Hosting;
using Rpg.Systems.Lih99;
using Rpg.Systems.Lih99.Game;
using Rpg.Systems.Srd521;
using Rpg.Systems.Srd521.Game;
using Rpg.Web;
using Rpg.Web.Demo;

// Soroto in the browser alone: the API is answered in the page by the engine (DemoBackend), the visitor's games, characters and
// model settings are kept in the browser's storage (IndexedDB); the models are called from the page (an OpenAI-compatible
// server, or the Soroto bridge of the visitor's computer).
var builder = WebAssemblyHostBuilder.CreateDefault(args);

var systems = new RuleSystemRegistry().Register(Srd521System.Instance).Register(Lih99System.Instance);
foreach (var system in systems.All)
    system.Initialize();
var storage = new BrowserStorage();
var backend = new DemoBackend([Srd521GameRules.Instance, Lih99GameRules.Instance], systems, storage.Open, new PageModels(storage.Models, storage.SaveModels), storage.OpenImages);
// Turns are played by the engine in the page and streamed to the play page (no hub).
builder.AddSorotoInterface(backend.Api, ClientFeatures.BrowserDemo with { Downloads = builder.Configuration["Downloads"] }, new DemoTurns(backend), storage);

var host = builder.Build();
await storage.LoadAsync(systems.All.Select(s => s.Id));
// The models are tested while the interface starts (the LLM page shows the result; "Test again" asks once more).
_ = backend.Models.CheckAsync();
await host.RunAsync();
