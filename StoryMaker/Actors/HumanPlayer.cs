using System;

namespace StoryMaker.Players;

public class HumanPlayer : Player
{
    public HumanPlayer(string name, string description, string background)
    {
        Name = name;
        Description = description;
        Background = background;
    }
}