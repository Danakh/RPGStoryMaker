using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Rpg.Server.Data;

/// <summary>The server's SQLite database: accounts, invitations, bridge tokens, model choices, server settings.</summary>
public sealed class OracleDbContext(DbContextOptions<OracleDbContext> options) : DbContext(options)
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<BridgeToken> BridgeTokens => Set<BridgeToken>();
    public DbSet<ModelChoice> ModelChoices => Set<ModelChoice>();
    public DbSet<ServerSetting> ServerSettings => Set<ServerSetting>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Account>(account =>
        {
            account.HasIndex(a => a.Email).IsUnique();
            account.Property(a => a.Email).HasMaxLength(AccountService.MaxEmailLength);
            account.Property(a => a.Language).HasMaxLength(8);
        });
        model.Entity<Invitation>(invitation =>
        {
            invitation.HasIndex(i => i.CodeHash).IsUnique();
            invitation.HasIndex(i => i.Email);
        });
        model.Entity<BridgeToken>(token =>
        {
            token.HasIndex(t => t.TokenHash).IsUnique();
            token.HasOne(t => t.Account).WithMany().HasForeignKey(t => t.AccountId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<ModelChoice>(choice =>
        {
            choice.HasKey(c => new { c.AccountId, c.Role });
            choice.HasOne(c => c.Account).WithMany().HasForeignKey(c => c.AccountId).OnDelete(DeleteBehavior.Cascade);
        });
        model.Entity<ServerSetting>().HasKey(s => s.Key);
    }
}

/// <summary>For the EF Core tools: <c>dotnet tool run dotnet-ef migrations add Name --project src/Rpg.Server.Data</c>.</summary>
public sealed class DesignTimeOracleDbContextFactory : IDesignTimeDbContextFactory<OracleDbContext>
{
    public OracleDbContext CreateDbContext(string[] args) => new OracleDatabase("design-time.db").CreateContext();
}
