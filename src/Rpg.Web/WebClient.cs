using System.Globalization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Rpg.Web;

/// <summary>Start-up of the web interface, shared by the applications hosting it.</summary>
public static class WebClient
{
    /// <summary>
    /// Registers the interface and its services. The API is reached through <c>HttpClient</c>: the server from the same origin
    /// (the session cookie goes with every request), or <paramref name="api"/> (the browser demo answers it in the page itself).
    /// </summary>
    /// <param name="turns">Plays the turns of the games in the page (the browser demo); null: the game hub or the API does.</param>
    /// <param name="saves">The saves kept in the browser, required with <see cref="ClientFeatures.Demo"/>; null: a server keeps them.</param>
    public static WebAssemblyHostBuilder AddSorotoInterface(this WebAssemblyHostBuilder builder, HttpMessageHandler? api = null,
        ClientFeatures? features = null, IGameTurns? turns = null, IPageSaves? saves = null)
    {
        builder.RootComponents.Add<App>("#app");
        builder.RootComponents.Add<HeadOutlet>("head::after");

        // LLM calls can be slow on local hardware.
        var unauthorized = new UnauthorizedHandler();
        if (api is not null)
            unauthorized.InnerHandler = api;
        var http = new HttpClient(unauthorized)
        {
            BaseAddress = new Uri(builder.HostEnvironment.BaseAddress),
            Timeout = TimeSpan.FromMinutes(10),
        };
        var language = new UiLanguage(http);
        language.InitializeFrom(CultureInfo.CurrentUICulture.Name);
        var session = new SessionService(http, language);
        unauthorized.OnUnauthorized = session.Expired;

        builder.Services.AddSingleton(features ?? ClientFeatures.Server);
        builder.Services.AddSingleton(http);
        builder.Services.AddSingleton(language);
        builder.Services.AddSingleton(session);
        builder.Services.AddSingleton<ApiClient>();
        builder.Services.AddSingleton<ActiveSystem>();
        builder.Services.AddSingleton<ModelsService>();
        builder.Services.AddSingleton<AdminService>();
        builder.Services.AddSingleton<RunningTurns>();
        var hub = (features ?? ClientFeatures.Server).LiveUpdates ? new Uri(http.BaseAddress, "hubs/game") : null;
        builder.Services.AddSingleton(services => new GameTurnClient(services.GetRequiredService<ApiClient>(), language, hub, turns));
        if (saves is not null)
            builder.Services.AddSingleton(saves);
        builder.Services.AddSingleton<OpenGames>();
        builder.Services.AddSingleton<StoryDraft>();
        builder.Services.AddSingleton<FightDraft>();
        builder.Services.AddSingleton<LibrarySelection>();
        return builder;
    }
}
