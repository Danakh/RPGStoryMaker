using Rpg.AI;

namespace Rpg.Server;

/// <summary>The models the server's games talk to (replaced by scripted models in tests).</summary>
public interface IGameMasterModels
{
    ILlmProvider GameMaster();
}

/// <summary>Models from the LLM settings of the web interface (<see cref="LlmSettingsStore"/>).</summary>
public sealed class SettingsGameMasterModels(LlmSettingsStore settings, IHttpClientFactory httpClients) : IGameMasterModels
{
    public ILlmProvider GameMaster() => LlmProviderFactory.Create(settings.Current, httpClients.CreateClient());
}
