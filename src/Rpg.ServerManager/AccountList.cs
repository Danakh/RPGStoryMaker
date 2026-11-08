using Rpg.Contracts;
using Rpg.Server.Data;

namespace Rpg.ServerManager;

public enum AccountRowState
{
    /// <summary>Invited, link still valid.</summary>
    Invited,
    /// <summary>Invited, link expired: send a new one.</summary>
    InvitationExpired,
    Active,
    Disabled,
}

/// <summary>A line of the accounts list: an account, or an invitation not used yet (<see cref="InvitationId"/>).</summary>
public sealed record AccountRow(string Email, AccountRowState State, int? AccountId, int? InvitationId, DateTime Created,
    DateTime? LastLogin, DateTime? InvitationExpires, ManagerBridgeDto? Bridge);

public static class AccountList
{
    /// <summary>Accounts, then pending invitations of e-mails without account (the latest per e-mail), sorted by e-mail.</summary>
    public static IReadOnlyList<AccountRow> Build(IReadOnlyList<Account> accounts, IReadOnlyList<Invitation> invitations,
        ManagerStatusDto? status, DateTime utcNow)
    {
        var rows = accounts.Select(a => new AccountRow(a.Email, a.Disabled ? AccountRowState.Disabled : AccountRowState.Active, a.Id, null,
            a.CreatedAt, a.LastLoginAt, null, status?.Bridges.FirstOrDefault(b => b.AccountId == a.Id))).ToList();
        var withAccount = accounts.Select(a => a.Email).ToHashSet();
        rows.AddRange(invitations
            .Where(i => i.UsedAt is null && i.CancelledAt is null && !withAccount.Contains(i.Email))
            .GroupBy(i => i.Email)
            .Select(g => g.OrderByDescending(i => i.CreatedAt).First())
            .Select(i => new AccountRow(i.Email, i.ExpiresAt <= utcNow ? AccountRowState.InvitationExpired : AccountRowState.Invited,
                null, i.Id, i.CreatedAt, null, i.ExpiresAt, null)));
        return [.. rows.OrderBy(r => r.Email, StringComparer.Ordinal)];
    }
}
