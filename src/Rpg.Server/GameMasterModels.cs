using Rpg.AI;

namespace Rpg.Server;

/// <summary>The models the server's games talk to (replaced by scripted models in tests).</summary>
public interface IGameMasterModels
{
    ILlmProvider GameMaster();

    /// <summary>Model for scene and chapter summaries; null to use the game master's.</summary>
    ILlmProvider? Summarizer() => null;

    /// <summary>Model writing worlds, campaigns and adventures (content creation).</summary>
    ILlmProvider Author() => GameMaster();
}

/// <summary>Models from the LLM settings of the web interface (<see cref="LlmSettingsStore"/>).</summary>
public sealed class SettingsGameMasterModels(LlmSettingsStore settings, IHttpClientFactory httpClients) : IGameMasterModels
{
    public ILlmProvider GameMaster() => LlmProviderFactory.Create(settings.Get(ModelRole.GameMaster), httpClients.CreateClient());

    public ILlmProvider? Summarizer() => settings.UsesGameMaster(ModelRole.Summarizer)
        ? null
        : LlmProviderFactory.Create(settings.Get(ModelRole.Summarizer), httpClients.CreateClient());

    public ILlmProvider Author() => LlmProviderFactory.Create(settings.Get(ModelRole.Author), httpClients.CreateClient());
}
