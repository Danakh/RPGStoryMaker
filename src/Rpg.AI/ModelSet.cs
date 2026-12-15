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
