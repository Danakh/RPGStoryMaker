using System.Collections.Generic;
using StoryMaker.Players;

namespace StoryMaker.Games;

public class Game
{
    public World World { get; set; }
    public List<Player> Players { get; set; } = new();

    public Game(World world, List<Player> players)
    {
        World = world;
        Players = players;
    }
}