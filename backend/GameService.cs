using StoryMaker.Agents;
using StoryMaker.Games;
using StoryMaker.Localization;
using StoryMaker.Players;
using StoryMaker.RawData;

public class GameService
{
    private readonly List<World> _worlds = new();
    private readonly List<Player> _players = new();

    public World CreateWorld(WorldData data)
    {
        var world = new World { Name = data.Name, Description = data.Description };
        _worlds.Add(world);
        return world;
    }

    public AgentPlayer CreateAgentPlayer(CharacterData data, LLMModel model, LocalizedStrings localized)
    {
        var player = new AgentPlayer(data, model, localized);
        _players.Add(player);
        return player;
    }

    public Game CreateGame(int worldIndex, List<int> playerIndices)
    {
        if (worldIndex < 0 || worldIndex >= _worlds.Count)
            throw new ArgumentException("Invalid world index.");
        var world = _worlds[worldIndex];
        var players = playerIndices
            .Where(i => i >= 0 && i < _players.Count)
            .Select(i => _players[i])
            .ToList();
        return new Game(world, players);
    }

    public List<World> GetWorlds() => _worlds;
    public List<Player> GetPlayers() => _players;
}
