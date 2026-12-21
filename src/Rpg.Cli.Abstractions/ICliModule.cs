using Rpg.Core.Systems;
using Rpg.Game.Rules;
using Rpg.Localization;

namespace Rpg.Cli.Abstractions;

/// <param name="Saves">The saves directory (<c>--saves</c>), holding the saves database (<see cref="Rpg.Storage.SavesDatabase"/>).</param>
public sealed record CliContext(CliArgs Args, Language Language, IRuleSystem System, string Saves)
{
    /// <summary>The games, characters and content of the current system: its space of the saves database (the system id).</summary>
    public Rpg.Game.Storage.IDocumentStore Store { get; } = new Rpg.Storage.SavesDatabase(Saves).Space(System.Id);

    /// <summary>Directory reserved to the current system's files ("&lt;saves&gt;/&lt;system id&gt;": reports, bench runs), so systems never share files.</summary>
    public string SavesDirectory => Path.Combine(Saves, System.Id);
}

/// <summary>
/// Commands contributed by a rule system to the <c>rpg</c> CLI (character creation, checks…).
/// The CLI handles generic commands itself (roll, llm, systems) and hands every other command
/// to the module of the selected system.
/// </summary>
public interface ICliModule
{
    /// <summary>Id of the <see cref="IRuleSystem"/> this module belongs to.</summary>
    string SystemId { get; }

    /// <summary>Option names without value used by this module's commands (e.g. "sight").</summary>
    IReadOnlySet<string> Flags { get; }

    /// <summary>Help text for this module's commands.</summary>
    string Usage(Language language);

    /// <summary>Runs the command if this module knows it; returns null otherwise.</summary>
    Task<int?> RunAsync(CliContext context);

    /// <summary>Game master loop support of the system (<c>rpg play</c>), or null if the system cannot be played yet.</summary>
    IGameRules? GameRules { get; }

    /// <summary>Loads one of the system's saved characters to start a new game (a copy: the game never changes the saved character).</summary>
    IPlayerCharacter LoadCharacter(CliContext context, string nameOrId) =>
        (GameRules ?? throw new InvalidOperationException($"{SystemId} cannot be played yet.")).Characters(context.Store).Load(nameOrId);
}
