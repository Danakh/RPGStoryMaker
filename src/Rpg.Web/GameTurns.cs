using Rpg.Contracts;
using Rpg.Localization;

namespace Rpg.Web;

/// <summary>
/// Game turns played by the application hosting the interface itself while streaming them (Soroto in the browser: the engine
/// runs in the page, there is no hub). The play page sends its turns here when the host offers it, else through the game hub
/// or the REST API. Errors are <see cref="LocalizedException"/>s, worded as the API's would be.
/// </summary>
public interface IGameTurns
{
    /// <param name="argument">The input's text, the progress option; null for the other turns.</param>
    Task<GameTurnResponse> PlayAsync(GameTurnKind kind, string systemId, string gameId, string? argument, Language language,
        IGameTurnEvents events, CancellationToken ct = default);
}
