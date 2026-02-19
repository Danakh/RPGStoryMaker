using StoryMaker.Games;
using StoryMaker.Players;
using StoryMaker.Agents;

public class GameService
{
    private List<World> _worlds = new();
    private List<Player> _players = new();

    public World CreateWorld(string name, string description)
    {
        var world = new World { Name = name, Description = description };
        _worlds.Add(world);
        return world;
    }

    public Player CreatePlayer(string name, string description, string background, LLMAgent llmAgent)
    {
        var player = new AgentPlayer(name, description, background, llmAgent);
        _players.Add(player);
        return player;
    }

    public Game CreateGame(int worldIndex, List<int> playerIndices)
    {
        if (worldIndex < 0 || worldIndex >= _worlds.Count)
            throw new ArgumentException("Invalid world index");

        var world = _worlds[worldIndex];
        var players = playerIndices.Where(i => i >= 0 && i < _players.Count).Select(i => _players[i]).ToList();

        return new Game(world, players);
    }

    public List<World> GetWorlds() => _worlds;
    public List<Player> GetPlayers() => _players;
}