using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Server;

/// <summary>
/// Hardening of the public server: rate limits (sign-in and invitations per address, game turns and content generation per
/// account), size limits (request bodies, hub messages, player inputs, imported content), HTTPS (HSTS, redirection), a known
/// reverse proxy only, security headers (CSP fit for Blazor WebAssembly) and error pages without details in Production.
/// Limits come from the configuration section "Limits" (defaults below).
/// </summary>
public static class Security
{
    public const string AuthPolicy = "auth";
    public const string TurnPolicy = "turns";
    public const string GenerationPolicy = "generation";

    /// <summary>Longest message a player may send to the GM (characters).</summary>
    public const int MaxInputLength = 4000;

    /// <summary>Largest content (world, campaign, adventure, package) pasted or imported (characters).</summary>
    public const int MaxContentLength = Rpg.Hosting.GameHost.MaxContentLength;

    public static void AddSecurity(this WebApplicationBuilder builder)
    {
        var limits = builder.Configuration.GetSection("Limits");
        long maxBody = limits.GetValue("MaxRequestBytes", 4L * 1024 * 1024);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = maxBody;
            kestrel.AddServerHeader = false;
        });

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, ct) =>
            {
                var language = Endpoints.LanguageOf(context.HttpContext);
                await context.HttpContext.Response.WriteAsJsonAsync(new ErrorResponse(language.Pick(
                    "Trop de demandes en peu de temps : patientez un peu avant de réessayer.",
                    "Too many requests in a short time: wait a little before trying again.")), ct);
            };
            // Sign-in, invitations, bridge tokens: per address (no account yet).
            options.AddPolicy(AuthPolicy, context => RateLimitPartition.GetFixedWindowLimiter(AddressOf(context), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.GetValue("AuthPerMinute", 10),
                Window = TimeSpan.FromMinutes(1),
            }));
            options.AddPolicy(TurnPolicy, context => RateLimitPartition.GetFixedWindowLimiter(AccountOrAddress(context), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.GetValue("TurnsPerMinute", 30),
                Window = TimeSpan.FromMinutes(1),
            }));
            options.AddPolicy(GenerationPolicy, context => RateLimitPartition.GetFixedWindowLimiter(AccountOrAddress(context), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limits.GetValue("GenerationsPerHour", 20),
                Window = TimeSpan.FromHours(1),
            }));
        });
        builder.Services.AddSingleton<HubTurnLimiter>();

        // Behind a reverse proxy (IIS, Caddy…): only the proxies listed are trusted for the client's address and scheme.
        if (builder.Configuration["ForwardedHeaders:KnownProxies"] is { Length: > 0 } proxies)
            builder.Services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.KnownProxies.Clear();
                options.KnownIPNetworks.Clear();
                foreach (var proxy in proxies.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
                    options.KnownProxies.Add(IPAddress.Parse(proxy));
            });
        builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(180));
    }

    private static string AddressOf(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static string AccountOrAddress(HttpContext context) =>
        Accounts.AccountIdOf(context.User) is { } id ? $"account:{id}" : $"address:{AddressOf(context)}";

    public static void UseSecurity(this WebApplication app)
    {
        if (app.Configuration["ForwardedHeaders:KnownProxies"] is { Length: > 0 })
            app.UseForwardedHeaders();
        if (!app.Environment.IsDevelopment())
        {
            // No details in Production: the error is logged, the client gets a generic message.
            app.UseExceptionHandler(errors => errors.Run(async context =>
            {
                var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
                app.Logger.LogError(error, "Unhandled error on {Method} {Path}", context.Request.Method, context.Request.Path);
                if (error is not null)
                    context.RequestServices.GetService<RecentErrors>()?.Add(Accounts.AccountIdOf(context.User) ?? 0, error);
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await context.Response.WriteAsJsonAsync(new ErrorResponse(Endpoints.LanguageOf(context).Pick(
                    "Erreur interne du serveur.", "Internal server error.")));
            }));
            app.UseHsts();
            app.Use(AddSecurityHeaders);
        }
        if (app.Configuration.GetValue("HttpsRedirect", false))
            app.UseHttpsRedirection();
    }

    /// <summary>
    /// CSP for Blazor WebAssembly: scripts from the site only, plus WebAssembly compilation ('wasm-unsafe-eval'); inline styles
    /// (loading bar, error banner); no frames, no plugins. Not in Development (debugging and hot reload inject scripts).
    /// </summary>
    private static Task AddSecurityHeaders(HttpContext context, Func<Task> next)
    {
        var headers = context.Response.Headers;
        headers.ContentSecurityPolicy = "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; "
            + "connect-src 'self'; font-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        return next();
    }
}

/// <summary>The same turn limit as the REST endpoints (<see cref="Security.TurnPolicy"/>), for the game hub's methods.</summary>
public sealed class HubTurnLimiter(IConfiguration configuration) : IDisposable
{
    private readonly PartitionedRateLimiter<int> _limiter = PartitionedRateLimiter.Create<int, int>(account =>
        RateLimitPartition.GetFixedWindowLimiter(account, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = configuration.GetSection("Limits").GetValue("TurnsPerMinute", 30),
            Window = TimeSpan.FromMinutes(1),
        }));

    /// <summary>False when the account played too many turns in the last minute.</summary>
    public bool TryAcquire(int accountId)
    {
        using var lease = _limiter.AttemptAcquire(accountId);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
