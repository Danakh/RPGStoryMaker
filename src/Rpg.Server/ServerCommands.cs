using Rpg.Localization;
using Rpg.Server.Data;

namespace Rpg.Server;

/// <summary>
/// Administration commands of the server executable, run on the server's machine before ORACLE Server exists (S5):
/// <c>Rpg.Server db status|migrate</c>, <c>Rpg.Server invite &lt;email&gt; [--BaseUrl http://host:port] [--Days 7]</c>,
/// <c>Rpg.Server accounts</c>. The database is the server's (configuration "Database", e.g. <c>--Database path</c>).
/// </summary>
public static class ServerCommands
{
    private static readonly string[] Names = ["db", "invite", "accounts", "help"];

    public static bool IsCommand(string[] args) => args.Length > 0 && Names.Contains(args[0], StringComparer.OrdinalIgnoreCase);

    public static int Run(string[] args, IConfiguration configuration, IHostEnvironment environment)
    {
        var database = Accounts.Database(configuration, environment);
        try
        {
            switch (args[0].ToLowerInvariant(), args.ElementAtOrDefault(1)?.ToLowerInvariant())
            {
                case ("db", "status"):
                    Console.WriteLine($"Database: {database.Path}");
                    Console.WriteLine(database.State switch
                    {
                        DatabaseState.Missing => "Missing: create it with \"db migrate\".",
                        DatabaseState.Outdated => $"Not up to date, to apply: {string.Join(", ", database.PendingMigrations())} (\"db migrate\").",
                        _ => "Ready.",
                    });
                    return 0;
                case ("db", "migrate" or "init"):
                    bool existed = database.State != DatabaseState.Missing;
                    var pending = existed ? database.PendingMigrations() : [];
                    database.Migrate();
                    Console.WriteLine(!existed ? $"Database created: {database.Path}"
                        : pending.Count > 0 ? $"Database updated ({string.Join(", ", pending)}): {database.Path}"
                        : $"Database already up to date: {database.Path}");
                    return 0;
                case ("invite", { } email):
                    database.EnsureReady(Accounts.HowToFixDatabase);
                    var days = int.TryParse(configuration["Days"], out var d) && d > 0 ? d : (int)AccountService.InvitationValidity.TotalDays;
                    var invitation = new AccountService(database).Invite(email, TimeSpan.FromDays(days));
                    var baseUrl = (configuration["BaseUrl"] is { Length: > 0 } url ? url : "http://localhost:7019").TrimEnd('/');
                    Console.WriteLine($"Invitation for {invitation.Invitation.Email}, valid until {invitation.Invitation.ExpiresAt.ToLocalTime():g}.");
                    Console.WriteLine("Send this single-use link to the player (they choose their password by opening it):");
                    Console.WriteLine($"  {baseUrl}/invite#{invitation.Code}");
                    if (configuration["BaseUrl"] is not { Length: > 0 })
                        Console.WriteLine("(Replace the address with the one players use, or pass --BaseUrl http://host:port.)");
                    return 0;
                case ("accounts", _):
                    database.EnsureReady(Accounts.HowToFixDatabase);
                    var service = new AccountService(database);
                    var accounts = service.Accounts();
                    Console.WriteLine(accounts.Count == 0 ? "No account." : $"{accounts.Count} account(s):");
                    foreach (var account in accounts)
                        Console.WriteLine($"  {account.Email}{(account.Disabled ? " (disabled)" : "")}, created {account.CreatedAt.ToLocalTime():g}, last sign-in {account.LastLoginAt?.ToLocalTime().ToString("g") ?? "never"}");
                    var waiting = service.Invitations().Where(i => i.UsedAt is null && i.CancelledAt is null).ToList();
                    foreach (var open in waiting)
                        Console.WriteLine($"  {open.Email}: invited, link valid until {open.ExpiresAt.ToLocalTime():g}{(open.ExpiresAt <= DateTime.UtcNow ? " (expired)" : "")}");
                    return 0;
                default:
                    Console.WriteLine("""
                        Commands of the ORACLE server (on the server's machine):
                          db status                  state of the account database
                          db migrate                 creates the database or applies its pending migrations
                          invite <email>             single-use invitation link (--BaseUrl http://host:port, --Days 7)
                          accounts                   accounts and pending invitations
                        Options: --Database <path of the SQLite file> (default: data/oracle.db next to the server)
                        Without a command: runs the server.
                        """);
                    return args[0].Equals("help", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            }
        }
        catch (LocalizedException ex)
        {
            Console.Error.WriteLine(ex.Text.English);
            return 1;
        }
        catch (DatabaseNotReadyException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
