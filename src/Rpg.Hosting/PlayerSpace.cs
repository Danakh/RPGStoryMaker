using Rpg.Game.Storage;

namespace Rpg.Hosting;

/// <summary>Limits of a player: games, characters, and worlds + campaigns + adventures of their own, per system.</summary>
public sealed record HostQuotas(int Games = 100, int Characters = 50, int Contents = 200)
{
    public static HostQuotas Unlimited { get; } = new(int.MaxValue, int.MaxValue, int.MaxValue);
}

/// <summary>
/// What a <see cref="GameHost"/> needs to know of the player it works for: where their games, characters and content are
/// kept, their limits, whether their model calls are recorded, where errors go. The server gives an account's; the browser
/// demo, the visitor's browser.
/// </summary>
public interface IPlayerSpace
{
    /// <summary>Identifies the player among those of the same host (locks, recorded model calls).</summary>
    string Id { get; }

    /// <summary>The player's documents for a rule system (the system's own folder, like the CLI's).</summary>
    IDocumentStore Store(string systemId);

    /// <summary>
    /// Where the player's pictures (portraits) are kept for a rule system: the documents' store by default; the browser keeps
    /// them in a store of their own, copied apart, so that a turn never copies the pictures again.
    /// </summary>
    IDocumentStore Images(string systemId) => Store(systemId);

    HostQuotas Quotas { get; }

    /// <summary>The model calls of each turn are recorded (administration).</summary>
    bool RecordModelCalls { get; }

    /// <summary>An error of a request (kept for the server's administration).</summary>
    void ReportError(Exception error);
}

/// <summary>The image model a host draws with now; null: none set up (portraits cannot be drawn).</summary>
public interface IImageModels
{
    ImageModelChoice? Current { get; }
}

/// <summary>An image model as set up: the provider (sharing the graphics card if asked), the style added to every prompt and the size.</summary>
public sealed record ImageModelChoice(Rpg.AI.IImageProvider Provider, string? Style, int Width, int Height);
