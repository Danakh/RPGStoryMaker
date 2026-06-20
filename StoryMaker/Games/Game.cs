using StoryMaker.Players;

namespace StoryMaker.Games;

public class Game
{
    public World World { get; }
    public List<Player> Players { get; }
    public List<Scene> CompletedScenes { get; } = new();

    public Game(World world, List<Player> players)
    {
        World = world;
        Players = players;
    }
}
