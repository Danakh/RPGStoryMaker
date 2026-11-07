using System.Globalization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Rpg.Web;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// The API is served by Rpg.Server from the same origin. LLM calls can be slow on local hardware.
var http = new HttpClient
{
    BaseAddress = new Uri(builder.HostEnvironment.BaseAddress),
    Timeout = TimeSpan.FromMinutes(10),
};
var language = new UiLanguage(http);
language.InitializeFrom(CultureInfo.CurrentUICulture.Name);

builder.Services.AddSingleton(http);
builder.Services.AddSingleton(language);
builder.Services.AddSingleton<ApiClient>();
builder.Services.AddSingleton<LlmStatusService>();
builder.Services.AddSingleton<AdminService>();

await builder.Build().RunAsync();
