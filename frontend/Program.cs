using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Frontend;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Configure services: force HttpClient to use the backend URL so API calls reach the backend
// NOTE: adjust this URL to match the backend "Now listening on" output if different (http/https + port).
builder.Services.AddScoped(sp =>
{
    // Increase HttpClient timeout because LLM responses can be slow.
    return new System.Net.Http.HttpClient { BaseAddress = new Uri("http://localhost:5000"), Timeout = System.TimeSpan.FromSeconds(120) };
});
builder.Services.AddScoped<Frontend.Utils.ServerConnection>();

await builder.Build().RunAsync();
