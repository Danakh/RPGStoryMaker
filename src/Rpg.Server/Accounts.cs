using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Rpg.Contracts;
using Rpg.Localization;
using Rpg.Server.Data;

namespace Rpg.Server;

/// <summary>
/// Accounts on the server: the web client signs in with a cookie (same origin, HttpOnly, SameSite=Strict, Secure in HTTPS),
/// the Soroto bridge with a bearer token. Every endpoint requires a signed-in browser unless it allows anonymous access
/// (<see cref="AuthorizationOptions.FallbackPolicy"/>); a bridge token only opens the endpoints of the <see cref="BridgePolicy"/>.
/// </summary>
public static class Accounts
{
    public const string BridgeScheme = "Bridge";
    public const string BridgePolicy = "Bridge";
    public const string AccountIdClaim = "soroto:account";
    public const string StampClaim = "soroto:stamp";

    /// <summary>What to do when the database is missing or outdated (until Soroto Server does it).</summary>
    public const string HowToFixDatabase =
        "Create or update it with Soroto Server, or with: Rpg.Server db migrate (from the sources: dotnet run --project src/Rpg.Server -- db migrate).";

    /// <summary>Configuration "Database" (path of the SQLite file), else data/soroto.db under the content root.</summary>
    public static SorotoDatabase Database(IConfiguration configuration, IHostEnvironment environment) =>
        new(configuration["Database"] is { Length: > 0 } path ? path : Path.Combine(environment.ContentRootPath, "data", SorotoDatabase.FileName));

    /// <param name="local">Local mode: every request is the local account (<see cref="LocalMode"/>) instead of a signed-in browser.</param>
    public static void AddAccounts(this IServiceCollection services, bool local = false)
    {
        services.AddSingleton(provider => Database(provider.GetRequiredService<IConfiguration>(), provider.GetRequiredService<IHostEnvironment>()));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(provider => new AccountService(provider.GetRequiredService<SorotoDatabase>(), provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton(provider => new ServerSettingsService(provider.GetRequiredService<SorotoDatabase>()));

        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(options =>
            {
                options.Cookie.Name = "soroto.session";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                options.ExpireTimeSpan = TimeSpan.FromDays(30);
                options.SlidingExpiration = true;
                // An API answers 401/403: the web client shows its own sign-in page.
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
                // A changed password, a disabled or deleted account end the sessions opened before.
                options.Events.OnValidatePrincipal = async context =>
                {
                    var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountService>();
                    if (AccountIdOf(context.Principal) is not { } id
                        || accounts.Find(id) is not { Disabled: false } account
                        || account.SecurityStamp != context.Principal!.FindFirstValue(StampClaim))
                    {
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    }
                };
            })
            .AddScheme<AuthenticationSchemeOptions, BridgeTokenHandler>(BridgeScheme, null);

        services.AddAuthorization(options =>
        {
            options.FallbackPolicy = new AuthorizationPolicyBuilder(local ? LocalMode.Scheme : CookieAuthenticationDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .Build();
            options.AddPolicy(BridgePolicy, policy => policy.AddAuthenticationSchemes(BridgeScheme).RequireAuthenticatedUser());
        });
    }

    public static int? AccountIdOf(ClaimsPrincipal? user) =>
        int.TryParse(user?.FindFirstValue(AccountIdClaim), out var id) ? id : null;

    private static ClaimsPrincipal Principal(Account account, string scheme) => new(new ClaimsIdentity(
        [
            new Claim(AccountIdClaim, account.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new Claim(ClaimTypes.Email, account.Email),
            new Claim(StampClaim, account.SecurityStamp),
        ], scheme));

    private static Task SignInAsync(HttpContext context, Account account) =>
        context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Principal(account, CookieAuthenticationDefaults.AuthenticationScheme),
            new AuthenticationProperties { IsPersistent = true });

    private static SessionDto SessionOf(Account account, bool local = false) => new(true, account.Email, account.Language, local);

    public static void MapAccounts(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth");
        auth.MapGet("/session", (HttpContext context, AccountService accounts, IConfiguration configuration) =>
            AccountIdOf(context.User) is { } id && accounts.Find(id) is { } account ? SessionOf(account, LocalMode.IsOn(configuration)) : new SessionDto(false))
            .AllowAnonymous();

        auth.MapPost("/sign-in", async (SignInRequest request, HttpContext context, AccountService accounts, ILoggerFactory logs) =>
        {
            var result = accounts.SignIn(request.Email ?? "", request.Password ?? "");
            LogSignIn(logs, context, request.Email, result, context.Request.Path.Value!.EndsWith("bridge-token", StringComparison.Ordinal) ? "bridge" : "web");
            if (!result.Succeeded)
                return Error(context, result.Error!);
            await SignInAsync(context, result.Account!);
            return Results.Ok(SessionOf(result.Account!));
        }).AllowAnonymous().RequireRateLimiting(Security.AuthPolicy);

        auth.MapPost("/sign-out", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok(new SessionDto(false));
        }).AllowAnonymous();

        // The invitation code travels in the body (the link holds it after "#": never in a URL the server sees).
        auth.MapPost("/invitation", (InvitationCodeRequest request, HttpContext context, AccountService accounts) =>
        {
            var check = accounts.CheckInvitation(request.Code ?? "");
            return Results.Ok(new InvitationDto(check.State.ToString().ToLowerInvariant(), check.State == InvitationState.Valid ? check.Email : null,
                InvitationMessage(check.State)?[Endpoints.LanguageOf(context)]));
        }).AllowAnonymous().RequireRateLimiting(Security.AuthPolicy);

        auth.MapPost("/invitation/accept", async (AcceptInvitationRequest request, HttpContext context, AccountService accounts, ILoggerFactory logs) =>
        {
            try
            {
                var account = accounts.AcceptInvitation(request.Code ?? "", request.Password ?? "", Endpoints.LanguageOf(context));
                logs.CreateLogger("Rpg.Server.Accounts").LogInformation("Account created from an invitation: {Email} from {Address}", account.Email, context.Connection.RemoteIpAddress);
                await SignInAsync(context, account);
                return Results.Ok(SessionOf(account));
            }
            catch (LocalizedException ex)
            {
                return Error(context, ex.Text);
            }
        }).AllowAnonymous().RequireRateLimiting(Security.AuthPolicy);

        auth.MapPost("/password", async (ChangePasswordRequest request, HttpContext context, AccountService accounts) =>
        {
            try
            {
                var account = accounts.ChangePassword(AccountIdOf(context.User)!.Value, request.CurrentPassword ?? "", request.NewPassword ?? "");
                // The new security stamp ends the other sessions: this one gets a new cookie.
                await SignInAsync(context, account);
                return Results.Ok(SessionOf(account));
            }
            catch (LocalizedException ex)
            {
                return Error(context, ex.Text);
            }
        });

        // The Soroto bridge: e-mail + password → a revocable token (same lockout as the web sign-in).
        auth.MapPost("/bridge-token", (BridgeTokenRequest request, HttpContext context, AccountService accounts, ILoggerFactory logs) =>
        {
            var result = accounts.SignIn(request.Email ?? "", request.Password ?? "");
            LogSignIn(logs, context, request.Email, result, context.Request.Path.Value!.EndsWith("bridge-token", StringComparison.Ordinal) ? "bridge" : "web");
            if (!result.Succeeded)
                return Error(context, result.Error!);
            var issued = accounts.IssueBridgeToken(result.Account!.Id, request.MachineName ?? "");
            return Results.Ok(new BridgeTokenDto(issued.Token, issued.Record.ExpiresAt));
        }).AllowAnonymous().RequireRateLimiting(Security.AuthPolicy);

        // Checked by the bridge before signing in: "update the bridge" without having to connect.
        api.MapGet("/bridge/version", () => new BridgeServerInfoDto(BridgeProtocol.Version, BridgeProtocol.MinimumVersion)).AllowAnonymous();
        var bridge = api.MapGroup("/bridge").RequireAuthorization(BridgePolicy);
        bridge.MapGet("/session", (HttpContext context) => new BridgeSessionDto(context.User.FindFirstValue(ClaimTypes.Email) ?? ""));
    }

    /// <summary>Connection log: who, from where, through what, and the outcome (never the password).</summary>
    private static void LogSignIn(ILoggerFactory logs, HttpContext context, string? email, SignInResult result, string through)
    {
        var logger = logs.CreateLogger("Rpg.Server.Accounts");
        if (result.Succeeded)
            logger.LogInformation("Sign-in ({Through}) of {Email} from {Address}", through, result.Account!.Email, context.Connection.RemoteIpAddress);
        else
            logger.LogWarning("Sign-in ({Through}) refused for {Email} from {Address}: {Reason}", through, AccountService.NormalizeEmail(email ?? ""),
                context.Connection.RemoteIpAddress, result.Error!.English);
    }

    private static LocalizedText? InvitationMessage(InvitationState state) => state switch
    {
        InvitationState.Unknown => new("Ce lien d’invitation n’est pas valide : vérifiez qu’il a été copié en entier.", "This invitation link is not valid: check that it was copied entirely."),
        InvitationState.Used => new("Ce lien d’invitation a déjà servi : connectez-vous avec votre mot de passe.", "This invitation link was already used: sign in with your password."),
        InvitationState.Cancelled => new("Ce lien d’invitation a été remplacé ou annulé : demandez-en un nouveau à l’administrateur.", "This invitation link was replaced or cancelled: ask the administrator for a new one."),
        InvitationState.Expired => new("Ce lien d’invitation a expiré : demandez-en un nouveau à l’administrateur.", "This invitation link has expired: ask the administrator for a new one."),
        _ => null,
    };

    private static IResult Error(HttpContext context, LocalizedText error) =>
        Results.BadRequest(new ErrorResponse(error[Endpoints.LanguageOf(context)]));

    /// <summary>
    /// "Authorization: Bearer &lt;token&gt;" (or "access_token" in the query of the bridge hub: WebSockets cannot send headers)
    /// → the account of a valid bridge token.
    /// </summary>
    private sealed class BridgeTokenHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, AccountService accounts)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            string? token = null;
            var header = Request.Headers.Authorization.ToString();
            if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                token = header["Bearer ".Length..].Trim();
            else if (Request.Path.StartsWithSegments("/hubs/bridge"))
                token = Request.Query["access_token"];
            if (string.IsNullOrEmpty(token))
                return Task.FromResult(AuthenticateResult.NoResult());
            return Task.FromResult(accounts.AuthenticateBridge(token) is { } account
                ? AuthenticateResult.Success(new AuthenticationTicket(Principal(account, BridgeScheme), BridgeScheme))
                : AuthenticateResult.Fail("Invalid, revoked or expired bridge token."));
        }
    }
}
