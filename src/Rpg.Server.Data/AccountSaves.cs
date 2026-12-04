using System.Globalization;
using Rpg.Game.Storage;
using Rpg.Storage;

namespace Rpg.Server.Data;

/// <summary>
/// Where the server keeps an account's games, characters and content: the space "&lt;system id&gt;/accounts/&lt;account id&gt;" of
/// the saves database (<see cref="SavesDatabase"/>, in the saves directory). The CLI uses the space "&lt;system id&gt;", without
/// accounts: those are the saves "from before accounts" that <see cref="AttachLegacy"/> gives to an account.
/// </summary>
public static class AccountSaves
{
    private const string AccountsPart = "/accounts/";

    public static string Space(string systemId, int accountId) =>
        systemId + AccountsPart + accountId.ToString(CultureInfo.InvariantCulture);

    /// <summary>The account's documents for a system.</summary>
    public static IDocumentStore Store(string savesDirectory, string systemId, int accountId) =>
        new SavesDatabase(savesDirectory).Space(Space(systemId, accountId));

    private static bool IsLegacy(string space) => !space.Contains(AccountsPart, StringComparison.Ordinal);

    private static bool IsOf(string space, int accountId) =>
        space.EndsWith(AccountsPart + accountId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

    private static string Describe(StoredDocument document) => $"{document.Space}/{document.Collection}/{document.Id}";

    /// <summary>
    /// Attaches the saves of the CLI (the spaces without account) to an account: every document moves into the account's space
    /// of its system; a document the account already has is kept and the old one left in place (listed in the result).
    /// </summary>
    public static LegacyAttachment AttachLegacy(string savesDirectory, int accountId)
    {
        var database = new SavesDatabase(savesDirectory);
        var moved = new List<string>();
        var skipped = new List<string>();
        foreach (var system in database.Documents(IsLegacy).Select(d => d.Space).Distinct().ToList())
        {
            var move = database.Move(system, Space(system, accountId));
            moved.AddRange(move.Moved.Select(d => $"{system}/{d.Collection}/{d.Id}"));
            skipped.AddRange(move.Skipped.Select(Describe));
        }
        return new LegacyAttachment(moved, skipped);
    }

    /// <summary>Saves of the CLI that are still waiting to be attached ("&lt;system&gt;/&lt;collection&gt;/&lt;id&gt;").</summary>
    public static IReadOnlyList<string> Legacy(string savesDirectory) =>
        [.. new SavesDatabase(savesDirectory).Documents(IsLegacy).Select(Describe)];

    /// <summary>Deletes every save of the account, in every system.</summary>
    public static void DeleteAccount(string savesDirectory, int accountId) =>
        new SavesDatabase(savesDirectory).Delete(space => IsOf(space, accountId));
}

public sealed record LegacyAttachment(IReadOnlyList<string> Moved, IReadOnlyList<string> Skipped);
