using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Rpg.Contracts;
using Rpg.Localization;
using Rpg.Server.Data;

namespace Rpg.Server.Tests;

/// <summary>The temporary account database of a test server, and signing clients in.</summary>
internal static class TestAccounts
{
    public const string Email = "joueur@example.com";
    public const string Password = "mot de passe de test";

    /// <summary>Creates the database (migrations applied) with the default account.</summary>
    public static AccountService Prepare(string databasePath)
    {
        var database = new OracleDatabase(databasePath);
        database.Migrate();
        var accounts = new AccountService(database);
        Create(accounts, Email, Password);
        return accounts;
    }

    /// <summary>An account created the only way there is: through an invitation.</summary>
    public static Account Create(AccountService accounts, string email, string password = Password) =>
        accounts.AcceptInvitation(accounts.Invite(email).Code, password, Language.French);

    /// <summary>Signs the client in (its handler keeps the session cookie).</summary>
    public static async Task SignInAsync(HttpClient client, string email = Email, string password = Password)
    {
        var response = await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest(email, password));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>The session cookie of a sign-in, as a "Cookie" header value (for SignalR connections).</summary>
    public static async Task<string> SessionCookieAsync(WebApplicationFactory<Program> factory, string email = Email, string password = Password)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var response = await client.PostAsJsonAsync("api/auth/sign-in", new SignInRequest(email, password));
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
    }

    /// <summary>Closes the pooled SQLite connections, so that the temporary directory can be deleted.</summary>
    public static void Release() => SqliteConnection.ClearAllPools();
}
