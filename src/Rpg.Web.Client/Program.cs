using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Rpg.Web;

// The interface over the API of Rpg.Server, served from the same origin.
await WebAssemblyHostBuilder.CreateDefault(args).AddSorotoInterface().Build().RunAsync();
