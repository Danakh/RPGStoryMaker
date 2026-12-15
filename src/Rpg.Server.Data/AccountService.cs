using System.Buffers.Text;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Rpg.Localization;

namespace Rpg.Server.Data;

public enum InvitationState
{
    Valid,
    Unknown,
    Used,
    /// <summary>Replaced by a newer invitation for the same e-mail, or cancelled by the administrator.</summary>
    Cancelled,
    Expired,
}

/// <summary>A new invitation and its code: the code is only known here (the database keeps its hash).</summary>
public sealed record CreatedInvitation(Invitation Invitation, string Code);

public sealed record InvitationCheck(InvitationState State, string? Email);

/// <summary>A new bridge token: the token is only known here (the database keeps its hash).</summary>
public sealed record IssuedBridgeToken(BridgeToken Record, string Token);

/// <summary>The result of a sign-in: the account, or the error to show.</summary>
public sealed record SignInResult(Account? Account, LocalizedText? Error)
{
    public bool Succeeded => Account is not null;
}

/// <summary>
/// Accounts, invitations and bridge tokens. Accounts are only created from an invitation of the administrator; passwords are
/// hashed with ASP.NET Core Identity's <see cref="PasswordHasher{TUser}"/>; codes and tokens are random and stored hashed.
/// Every call uses its own short-lived context (safe to share as a singleton).
/// </summary>
public sealed class AccountService(SorotoDatabase database, TimeProvider? time = null)
{
    public const int MaxEmailLength = 254;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 256;
    /// <summary>Failed sign-ins in a row before the account is locked for <see cref="LockoutDuration"/>.</summary>
    public const int MaxFailedLogins = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan InvitationValidity = TimeSpan.FromDays(7);
    public static readonly TimeSpan BridgeTokenValidity = TimeSpan.FromDays(90);

    private static readonly PasswordHasher<Account> Hasher = new();
    private static readonly Account Nobody = new() { Email = "", PasswordHash = "", SecurityStamp = "" };
    /// <summary>Verified for unknown e-mails, so that they take as long as known ones.</summary>
    private static readonly string DummyHash = Hasher.HashPassword(Nobody, "not a password of anyone");

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();

    private static string NormalizeValidEmail(string email)
    {
        var normalized = NormalizeEmail(email);
        if (normalized.Length is 0 or > MaxEmailLength || !MailAddress.TryCreate(normalized, out var address) || address.Address != normalized)
            throw new LocalizedException($"Adresse e-mail invalide : {email}", $"Invalid e-mail address: {email}");
        return normalized;
    }

    /// <summary>The error of a password that does not follow the rules, else null.</summary>
    public static LocalizedText? CheckPassword(string password, string email)
    {
        if (password.Length < MinPasswordLength)
            return new LocalizedText($"Le mot de passe doit faire au moins {MinPasswordLength} caractères.", $"The password must be at least {MinPasswordLength} characters long.");
        if (password.Length > MaxPasswordLength)
            return new LocalizedText($"Le mot de passe ne peut dépasser {MaxPasswordLength} caractères.", $"The password cannot be longer than {MaxPasswordLength} characters.");
        if (string.IsNullOrWhiteSpace(password) || NormalizeEmail(password) == NormalizeEmail(email))
            return new LocalizedText("Choisissez un mot de passe différent de votre adresse e-mail.", "Choose a password other than your e-mail address.");
        return null;
    }

    private static string NewSecret() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    private static string Hash(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    // ---- Accounts ----

    public Account? Find(int id)
    {
        using var context = database.CreateContext();
        return context.Accounts.AsNoTracking().SingleOrDefault(a => a.Id == id);
    }

    public Account? FindByEmail(string email)
    {
        var normalized = NormalizeEmail(email);
        using var context = database.CreateContext();
        return context.Accounts.AsNoTracking().SingleOrDefault(a => a.Email == normalized);
    }

    /// <summary>
    /// The account with this e-mail, created without invitation if missing. It has no usable password (a random one, never
    /// shown): only the local mode, where the machine itself is the account, uses it.
    /// </summary>
    public Account EnsureAccount(string email, Language language)
    {
        if (FindByEmail(email) is { } existing)
            return existing;
        using var context = database.CreateContext();
        var account = new Account
        {
            Email = NormalizeEmail(email),
            PasswordHash = "",
            Language = language.Code(),
            CreatedAt = Now,
            LastLoginAt = Now,
            SecurityStamp = NewSecret(),
        };
        account.PasswordHash = Hasher.HashPassword(account, NewSecret());
        context.Accounts.Add(account);
        context.SaveChanges();
        return account;
    }

    public IReadOnlyList<Account> Accounts()
    {
        using var context = database.CreateContext();
        return [.. context.Accounts.AsNoTracking().OrderBy(a => a.Email)];
    }

    /// <summary>Checks the e-mail and password, counting failures: <see cref="MaxFailedLogins"/> in a row lock the account for a while.</summary>
    public SignInResult SignIn(string email, string password)
    {
        var invalid = new LocalizedText("Adresse e-mail ou mot de passe incorrect.", "Wrong e-mail address or password.");
        var normalized = NormalizeEmail(email);
        using var context = database.CreateContext();
        var account = context.Accounts.SingleOrDefault(a => a.Email == normalized);
        if (account is null)
        {
            Hasher.VerifyHashedPassword(Nobody, DummyHash, password);
            return new SignInResult(null, invalid);
        }
        if (account.LockedUntil is { } until && until > Now)
        {
            int minutes = Math.Max(1, (int)Math.Ceiling((until - Now).TotalMinutes));
            return new SignInResult(null, new LocalizedText(
                $"Trop d’essais manqués : réessayez dans {minutes} min.", $"Too many failed attempts: try again in {minutes} min."));
        }

        var verified = Hasher.VerifyHashedPassword(account, account.PasswordHash, password);
        if (verified == PasswordVerificationResult.Failed)
        {
            account.FailedLogins++;
            if (account.FailedLogins >= MaxFailedLogins)
            {
                account.FailedLogins = 0;
                account.LockedUntil = Now + LockoutDuration;
            }
            context.SaveChanges();
            return new SignInResult(null, invalid);
        }
        if (account.Disabled)
            return new SignInResult(null, new LocalizedText("Ce compte est désactivé.", "This account is disabled."));

        if (verified == PasswordVerificationResult.SuccessRehashNeeded)
            account.PasswordHash = Hasher.HashPassword(account, password);
        account.FailedLogins = 0;
        account.LockedUntil = null;
        account.LastLoginAt = Now;
        context.SaveChanges();
        return new SignInResult(account, null);
    }

    /// <summary>Changes the password (the current one is required) and the security stamp: other sessions end.</summary>
    public Account ChangePassword(int accountId, string currentPassword, string newPassword)
    {
        using var context = database.CreateContext();
        var account = context.Accounts.SingleOrDefault(a => a.Id == accountId && !a.Disabled)
            ?? throw new LocalizedException("Compte inconnu ou désactivé.", "Unknown or disabled account.");
        if (Hasher.VerifyHashedPassword(account, account.PasswordHash, currentPassword) == PasswordVerificationResult.Failed)
            throw new LocalizedException("Mot de passe actuel incorrect.", "Wrong current password.");
        if (CheckPassword(newPassword, account.Email) is { } error)
            throw new LocalizedException(error);
        account.PasswordHash = Hasher.HashPassword(account, newPassword);
        account.SecurityStamp = NewSecret();
        context.SaveChanges();
        return account;
    }

    /// <summary>Disables or enables an account; disabling ends its sessions and revokes its bridge tokens.</summary>
    public void SetDisabled(int accountId, bool disabled)
    {
        using var context = database.CreateContext();
        var account = context.Accounts.SingleOrDefault(a => a.Id == accountId)
            ?? throw new LocalizedException("Compte inconnu.", "Unknown account.");
        account.Disabled = disabled;
        account.SecurityStamp = NewSecret();
        context.SaveChanges();
        if (disabled)
            RevokeBridgeTokens(accountId);
    }

    /// <summary>
    /// Deletes the account at the player's request: its row (bridge tokens and model choices go with it) and its invitations.
    /// Its saves are deleted by the caller (<see cref="AccountSaves.DeleteAccount"/>).
    /// </summary>
    public void DeleteAccount(int accountId)
    {
        using var context = database.CreateContext();
        var account = context.Accounts.SingleOrDefault(a => a.Id == accountId)
            ?? throw new LocalizedException("Compte inconnu.", "Unknown account.");
        context.Invitations.RemoveRange(context.Invitations.Where(i => i.Email == account.Email));
        context.Accounts.Remove(account);
        context.SaveChanges();
    }

    // ---- Invitations ----

    /// <summary>Creates a single-use invitation for the e-mail; an earlier unused invitation for it is cancelled.</summary>
    public CreatedInvitation Invite(string email, TimeSpan? validity = null)
    {
        var normalized = NormalizeValidEmail(email);
        using var context = database.CreateContext();
        if (context.Accounts.Any(a => a.Email == normalized))
            throw new LocalizedException($"Un compte existe déjà pour {normalized}.", $"An account already exists for {normalized}.");
        foreach (var earlier in context.Invitations.Where(i => i.Email == normalized && i.UsedAt == null && i.CancelledAt == null))
            earlier.CancelledAt = Now;
        var code = NewSecret();
        var invitation = new Invitation
        {
            Email = normalized,
            CodeHash = Hash(code),
            CreatedAt = Now,
            ExpiresAt = Now + (validity ?? InvitationValidity),
        };
        context.Invitations.Add(invitation);
        context.SaveChanges();
        return new CreatedInvitation(invitation, code);
    }

    public IReadOnlyList<Invitation> Invitations()
    {
        using var context = database.CreateContext();
        return [.. context.Invitations.AsNoTracking().OrderByDescending(i => i.CreatedAt)];
    }

    /// <summary>Cancels an invitation that was not used yet.</summary>
    public void CancelInvitation(int invitationId)
    {
        using var context = database.CreateContext();
        var invitation = context.Invitations.SingleOrDefault(i => i.Id == invitationId && i.UsedAt == null)
            ?? throw new LocalizedException("Invitation inconnue ou déjà utilisée.", "Unknown or already used invitation.");
        invitation.CancelledAt ??= Now;
        context.SaveChanges();
    }

    public InvitationCheck CheckInvitation(string code)
    {
        using var context = database.CreateContext();
        var invitation = FindInvitation(context, code);
        return new InvitationCheck(StateOf(invitation), invitation?.Email);
    }

    /// <summary>Creates the account of a valid invitation with the chosen password, and uses the invitation up.</summary>
    public Account AcceptInvitation(string code, string password, Language language)
    {
        using var context = database.CreateContext();
        var invitation = FindInvitation(context, code);
        switch (StateOf(invitation))
        {
            case InvitationState.Unknown:
                throw new LocalizedException("Ce lien d’invitation n’est pas valide.", "This invitation link is not valid.");
            case InvitationState.Used:
                throw new LocalizedException("Ce lien d’invitation a déjà servi : connectez-vous avec votre mot de passe.", "This invitation link was already used: sign in with your password.");
            case InvitationState.Cancelled:
                throw new LocalizedException("Ce lien d’invitation a été remplacé ou annulé : demandez-en un nouveau à l’administrateur.", "This invitation link was replaced or cancelled: ask the administrator for a new one.");
            case InvitationState.Expired:
                throw new LocalizedException("Ce lien d’invitation a expiré : demandez-en un nouveau à l’administrateur.", "This invitation link has expired: ask the administrator for a new one.");
        }
        if (CheckPassword(password, invitation!.Email) is { } error)
            throw new LocalizedException(error);
        if (context.Accounts.Any(a => a.Email == invitation.Email))
            throw new LocalizedException($"Un compte existe déjà pour {invitation.Email}.", $"An account already exists for {invitation.Email}.");

        var account = new Account
        {
            Email = invitation.Email,
            PasswordHash = "",
            Language = language.Code(),
            CreatedAt = Now,
            LastLoginAt = Now,
            SecurityStamp = NewSecret(),
        };
        account.PasswordHash = Hasher.HashPassword(account, password);
        context.Accounts.Add(account);
        invitation.UsedAt = Now;
        context.SaveChanges();
        return account;
    }

    private static Invitation? FindInvitation(SorotoDbContext context, string code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 100)
            return null;
        var hash = Hash(code.Trim());
        return context.Invitations.SingleOrDefault(i => i.CodeHash == hash);
    }

    private InvitationState StateOf(Invitation? invitation) => invitation switch
    {
        null => InvitationState.Unknown,
        { UsedAt: not null } => InvitationState.Used,
        { CancelledAt: not null } => InvitationState.Cancelled,
        _ when invitation.ExpiresAt <= Now => InvitationState.Expired,
        _ => InvitationState.Valid,
    };

    // ---- Model choices ----

    /// <summary>The account's model per role ("gm", "summarizer", "author", "key-moments"): a bridge module id or <see cref="ModelChoice.ServerTestModule"/>.</summary>
    public IReadOnlyDictionary<string, string> ModelChoices(int accountId)
    {
        using var context = database.CreateContext();
        return context.ModelChoices.AsNoTracking().Where(c => c.AccountId == accountId).ToDictionary(c => c.Role, c => c.Module);
    }

    /// <summary>Sets the model of a role; null or empty: no choice (the default applies).</summary>
    public void SetModelChoice(int accountId, string role, string? module)
    {
        using var context = database.CreateContext();
        var choice = context.ModelChoices.SingleOrDefault(c => c.AccountId == accountId && c.Role == role);
        if (string.IsNullOrWhiteSpace(module))
        {
            if (choice is not null)
                context.ModelChoices.Remove(choice);
        }
        else if (choice is null)
            context.ModelChoices.Add(new ModelChoice { AccountId = accountId, Role = role, Module = module.Trim() });
        else
            choice.Module = module.Trim();
        context.SaveChanges();
    }

    // ---- Bridge tokens ----

    /// <summary>A new token for the account's bridge on a machine (the bridge exchanges the e-mail and password for it).</summary>
    public IssuedBridgeToken IssueBridgeToken(int accountId, string machineName, TimeSpan? validity = null)
    {
        var token = NewSecret();
        var record = new BridgeToken
        {
            AccountId = accountId,
            TokenHash = Hash(token),
            MachineName = machineName.Trim() is { Length: > 0 } name ? name[..Math.Min(name.Length, 100)] : "?",
            CreatedAt = Now,
            ExpiresAt = Now + (validity ?? BridgeTokenValidity),
        };
        using var context = database.CreateContext();
        context.BridgeTokens.Add(record);
        context.SaveChanges();
        return new IssuedBridgeToken(record, token);
    }

    /// <summary>The account of a valid token (not revoked, not expired, account enabled), else null; records its use.</summary>
    public Account? AuthenticateBridge(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100)
            return null;
        var hash = Hash(token);
        using var context = database.CreateContext();
        var record = context.BridgeTokens.Include(t => t.Account).SingleOrDefault(t => t.TokenHash == hash);
        if (record is null || record.RevokedAt is not null || record.ExpiresAt <= Now || record.Account.Disabled)
            return null;
        record.LastUsedAt = Now;
        context.SaveChanges();
        return record.Account;
    }

    public IReadOnlyList<BridgeToken> BridgeTokens(int accountId)
    {
        using var context = database.CreateContext();
        return [.. context.BridgeTokens.AsNoTracking().Where(t => t.AccountId == accountId).OrderByDescending(t => t.CreatedAt)];
    }

    /// <summary>Revokes every token of the account still valid; returns how many.</summary>
    public int RevokeBridgeTokens(int accountId)
    {
        using var context = database.CreateContext();
        var tokens = context.BridgeTokens.Where(t => t.AccountId == accountId && t.RevokedAt == null).ToList();
        foreach (var token in tokens)
            token.RevokedAt = Now;
        context.SaveChanges();
        return tokens.Count;
    }
}
