namespace Rpg.AI;

/// <summary>What a model is asked to do in a game. Each role may be given its own model.</summary>
public enum ModelRole
{
    /// <summary>Plays the game master: narrates and emits the actions.</summary>
    GameMaster,
    /// <summary>Summarizes ended scenes and chapters, condenses older summaries.</summary>
    Summarizer,
    /// <summary>Writes content: worlds, campaigns, adventures, scenes generated during a game.</summary>
    Author,
    /// <summary>Grades a game master's transcript (the evaluation bench).</summary>
    Judge,
    /// <summary>
    /// Plays the game master at the moments that matter (the start of a scene, a fight told, the end of an adventure or of
    /// the hero): a stronger model than the everyday game master, if the player gives one.
    /// </summary>
    KeyMoments,
}

/// <summary>The roles by name, the same in the settings, the saved choices, the API and the recorded calls.</summary>
public static class ModelRoles
{
    public static string Name(this ModelRole role) => role switch
    {
        ModelRole.GameMaster => "gm",
        ModelRole.Summarizer => "summarizer",
        ModelRole.Author => "author",
        ModelRole.Judge => "judge",
        ModelRole.KeyMoments => "key-moments",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };

    /// <summary>The roles a player may give a model to; the judge's uses the game master's (<see cref="In"/>).</summary>
    public static IReadOnlyList<string> Chosen { get; } =
        [ModelRole.GameMaster.Name(), ModelRole.Summarizer.Name(), ModelRole.Author.Name(), ModelRole.KeyMoments.Name()];

    /// <summary>What a player's settings give for a role: its own entry, else the game master's.</summary>
    public static T In<T>(this ModelRole role, IReadOnlyDictionary<string, T> byRole) =>
        byRole.TryGetValue(role.Name(), out var own) ? own : byRole[ModelRole.GameMaster.Name()];
}

/// <summary>
/// The models of a game, role by role. A role without a model of its own answers with the game master's, so every role
/// always has a provider. Applications build it from their own settings (command line, the player's choices on the server).
/// </summary>
public interface IModelSet
{
    ILlmProvider For(ModelRole role);
}

/// <summary>Fixed models: the game master's, and those of the roles that have their own.</summary>
public sealed class ModelSet(ILlmProvider gameMaster, ILlmProvider? summarizer = null, ILlmProvider? author = null, ILlmProvider? judge = null,
    ILlmProvider? keyMoments = null) : IModelSet
{
    public ILlmProvider For(ModelRole role) => role switch
    {
        ModelRole.Summarizer => summarizer ?? gameMaster,
        ModelRole.Author => author ?? gameMaster,
        ModelRole.Judge => judge ?? gameMaster,
        ModelRole.KeyMoments => keyMoments ?? gameMaster,
        _ => gameMaster,
    };
}

/// <summary>
/// The models of another set, whatever their role, with every call reported (<see cref="RecordingProvider"/>). A model shared by
/// several roles is reported under the first of them: the game master's, for a role without a model of its own.
/// </summary>
public sealed class RecordedModelSet : IModelSet
{
    private readonly Dictionary<ModelRole, ILlmProvider> _recorded = [];

    public RecordedModelSet(IModelSet models, Action<LlmCallRecord> record)
    {
        var known = new Dictionary<ILlmProvider, ILlmProvider>(ReferenceEqualityComparer.Instance);
        foreach (var role in Enum.GetValues<ModelRole>())
        {
            var model = models.For(role);
            if (!known.TryGetValue(model, out var recorded))
                known[model] = recorded = new RecordingProvider(model, role.Name(), record);
            _recorded[role] = recorded;
        }
    }

    public ILlmProvider For(ModelRole role) => _recorded[role];
}
