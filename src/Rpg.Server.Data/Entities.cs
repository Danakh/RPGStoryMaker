namespace Rpg.Server.Data;

// Tables of the server's database. Dates are UTC DateTimes: SQLite cannot compare DateTimeOffsets in queries.

/// <summary>A player account. The e-mail (normalized, see <see cref="AccountService.NormalizeEmail"/>) is the login.</summary>
public sealed class Account
{
    public int Id { get; set; }
    public required string Email { get; set; }
    public required string PasswordHash { get; set; }
    /// <summary>Language code of the interface ("fr", "en").</summary>
    public string Language { get; set; } = "fr";
    public DateTime CreatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public bool Disabled { get; set; }
    /// <summary>Failed sign-ins in a row (reset by a successful one).</summary>
    public int FailedLogins { get; set; }
    public DateTime? LockedUntil { get; set; }
    /// <summary>Changed with the password or when the account is disabled: every session cookie issued before stops working.</summary>
    public required string SecurityStamp { get; set; }
}

/// <summary>A single-use invitation link: the player chooses their password by opening it. Only the code's hash is stored.</summary>
public sealed class Invitation
{
    public int Id { get; set; }
    public required string Email { get; set; }
    public required string CodeHash { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
    /// <summary>Set when a newer invitation for the same e-mail replaced it, or when the administrator cancelled it.</summary>
    public DateTime? CancelledAt { get; set; }
}

/// <summary>A revocable token of the ORACLE bridge, obtained with the account's e-mail and password. Only its hash is stored.</summary>
public sealed class BridgeToken
{
    public int Id { get; set; }
    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public required string TokenHash { get; set; }
    public string MachineName { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}

/// <summary>The model an account uses for a role (gm, summarizer, author): a module of its bridge or Server Test Model.</summary>
public sealed class ModelChoice
{
    public const string ServerTestModule = "server-test";

    public int AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public required string Role { get; set; }
    /// <summary><see cref="ServerTestModule"/>, or the id of a module declared by the account's bridge.</summary>
    public required string Module { get; set; }
}

/// <summary>A setting of the server written by ORACLE Server (Server Test Model…), as a key and a text value.</summary>
public sealed class ServerSetting
{
    public required string Key { get; set; }
    public required string Value { get; set; }
}
