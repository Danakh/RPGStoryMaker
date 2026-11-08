using Rpg.Contracts;
using Rpg.Server.Data;

namespace Rpg.ServerManager.Tests;

public sealed class ManagerTests
{
    private static readonly DateTime Now = new(2026, 11, 8, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TheAccountsList_ShowsAccountsAndPendingInvitations()
    {
        var accounts = new[]
        {
            new Account { Id = 1, Email = "b@example.com", PasswordHash = "", SecurityStamp = "", CreatedAt = Now.AddDays(-3), LastLoginAt = Now.AddHours(-1) },
            new Account { Id = 2, Email = "d@example.com", PasswordHash = "", SecurityStamp = "", CreatedAt = Now.AddDays(-2), Disabled = true },
        };
        var invitations = new[]
        {
            // Used by the account b: not listed.
            new Invitation { Id = 1, Email = "b@example.com", CodeHash = "1", CreatedAt = Now.AddDays(-4), ExpiresAt = Now.AddDays(3), UsedAt = Now.AddDays(-3) },
            new Invitation { Id = 2, Email = "a@example.com", CodeHash = "2", CreatedAt = Now.AddDays(-10), ExpiresAt = Now.AddDays(-3) },
            // The latest invitation of c wins; a cancelled one is ignored.
            new Invitation { Id = 3, Email = "c@example.com", CodeHash = "3", CreatedAt = Now.AddDays(-5), ExpiresAt = Now.AddDays(-1) },
            new Invitation { Id = 4, Email = "c@example.com", CodeHash = "4", CreatedAt = Now.AddDays(-1), ExpiresAt = Now.AddDays(6) },
            new Invitation { Id = 5, Email = "e@example.com", CodeHash = "5", CreatedAt = Now.AddDays(-1), ExpiresAt = Now.AddDays(6), CancelledAt = Now },
        };
        var status = new ManagerStatusDto(DateTimeOffset.UtcNow, 1, [new ManagerBridgeDto(1, "PC", "0.1.0", 2, DateTimeOffset.UtcNow)]);

        var rows = AccountList.Build(accounts, invitations, status, Now);

        Assert.Equal(["a@example.com", "b@example.com", "c@example.com", "d@example.com"], rows.Select(r => r.Email));
        Assert.Equal([AccountRowState.InvitationExpired, AccountRowState.Active, AccountRowState.Invited, AccountRowState.Disabled], rows.Select(r => r.State));
        Assert.Equal(4, rows[2].InvitationId);
        Assert.Equal("PC", rows[1].Bridge?.MachineName);
        Assert.Null(rows[3].Bridge);
    }

    [Fact]
    public void Settings_FollowTheRepositoryLayout()
    {
        var root = Path.Combine(Path.GetTempPath(), "rpg-manager-" + Guid.NewGuid().ToString("N"));
        var nested = Path.Combine(root, "publish", "manager");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(root, "Rpg.slnx"), "<Solution />");
        try
        {
            Assert.Equal(root, ManagerSettings.FindRepository(nested));
            var settings = new ManagerSettings { RepositoryRoot = root, Port = 7020 }.WithDefaults();
            Assert.Equal(Path.Combine(root, "publish", "data", "oracle.db"), settings.DatabasePath);
            Assert.Equal(Path.Combine(root, "saves"), settings.SavesPath);
            Assert.Equal(Path.Combine(root, "publish", "server"), settings.PublishFolder);
            Assert.EndsWith(":7020", settings.InvitationBase);
            Assert.Equal("https://oracle.example.com", new ManagerSettings { PublicAddress = "https://oracle.example.com/" }.InvitationBase);

            var arguments = ServerProcess.Arguments(settings);
            Assert.Equal("http://0.0.0.0:7020", arguments[arguments.ToList().IndexOf("--urls") + 1]);
            Assert.Equal(settings.DatabasePath, arguments[arguments.ToList().IndexOf("--Database") + 1]);
            Assert.Equal(Path.Combine(root, "publish", "data", "admin-settings.json"), arguments[arguments.ToList().IndexOf("--AdminSettingsFile") + 1]);
            Assert.DoesNotContain("--Kestrel:Certificates:Default:Path", arguments);
            // The server serves the bridge's builds from publish\bridge, where ORACLE Server publishes them.
            Assert.Equal(Path.Combine(root, "publish", "bridge"), arguments[arguments.ToList().IndexOf("--BridgeDownloads") + 1]);
            Assert.Empty(ServerProcess.BridgeBuilds(settings));
            Directory.CreateDirectory(Path.Combine(settings.BridgeFolder, "win-x64"));
            File.WriteAllText(ServerProcess.BridgeExecutable(settings.BridgeFolder, "win-x64"), "exe");
            Assert.Equal(Path.Combine(root, "publish", "bridge", "win-x64", "oracle-bridge.exe"), Assert.Single(ServerProcess.BridgeBuilds(settings)).File.FullName);
            Assert.EndsWith(Path.Combine("linux-x64", "oracle-bridge"), ServerProcess.BridgeExecutable(settings.BridgeFolder, "linux-x64"));
            settings.HttpsPort = 7443;
            settings.CertificatePath = @"C:\Certs\oracle.pfx";
            var secure = ServerProcess.Arguments(settings).ToList();
            Assert.Equal("http://0.0.0.0:7020;https://0.0.0.0:7443", secure[secure.IndexOf("--urls") + 1]);
            Assert.Equal("true", secure[secure.IndexOf("--HttpsRedirect") + 1]);
            Assert.Contains("localport=7020", ServerProcess.FirewallCommand(7020));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
