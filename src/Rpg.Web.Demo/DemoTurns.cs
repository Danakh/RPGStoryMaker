using Rpg.Contracts;
using Rpg.Hosting;
using Rpg.Localization;
using Rpg.Web;

namespace Rpg.Web.Demo;

/// <summary>The play page's turns played by the engine in the page, streamed as the model writes (<see cref="DemoBackend.PlayAsync"/>).</summary>
internal sealed class DemoTurns(DemoBackend backend) : IGameTurns
{
    public Task<GameTurnResponse> PlayAsync(GameTurnKind kind, string systemId, string gameId, string? argument, Language language,
        IGameTurnEvents events, CancellationToken ct = default) =>
        backend.PlayAsync(kind, systemId, gameId, argument, language, events, ct);
}
