namespace Rpg.Contracts;

// ---- Accounts (cookie session for the web, bearer token for the Soroto bridge) ----

/// <summary>The session of the browser: signed in or not, and as whom. <paramref name="Local"/>: Soroto runs on this machine (local mode): signed in as the machine's account, no sign-out nor password.</summary>
public sealed record SessionDto(bool SignedIn, string? Email = null, string? Language = null, bool Local = false);

public sealed record SignInRequest(string Email, string Password);

/// <summary>The code of an invitation link (the part after "#" in /invite#code: it never appears in a URL sent to the server).</summary>
public sealed record InvitationCodeRequest(string Code);

/// <param name="State">"valid", "unknown", "used", "cancelled" or "expired".</param>
/// <param name="Message">Why the link cannot be used, in the request's language (null when valid).</param>
public sealed record InvitationDto(string State, string? Email, string? Message);

public sealed record AcceptInvitationRequest(string Code, string Password);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>The bridge exchanges the account's e-mail and password for a revocable token.</summary>
public sealed record BridgeTokenRequest(string Email, string Password, string MachineName);

public sealed record BridgeTokenDto(string Token, DateTime ExpiresAt);

/// <summary>What the bridge's token stands for.</summary>
public sealed record BridgeSessionDto(string Email);
