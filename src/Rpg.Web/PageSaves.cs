namespace Rpg.Web;

/// <summary>What is wrong with the saves the page keeps in the browser.</summary>
public enum SavesTrouble
{
    None,
    /// <summary>What was kept could not be read when the page opened: it shows none of it, and writes nothing over it.</summary>
    Unreadable,
    /// <summary>The last changes were refused (no room left…): they are lost if the page closes now.</summary>
    Refused,
}

/// <summary>
/// The saves of an application that keeps them in the browser (Soroto in the browser), for the interface to tell the player
/// where they stand. Not registered when a server keeps them.
/// </summary>
public interface IPageSaves
{
    SavesTrouble Trouble { get; }

    /// <summary>The browser promised not to clear them by itself; false: it may (disk full, site not visited); null: it cannot say.</summary>
    bool? Kept { get; }

    /// <summary><see cref="Trouble"/> or <see cref="Kept"/> changed.</summary>
    event Action? Changed;

    /// <summary>Writes again what was refused.</summary>
    Task RetryAsync();

    /// <summary>Asks the browser to keep the saves for good; it decides alone, or asks the player.</summary>
    Task AskToKeepAsync();
}
